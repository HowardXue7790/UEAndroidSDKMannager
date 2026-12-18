using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace UeAndroid;

internal sealed class JdkDownload(HttpClient client, Artifact artifact, string cache, IProgress<string> info)
{
    const int Connections = 4;
    static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(15);
    readonly object progressLock = new();
    long total, lastReport;

    // Keep the exact release selected by Adoptium, even while mirrors are syncing.
    internal static IEnumerable<string> Sources(Artifact a)
    {
        var name = new Uri(a.Url).Segments.Last();
        if (Regex.IsMatch(a.Part.Version, @"^\d+$") &&
            Regex.IsMatch(name, @"^OpenJDK\d+U-jdk_x64_windows_hotspot_[A-Za-z0-9._-]+\.zip$"))
        {
            var path = $"{a.Part.Version}/jdk/x64/windows/{name}";
            yield return "https://mirrors.nju.edu.cn/adoptium/" + path;
            yield return "https://mirrors.tuna.tsinghua.edu.cn/Adoptium/" + path;
        }
        yield return a.Url;
    }

    // Each file contains a contiguous prefix of one fixed range. Its length is the checkpoint.
    readonly record struct Part(string File, long From, long To);
    string PartFile(int i) => $"{cache}.part{i}";
    Part Pending(int i)
    {
        var file = PartFile(i);
        Disk.Plain(file);
        long start = artifact.Size * i / Connections, end = artifact.Size * (i + 1) / Connections;
        long done = File.Exists(file) ? new FileInfo(file).Length : 0;
        if (done > end - start) { File.Delete(file); done = 0; }
        return new(file, start + done, end - 1);
    }

    void ClearParts()
    {
        for (int i = 0; i < Connections; i++) File.Delete(PartFile(i));
    }

    internal async Task<string> Fetch(CancellationToken ct)
    {
        string temp = cache + ".part-" + Guid.NewGuid().ToString("N");
        foreach (var url in Sources(artifact))
        {
            ct.ThrowIfCancellationRequested();
            string host = new Uri(url).Host;
            try
            {
                while (true)
                {
                    var pending = Enumerable.Range(0, Connections).Select(Pending).Where(p => p.From <= p.To).ToArray();
                    total = artifact.Size - pending.Sum(p => p.To - p.From + 1);
                    bool resumed = total > 0;
                    info.Report($"{artifact.Part.Key}  ·  {host}  ·  " +
                        (resumed ? $"断点续传，已下载 {total / 1048576.0:F1} MiB" : "开始下载"));
                    await DownloadFrom(url, pending, temp, ct);
                    if (await Downloads.Checksum(temp, artifact, ct)) break;

                    ClearParts();
                    File.Delete(temp);
                    // Old bytes may be corrupt. Give this source one clean attempt.
                    if (!resumed) throw new InvalidDataException("JDK 大小或 SHA-256 校验失败");
                    info.Report("JDK 续传校验失败，丢弃分段并重新下载");
                }
                ct.ThrowIfCancellationRequested();
                File.Move(temp, cache, true);
                ClearParts();
                return url;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                var reason = ex is OperationCanceledException ? "请求超时" : ex.Message;
                if (url == artifact.Url) throw new IOException($"JDK 下载失败  ·  {host}  ·  {reason}", ex);
                info.Report($"{host}  ·  {reason}，切换下载源");
            }
            finally { File.Delete(temp); }
        }
        throw new IOException("没有可用的 JDK 下载源");
    }

    async Task<HttpResponseMessage> Open(string url, Part part, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(IdleTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(part.From, part.To);
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
    }

    async Task DownloadFrom(string url, Part[] pending, string temp, CancellationToken ct)
    {
        if (pending.Length > 0)
        {
            // Reuse the first response to detect unsupported ranges without a separate probe.
            using var first = await Open(url, pending[0], ct);
            first.EnsureSuccessStatusCode();
            if (first.StatusCode == HttpStatusCode.OK)
            {
                info.Report("下载源未提供分段，改为单连接完整下载");
                total = 0;
                await Save(first, temp, FileMode.CreateNew, artifact.Size, ct);
                return;
            }
            var options = new ParallelOptions { MaxDegreeOfParallelism = Connections, CancellationToken = ct };
            await Parallel.ForEachAsync(pending, options, async (part, token) =>
            {
                using var other = part == pending[0] ? null : await Open(url, part, token);
                var response = other ?? first;
                response.EnsureSuccessStatusCode();
                var range = response.Content.Headers.ContentRange;
                if (response.StatusCode != HttpStatusCode.PartialContent || range?.Unit != "bytes" ||
                    range.From != part.From || range.To != part.To || range.Length != artifact.Size)
                    throw new InvalidDataException("JDK 分段范围与清单不符");
                await Save(response, part.File, FileMode.Append, part.To - part.From + 1, token);
            });
        }
        await using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
        for (int i = 0; i < Connections; i++)
        {
            if (artifact.Size * i / Connections == artifact.Size * (i + 1) / Connections) continue;
            await using var input = File.OpenRead(PartFile(i));
            await input.CopyToAsync(output, ct);
        }
    }

    async Task Save(HttpResponseMessage response, string path, FileMode mode, long remaining, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is long size && size != remaining)
            throw new InvalidDataException("JDK 响应大小与清单不符");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(path, mode, FileAccess.Write, FileShare.None, 131072, true);
        byte[] buffer = new byte[131072];
        while (true)
        {
            timeout.CancelAfter(IdleTimeout);
            int n;
            try { n = await input.ReadAsync(buffer, timeout.Token); }
            catch (IOException ex) { throw new HttpRequestException("JDK 传输中断", ex); }
            if (n == 0) break;
            remaining -= n;
            if (remaining < 0) throw new InvalidDataException("JDK 下载超出预期大小");
            await output.WriteAsync(buffer.AsMemory(0, n), ct);
            lock (progressLock)
            {
                total += n;
                long now = Environment.TickCount64;
                if (now - lastReport < 250 && total != artifact.Size) continue;
                lastReport = now;
                info.Report($"{artifact.Part.Key}  ·  {total * 100 / artifact.Size}%    {total / 1048576} / {artifact.Size / 1048576} MiB");
            }
        }
        if (remaining != 0) throw new InvalidDataException("JDK 下载提前结束");
    }
}
