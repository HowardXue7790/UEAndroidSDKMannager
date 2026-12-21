using Microsoft.Win32;
using System.Diagnostics;
using System.Net.Http;

namespace UeAndroid;

internal sealed record UpdatePackage(long Size, string Sha256);
internal sealed record AppRelease(Version Version, UpdatePackage Exe, UpdatePackage Msi, string? Notes = null)
{
    public UpdatePackage Package(bool installed) => installed ? Msi : Exe;
    public string Page => $"{AppUpdates.Releases}/tag/v{Version}";
    public string DownloadUrl(bool installed) =>
        $"{AppUpdates.Releases}/download/v{Version}/" + (installed ? AppUpdates.Installer : AppUpdates.Portable);
}

internal static class AppUpdates
{
    const string Repository = "https://github.com/HowardXue7790/UEAndroidSDKMannager";
    internal const string Releases = Repository + "/releases";
    internal const string Feedback = Repository + "/issues/new/choose";
    internal const string Portable = "UEAndroidSDKMannager.exe";
    internal const string Installer = "UEAndroidSDKMannager-Setup-x64.msi";
    internal static readonly Version Current = Version.Parse(typeof(Program).Assembly.GetName().Version!.ToString(3));
    static readonly HttpClient Client = new() { MaxResponseContentBufferSize = 64 * 1024 };
    static string Cache => Path.Combine(Disk.Home, "Updates");
    static string Executable => Environment.ProcessPath ?? throw new IOException("无法识别当前程序路径。");

    internal static AppRelease Parse(string json)
    {
        static bool Valid(UpdatePackage? p) => p is { Size: > 0 and <= 512 * 1024 * 1024, Sha256: { Length: 64 } }
            && p.Sha256.All(Uri.IsHexDigit);
        var release = JsonSerializer.Deserialize<AppRelease>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (release?.Version is not { Build: >= 0, Revision: -1 } || !Valid(release.Exe) || !Valid(release.Msi))
            throw new InvalidDataException("GitHub 更新清单不完整或格式错误。");
        return release;
    }

    internal static async Task<AppRelease> Latest(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        // No API token. Pin subsequent downloads to the version we actually inspected.
        return Parse(await Client.GetStringAsync(Releases + "/latest/download/update.json", timeout.Token));
    }

