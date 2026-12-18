using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;

namespace UeAndroid;

internal static class JdkDownloadTests
{
    sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(reply(request));
        }
    }

    sealed class ProgressLog(Action<string> log) : IProgress<string>
    {
        public void Report(string message) => log(message);
    }

    internal static async Task Run(string dir, Action<bool, string> test)
    {
        byte[] data = new byte[1048579]; // Uneven ranges, multiple reads per connection.
        new Random(42).NextBytes(data);
        const string file = "OpenJDK21U-jdk_x64_windows_hotspot_21.0.13.1_2.zip";
        const string official = "https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.13.1%2B2/" + file;
        var a = new Artifact(new("jdk;21"), official, Convert.ToHexString(SHA256.HashData(data)), data.Length, "jdk-21.0.13.1+2");
        var urls = JdkDownload.Sources(a).ToArray();
        test(urls.SequenceEqual(["https://mirrors.nju.edu.cn/adoptium/21/jdk/x64/windows/" + file,
            "https://mirrors.tuna.tsinghua.edu.cn/Adoptium/21/jdk/x64/windows/" + file, official]), "mirror order and exact Temurin filename");
        string cache = Path.Combine(dir, a.Hash + ".zip");
        var requests = new ConcurrentQueue<(string Url, int From, int To)>();
        async Task<string> Fetch(Func<int, int, int, HttpResponseMessage> reply, CancellationTokenSource? stop = null)
        {
            requests.Clear();
            using var client = new HttpClient(new Server(request =>
            {
                string url = request.RequestUri!.AbsoluteUri;
                var range = request.Headers.Range!.Ranges.Single();
                int from = (int)range.From!.Value, to = (int)range.To!.Value;
                requests.Enqueue((url, from, to));
                return reply(Array.IndexOf(urls, url), from, to);
            }));
            var log = new ProgressLog(s => { if (s.Contains('%')) stop?.Cancel(); });
            return await new JdkDownload(client, a, cache, log).Fetch(stop?.Token ?? default);
        }

        HttpResponseMessage Range(int from, int to, bool corrupt = false)
        {
            var bytes = data[from..(to + 1)];
            if (corrupt) bytes[0] ^= 1;
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentRange = new(from, to, data.Length);
            return new(HttpStatusCode.PartialContent) { Content = content };
        }
        HttpResponseMessage Good(int source, int from, int to) => Range(from, to);
        long Saved() => Directory.GetFiles(dir, a.Hash + ".zip.part*").Sum(f => new FileInfo(f).Length);
        bool Verified() => File.ReadAllBytes(cache).SequenceEqual(data) && Saved() == 0;

        using var stop = new CancellationTokenSource();
        bool cancelled = false;
        try { await Fetch(Good, stop); }
        catch (OperationCanceledException) { cancelled = true; }
        long saved = Saved();
        test(cancelled && !File.Exists(cache) && saved > 0 && saved < data.Length &&
            requests.All(r => r.Url == urls[0]), "JDK cancellation preserves partial ranges without switching mirrors");
        string source = await Fetch(Good);
        test(source == urls[0] && Verified() && requests.Sum(r => r.To - r.From + 1) == data.Length - saved,
            "JDK retry requests only missing bytes and assembles a verified archive");
        File.Delete(cache);

        source = await Fetch((i, from, to) => i switch
        {
            0 => new(HttpStatusCode.NotFound),
            1 => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) },
            _ => throw new Exception("unexpected GitHub request")
        });
        test(source == urls[1] && requests.Count == 2 && Verified(), "missing mirror release and full-body fallback");
        File.Delete(cache);

        File.WriteAllBytes(cache + ".part0", [0, 0, 0]);
        source = await Fetch((i, from, to) => i == 0 ? throw new TaskCanceledException("timeout") : Range(from, to));
        test(source == urls[1] && requests.First().From == 3 &&
            requests.Any(r => r.Url == urls[1] && r.From == 0) && Verified(),
            "mirror timeout falls back and corrupt checkpoints get a clean retry");
        File.Delete(cache);

        source = await Fetch((i, from, to) => i switch
        {
            0 => Range(from, to, true),
            1 => Range(0, 1),
            _ => Range(from, to)
        });
        test(source == official && requests.Select(r => r.Url).Distinct().SequenceEqual(urls) &&
            requests.Count(r => r.Url == official) == 4 && Verified(), "reject bad JDK digest and invalid ranges before GitHub fallback");
        File.Delete(cache);

        bool rejected = false;
        try { await Fetch((_, from, to) => Range(from, to, true)); }
        catch (IOException) { rejected = true; }
        test(rejected && !File.Exists(cache) && Saved() == 0, "never cache unverified JDK bytes");
    }
}
