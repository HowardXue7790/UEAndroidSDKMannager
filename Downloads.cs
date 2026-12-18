using System.IO.Compression;
using System.Net.Http;
using System.Xml.Linq;
namespace UeAndroid;

public record Artifact(Package Part, string Url, string Hash, long Size, string Revision, string? LicenseName = null, string? License = null, string? Metadata = null)
{
    public string LicenseHash => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(License ?? ""))).ToLowerInvariant();
}
public static class Downloads
{
    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(20) };
    const string Google = "https://dl.google.com/android/repository/";
    static async Task<string> Text(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        return await Client.GetStringAsync(url, timeout.Token);
    }
    public static async Task<List<Artifact>> Resolve(IEnumerable<Package> packages, CancellationToken ct)
    {
        var list = new List<Artifact>();
        XElement? repo = null;
        foreach (var p in packages.Distinct())
        {
            if (p.External != null) throw new IOException($"外部组件无效，请检查版本与路径。\n{p.Key}\n{p.External}");
            if (p.Kind == "jdk")
            {
                var endpoint = $"https://api.adoptium.net/v3/assets/latest/{p.Version}/hotspot?architecture=x64&image_type=jdk&os=windows&vendor=eclipse";
                using var doc = JsonDocument.Parse(await Text(endpoint, ct));
                var asset = doc.RootElement.EnumerateArray().FirstOrDefault();
                if (asset.ValueKind != JsonValueKind.Object) throw new IOException("找不到 Windows x64 JDK " + p.Version);
                var b = asset.GetProperty("binary").GetProperty("package");
                var uri = new Uri(b.GetProperty("link").GetString()!);
                if (uri.Scheme != "https" || uri.Host != "github.com" || !uri.AbsolutePath.StartsWith("/adoptium/")) throw new IOException("异常的 JDK 来源");
                list.Add(new(p, uri.AbsoluteUri, b.GetProperty("checksum").GetString()!, b.GetProperty("size").GetInt64(), asset.GetProperty("release_name").GetString()!));
                continue;
            }
            repo ??= XElement.Parse(await Text(Google + "repository2-3.xml", ct), LoadOptions.PreserveWhitespace);
            var entry = repo.Elements("remotePackage").FirstOrDefault(x => (string?)x.Attribute("path") == p.Key && (string?)x.Attribute("obsolete") != "true" && (string?)x.Element("channelRef")?.Attribute("ref") == "channel-0")
                ?? throw new IOException("Google 稳定通道没有 " + p.Key);
            var archive = entry.Descendants("archive").FirstOrDefault(a => ((string?)a.Element("host-os") is null or "windows") && ((string?)a.Element("host-arch") is null or "x64" or "x86_64"))?.Element("complete")
                ?? throw new IOException("没有 Windows x64 包 " + p.Key);
            string file = archive.Element("url")!.Value;
            string lic = entry.Element("uses-license")!.Attribute("ref")!.Value;
            if (!Regex.IsMatch(file, @"^[A-Za-z0-9._-]+\.zip$") || !Regex.IsMatch(lic, @"^[a-z0-9-]+$")) throw new IOException("包来源异常 " + file);
            var license = repo.Elements("license").First(x => (string?)x.Attribute("id") == lic);
            var rev = string.Join(".", entry.Element("revision")!.Elements().Select(x => x.Value));
            var local = new XElement(XName.Get("repository", repo.GetNamespaceOfPrefix("common")!.NamespaceName),
                repo.Attributes().Where(x => x.IsNamespaceDeclaration), license,
                new XElement("localPackage", new XAttribute("path", p.Key), new XAttribute("obsolete", "false"),
                    entry.Elements().Where(x => x.Name.LocalName is "type-details" or "revision" or "display-name" or "uses-license" or "dependencies")));
            list.Add(new(p, Google + file, archive.Element("checksum")!.Value, (long)archive.Element("size")!, rev, lic, license.Value, local.ToString(SaveOptions.DisableFormatting)));
        }
        return list;
    }
    internal static async Task<bool> Checksum(string file, Artifact a, CancellationToken ct)
    {
        if (!File.Exists(file) || new FileInfo(file).Length != a.Size) return false;
        await using var s = File.OpenRead(file);
        var hash = a.Hash.Length == 64 ? await SHA256.HashDataAsync(s, ct) : await SHA1.HashDataAsync(s, ct);
        return Convert.ToHexString(hash).Equals(a.Hash, StringComparison.OrdinalIgnoreCase);
    }
    static async Task<string?> Fetch(Artifact a, string cache, IProgress<string> info, CancellationToken ct)
    {
        if (await Checksum(cache, a, ct))
        {
            info.Report($"已验证并复用缓存  ·  {a.Part.Key}");
            return null;
        }
        if (a.Part.Kind == "jdk") return await new JdkDownload(Client, a, cache, info).Fetch(ct);
        string temp = cache + ".part-" + Guid.NewGuid().ToString("N");
        try
        {
            using var res = await Client.GetAsync(a.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            await using (var stream = await res.Content.ReadAsStreamAsync(ct))
            await using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            {
                byte[] bytes = new byte[131072]; int n; long total = 0, last = 0;
                while ((n = await stream.ReadAsync(bytes, ct)) > 0)
                {
                    total += n; if (total > a.Size) throw new IOException("下载大小超出清单");
                    await f.WriteAsync(bytes.AsMemory(0, n), ct);
                    if (Environment.TickCount64 - last > 250)
                    {
                        info.Report($"{a.Part.Key}  ·  {total * 100 / a.Size}%    {total / 1048576} / {a.Size / 1048576} MiB"); last = Environment.TickCount64;
                    }
                }
            }
            if (!await Checksum(temp, a, ct)) throw new IOException("下载校验失败 " + a.Part.Key);
            File.Move(temp, cache, true);
            return a.Url;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static async Task Install(Library lib, List<Artifact> archives, IProgress<string> info, CancellationToken ct)
    {
        if (archives.Count == 0) return;
        lib.Init();
        foreach (var a in archives)
        {
            ct.ThrowIfCancellationRequested();
            if (!Regex.IsMatch(a.Hash, @"^(?:[a-fA-F0-9]{40}|[a-fA-F0-9]{64})$")) throw new IOException("校验码格式异常");
            if (a.Part.Kind == "jdk" && (a.Hash.Length != 64 || a.Size <= 0)) throw new IOException("JDK 清单缺少有效的大小或 SHA-256");
            string dest = a.Part.At(lib.Root), cache = Path.Combine(lib.Root, "cache", a.Hash + ".zip"), stage = Path.Combine(lib.Root, "staging", Guid.NewGuid().ToString("N"));
            lib.Check(dest); lib.Check(cache); lib.Check(stage);
            if (Directory.Exists(dest) && !lib.Data.Items.ContainsKey(a.Part.Key)) throw new IOException("目标目录未登记，请检查 " + dest);
            if (new DriveInfo(Path.GetPathRoot(lib.Root)!).AvailableFreeSpace < a.Size * 2) throw new IOException("剩余空间不足以下载和解压 " + a.Part.Key);
            if (a.LicenseName != null)
            {
                var file = Path.Combine(lib.Root, "sdk", "licenses", a.LicenseName); lib.Check(file);
                if (!File.Exists(file) || !File.ReadAllLines(file).Contains(a.LicenseHash))
                    Disk.Atomic(file, Encoding.UTF8.GetBytes((File.Exists(file) ? File.ReadAllText(file) : "") + "\n" + a.LicenseHash + "\n"));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            info.Report("校验缓存 / 下载  " + a.Part.Key);
            string? source = await Fetch(a, cache, info, ct);
            if (source == null && lib.Data.Items.TryGetValue(a.Part.Key, out var previous) && previous.Digest == a.Hash)
                source = previous.Source;
            info.Report("解压并校验  " + a.Part.Key);
            Directory.CreateDirectory(stage);
            try
            {
                using (var zip = ZipFile.OpenRead(cache))
                {
                    foreach (var item in zip.Entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        var path = Path.GetFullPath(Path.Combine(stage, item.FullName));
                        if (!path.StartsWith(stage + "\\", StringComparison.OrdinalIgnoreCase) || item.FullName.Contains(':')) throw new InvalidDataException("压缩包路径异常");
                        if (item.Name == "") { Directory.CreateDirectory(path); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        item.ExtractToFile(path);
                    }
                }
                string? content = Directory.EnumerateDirectories(stage).FirstOrDefault(a.Part.Valid);
                if (content == null && a.Part.Valid(stage))
                {
                    string[] entries = Directory.GetFileSystemEntries(stage);
                    content = Path.Combine(stage, Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(content);
                    foreach (var item in entries)
                    {
                        string to = Path.Combine(content, Path.GetFileName(item));
                        if (Directory.Exists(item)) Directory.Move(item, to); else File.Move(item, to);
                    }
                }
                if (content == null) throw new IOException("包内文件或版本不完整 " + a.Part.Key);
                if (a.Metadata != null) File.WriteAllText(Path.Combine(content, "package.xml"), a.Metadata);
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                string prev = Path.Combine(stage, "previous");
                bool repair = Directory.Exists(dest);
                if (repair) Directory.Move(dest, prev);
                try
                {
                    Directory.Move(content, dest);
                    lib.Data.Items[a.Part.Key] = new(a.Revision, a.Hash, source ?? a.Url); Disk.Save(lib.Index, lib.Data);
                }
                catch
                {
                    if (Directory.Exists(dest)) Directory.Move(dest, content);
                    if (repair) Directory.Move(prev, dest);
                    throw;
                }
                Disk.Log("安装 " + a.Part.Key + "  " + a.Revision);
            }
            finally { if (!Directory.Exists(Path.Combine(stage, "previous")) || Directory.Exists(dest)) Directory.Delete(stage, true); }
        }
    }
}