    internal static bool IsInstalled(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\UEAndroidSDKMannager\Installer");
        return key?.GetValue("Folder") is string folder && Path.IsPathFullyQualified(folder)
            && Path.GetFullPath(Path.Combine(folder, Portable)).Equals(path, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Installed => IsInstalled(Executable);

    internal static async Task<string> Download(AppRelease release, bool installed, IProgress<string> progress, CancellationToken token)
    {
        if (release.Version <= Current) throw new IOException("只能更新到更高版本。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        using var response = await Client.GetAsync(release.DownloadUrl(installed), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var package = release.Package(installed);
        if (response.Content.Headers.ContentLength is long length && length != package.Size)
            throw new InvalidDataException("下载大小与发布清单不符。");
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        Directory.CreateDirectory(Cache);
        Disk.Plain(Cache);
        var file = Path.Combine(Cache, Guid.NewGuid().ToString("N") + (installed ? ".msi" : ".exe"));
        await SaveVerified(input, file, package, progress, timeout.Token);
        return file;
    }

    internal static async Task SaveVerified(Stream input, string file, UpdatePackage package, IProgress<string> progress, CancellationToken token)
    {
        var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        try
        {
            await using (output)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer = new byte[81920];
                long total = 0, last = -1;
                int n;
                while ((n = await input.ReadAsync(buffer, token)) > 0)
                {
                    total += n;
                    if (total > package.Size) throw new InvalidDataException("更新包超出预期大小。");
                    hash.AppendData(buffer, 0, n);
                    await output.WriteAsync(buffer.AsMemory(0, n), token);
                    long percent = total * 100 / package.Size;
                    if (percent != last) progress.Report($"正在下载更新  {percent}%    ·    {total / 1048576.0:F1} / {package.Size / 1048576.0:F1} MiB");
                    last = percent;
                }
                if (total != package.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新包大小或 SHA-256 校验失败，已停止更新。");
            }
        }
        catch { File.Delete(file); throw; }
    }

    static string Digest(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    internal static void Launch(string file, AppRelease release, bool installed)
    {
        // Keep the verified file read-locked from the final check through process creation.
        using var input = File.OpenRead(file);
        if (!Convert.ToHexString(SHA256.HashData(input)).Equals(release.Package(installed).Sha256, StringComparison.OrdinalIgnoreCase)
            || installed != Installed || release.Version <= Current)
            throw new IOException("更新文件或安装状态已改变，请重新检查更新。");

        ProcessStartInfo start;
        if (installed)
        {
            start = new(Path.Combine(Environment.SystemDirectory, "msiexec.exe")) { ArgumentList = { "/i", file } };
        }
        else
        {
            if (File.Exists(Path.ChangeExtension(Executable, ".dll")) || FileVersionInfo.GetVersionInfo(Executable).OriginalFilename != "UEAndroidSDKMannager.dll")
                throw new IOException("请从发布的单文件 EXE 启动更新。");
            if (FileVersionInfo.GetVersionInfo(file).FileVersion != release.Version + ".0")
                throw new IOException("更新程序版本与清单不符。");
            start = new(file) { ArgumentList = { "--apply-portable", Environment.ProcessId.ToString(), Executable, Digest(Executable) } };
        }
        using var process = Process.Start(start) ?? throw new IOException("无法启动更新程序。");
    }

    // The verified new single-file application doubles as the short-lived updater.
    internal static int ApplyPortable(int pid, string target, string originalHash)
    {
        try
        {
            if (!string.Equals(Path.GetDirectoryName(Executable), Cache, StringComparison.OrdinalIgnoreCase)
                || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(Executable), "N", out _))
                throw new IOException("更新程序路径无效。");
            Process? parent;
            try { parent = Process.GetProcessById(pid); }
            catch (ArgumentException) { parent = null; }
            using (parent)
                if (parent != null && !parent.WaitForExit(30000)) throw new IOException("旧版本尚未退出。");
            Disk.Plain(target);
            var previous = FileVersionInfo.GetVersionInfo(target);
            if (!Path.IsPathFullyQualified(target) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || previous.OriginalFilename != "UEAndroidSDKMannager.dll" || IsInstalled(target)
                || new Version(previous.FileMajorPart, previous.FileMinorPart, previous.FileBuildPart) >= Current
                || Digest(target) != originalHash)
                throw new IOException("旧版程序已变化或不适用于便携更新。");
            ReplacePortable(Executable, target, () =>
            {
                using var process = Process.Start(new ProcessStartInfo(target) { WorkingDirectory = Path.GetDirectoryName(target)! })
                    ?? throw new IOException("无法重启程序。");
            });
            return 0;
        }
        catch (Exception ex)
        {
            AppDialog.Alert(null, "便携版更新未完成", ex.Message + "\n\n可从 GitHub Releases 手动下载并替换。\n" + Releases);
            return 1;
        }
    }

    internal static void ReplacePortable(string source, string target, Action restart)
    {
        // Stage on the destination volume, even when LocalAppData is on another drive.
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string backup = temp + ".bak";
        try
        {
            File.Copy(source, temp);
            File.Replace(temp, target, backup);
            try { restart(); }
            catch { File.Replace(backup, target, null); throw; }
            TryDelete(backup);
        }
        finally { TryDelete(temp); }
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static void CleanCache()
    {
        if (!Directory.Exists(Cache)) return;
        Disk.Plain(Cache);
        foreach (string path in Directory.EnumerateFiles(Cache))
            if (Path.GetExtension(path) is ".msi" or ".exe" && Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _)
                && File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-1)) TryDelete(path);
    }
}
