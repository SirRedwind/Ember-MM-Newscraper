using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;
using Scraper = EmberAPI.YouTube.Scraper;

static class YouTubeResolver
{
    const string First = "AbCdEfGhI_1";
    const string Second = "abcdefghij2";
    const string Restricted = "var ytInitialPlayerResponse = {\"playabilityStatus\":{\"status\":\"LOGIN_REQUIRED\"," +
        "\"reason\":\"Sign in to confirm you’re not a bot\"},\"streamingData\":{\"formats\":[{\"itag\":18," +
        "\"mimeType\":\"video/mp4\",\"url\":\"https://r1.googlevideo.com/audio-or-video\"}]}};";
    const string Offered = "var ytInitialPlayerResponse = {\"playabilityStatus\":{\"status\":\"OK\"}," +
        "\"videoDetails\":{\"title\":\"Fixture trailer\",\"lengthSeconds\":\"120\"}," +
        "\"streamingData\":{\"formats\":[" +
        "{\"itag\":22,\"mimeType\":\"video/mp4; codecs=avc1,mp4a\",\"url\":\"https://r1.googlevideo.com/progressive?sig=unchanged\"}," +
        "{\"itag\":18,\"mimeType\":\"video/mp4\",\"signatureCipher\":\"s=unused\"}," +
        "{\"itag\":18,\"mimeType\":\"video/mp4\",\"url\":\"https://googlevideo.com.example.test/spoof\"}]," +
        "\"adaptiveFormats\":[{\"itag\":137,\"mimeType\":\"video/mp4\",\"url\":\"https://r1.googlevideo.com/video\"}," +
        "{\"itag\":140,\"mimeType\":\"audio/mp4\",\"url\":\"https://r1.googlevideo.com/audio\"}]}};";

    static int count;

    [STAThread]
    static void Main(string[] args)
    {
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested architecture");
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        if (args.Contains("--live"))
        {
            var logs = new NLog.Targets.MemoryTarget { Layout = "${message}" };
            var logging = new NLog.Config.LoggingConfiguration();
            logging.AddRule(NLog.LogLevel.Warn, NLog.LogLevel.Fatal, logs);
            NLog.LogManager.Configuration = logging;
            var candidate = Scraper.CreateCandidate("ogfYd705cRs");
            var timer = Stopwatch.StartNew();
            bool resolved = Scraper.ResolveStreams(candidate, false, null);
            Console.WriteLine("Live normal YouTube watch request: direct video variant={0}; elapsed={1} ms; retained stable link={2}",
                resolved, timer.ElapsedMilliseconds, candidate.UrlForNfoSpecified);
            Check(candidate.UrlForNfoSpecified, "live lookup retains browser link");
            var found = Scraper.SearchCandidates("NASA Artemis official trailer", null);
            Console.WriteLine("Live public search returned {0} candidates; stream variants on candidates: {1}",
                found.Count, found.Sum(file => file.Streams.Variants.Count));
            Check(found.All(file => file.UrlForNfoSpecified && !file.StreamsSpecified), "live search returns links only");
            foreach (var message in logs.Logs) Console.WriteLine(message);
        }
        else
        {
            VerifyDiscovery();
            VerifyResolution();
            VerifyTransport();
            string image = args.FirstOrDefault(a => !a.StartsWith("--"));
            if (image != null) VerifyPicker(image);
        }
        Console.WriteLine("Passed {0} assertions.", count);
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        count++;
    }

    static void VerifyDiscovery()
    {
        foreach (string url in new[] { First, "https://youtu.be/" + First + "?t=30",
            "http://www.youtube.com/watch?hd=1&v=" + First, "https://m.youtube.com/shorts/" + First,
            "https://www.youtube-nocookie.com/embed/" + First, "https://www.youtube.com/live/" + First })
        {
            var candidate = Scraper.CreateCandidate(url);
            Check(candidate != null && candidate.UrlForNfo.EndsWith(First) && !candidate.StreamsSpecified,
                "normalize watch URLs without a stream request");
        }
        Check(Scraper.CreateCandidate("https://youtube.com.example.test/watch?v=" + First) == null, "reject spoofed host");
        Check(Scraper.CreateCandidate("https://www.youtube.com/playlist?list=PL") == null, "reject playlist URL");
        Check(Scraper.CreateCandidate("invalid") == null, "reject malformed ID");
        string Renderer(string id, string title) => "{\"videoRenderer\":{\"videoId\":\"" + id +
            "\",\"title\":{\"runs\":[{\"text\":\"" + title + "\"}]},\"lengthText\":{\"simpleText\":\"2:00\"}}}";
        var page = "<script>var ytInitialData = {\"contents\":[" + Renderer(First, "First trailer") + "," +
            Renderer(First, "Duplicate") + "," + Renderer(Second, "Second trailer") + ",{\"videoId\":\"unrelatedxx\"}]};</script>";
        var entries = Scraper.ParseSearchResults(page, null);
        Check(entries.Select(x => x.Title).SequenceEqual(new[] { "First trailer", "Second trailer" }), "distinct search candidates in display order");
        Check(entries.All(x => x.Duration == "2:00" && !x.StreamsSpecified && x.UrlForNfoSpecified), "search metadata without streams");
        Check(Scraper.ParseSearchResults("var ytInitialData = {", null).Count == 0, "invalid public search page is recoverable");
        Check(Scraper.ParseSearchResults("<h1>Sign in to continue</h1>", null).Count == 0, "search challenge does not trigger fallback scraping");
    }

    static void VerifyResolution()
    {
        var video = Scraper.CreateCandidate(First, "TMDb title");
        string stable = video.UrlForNfo;
        int calls = 0;
        bool Run(bool audio, string body) => Scraper.ResolveStreams(video, audio, null, TimeSpan.FromSeconds(1), (url, token) =>
        {
            Check(url == video.UrlWebsite, "only the selected normal watch URL is requested");
            Interlocked.Increment(ref calls);
            return body;
        });
        Check(!Run(false, Restricted) && calls == 1 && !video.StreamsSpecified, "bot challenge needs only one request and exposes no streams");
        Check(video.UrlForNfo == stable && video.Title == "TMDb title", "restricted lookup retains candidate title and link");
        var list = new System.Collections.Generic.List<MediaFile> { video };
        MediaFile selected = null;
        Master.eSettings.MovieTrailerPrefVideoQual = Enums.VideoResolution.HD1080p;
        Check(MediaFiles.GetPreferredMovieTrailer(ref list, ref selected) && selected == video, "preferred quality can fall back to a stable URL");
        Check(!Run(false, "var ytInitialPlayerResponse = {") && video.UrlForNfo == stable, "invalid player response leaves candidate retryable");
        Check(Run(false, Offered) && calls == 3 && video.Title == "Fixture trailer", "allowed direct streams recover on retry");
        Check(video.Streams.VideoStreams.Count == 2 && video.Streams.AudioStreams.Count == 1, "direct streams only, excluding cipher and non-CDN host");
        Check(video.Streams.Variants.Count(v => v.StreamType == MediaFile.StreamCollection.StreamType.Video) == 2, "progressive and adaptive variants retained");
        var variant = video.Streams.Variants.First(v => v.VideoResolution == Enums.VideoResolution.HD720p);
        video.SetVariant(ref variant);
        Check(video.UrlForNfo == stable && video.UrlVideoStream.EndsWith("sig=unchanged"), "variant selection preserves stable link and untouched signed URL");
        Check(Run(true, null) && calls == 3, "existing audio variant needs no additional request");
        Check(MediaFiles.PrepareThemeDownload(video, null) && video.UrlAudioStreamSpecified, "theme selects a direct audio variant");
        var thirdParty = new MediaFile { Source = "Other", UrlVideoStream = "https://example.test/trailer.mp4" };
        Check(MediaFiles.PrepareTrailerDownload(thirdParty, null), "non-YouTube direct provider stays compatible");
        Check(!Scraper.ResolveStreams(thirdParty, false, null), "resolver leaves other providers alone");
        var theme = new MediaFile { Source = "TelevisionTunes", UrlAudioStream = "https://example.test/theme.mp3" };
        Check(MediaFiles.SelectThemeDownload(new System.Collections.Generic.List<MediaFile> { theme }, null) == theme,
            "automatic selection keeps an existing direct theme provider");
    }

    static void VerifyTransport()
    {
        WebRequest.DefaultWebProxy = null;
        using (var server = new StallServer())
        {
            var candidate = Scraper.CreateCandidate(First);
            var elapsed = Stopwatch.StartNew();
            Check(!Scraper.ResolveStreams(candidate, false, null, TimeSpan.FromMilliseconds(420),
                (url, token) => new HTTP().DownloadYouTubePage(server.Url, token)), "stalled response times out");
            long deadline = elapsed.ElapsedMilliseconds;
            Check(server.Closed.Wait(1500), "deadline physically closes network response");
            Check(deadline < 1000 && candidate.UrlForNfoSpecified && !candidate.StreamsSpecified, "deadline is bounded and retains URL");
            Console.WriteLine("Stalled watch request closed at {0} ms.", deadline);
        }
        using (var server = new StallServer())
        using (var cancel = new CancellationTokenSource())
        {
            var candidate = Scraper.CreateCandidate(Second);
            var task = Task.Run(() => Scraper.ResolveStreams(candidate, true, () => cancel.IsCancellationRequested,
                TimeSpan.FromSeconds(5), (url, token) => new HTTP().DownloadYouTubePage(server.Url, token)));
            Check(server.Started.Wait(1500), "entered stalled response body on wire");
            var elapsed = Stopwatch.StartNew();
            cancel.Cancel();
            try { task.GetAwaiter().GetResult(); throw new InvalidOperationException("expected cancellation"); }
            catch (OperationCanceledException) { count++; }
            Check(server.Closed.Wait(1000) && elapsed.ElapsedMilliseconds < 1000, "worker cancellation actively closes network response");
            Check(!candidate.StreamsSpecified && candidate.UrlForNfoSpecified, "cancelled theme retains candidate");
            Console.WriteLine("Worker cancellation closed stalled watch response in {0} ms.", elapsed.ElapsedMilliseconds);
        }
    }

    static void VerifyPicker(string executable)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = Assembly.LoadFrom(Path.GetFullPath(executable)).GetType("Ember_Media_Manager.dlgMediaFileSelect", true);
        using (var dialog = (Form)Activator.CreateInstance(type, Enums.ModifierType.MainTrailer, false))
        {
            type.GetField("_NoDownload", members).SetValue(dialog, true);
            var url = (TextBox)type.GetProperty("txtCustomURL", members).GetValue(dialog);
            url.Text = "https://youtu.be/" + First;
            type.GetMethod("ProcessSelection", members).Invoke(dialog, null);
            var result = (MediaFile)type.GetProperty("Result").GetValue(dialog);
            Check(dialog.DialogResult == DialogResult.OK && result.UrlForNfo.EndsWith(First) && !result.StreamsSpecified,
                "the real Set To Nfo path accepts a stable YouTube URL without resolving streams");
            Check((bool)type.GetMethod("NeedsYouTubeStreams", members).Invoke(dialog, new object[] { result }),
                "the download path identifies a candidate with deferred streams");
        }
    }

    sealed class StallServer : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread worker;
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        public readonly ManualResetEventSlim Closed = new ManualResetEventSlim();
        public string Url => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/watch";

        public StallServer()
        {
            listener.Start();
            worker = new Thread(Serve) { IsBackground = true };
            worker.Start();
        }

        void Serve()
        {
            try
            {
                using (var socket = listener.AcceptTcpClient())
                using (var stream = socket.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                {
                    for (string line = reader.ReadLine(); !string.IsNullOrEmpty(line); line = reader.ReadLine()) { }
                    byte[] headers = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 9000\r\nConnection: close\r\n\r\n{");
                    stream.Write(headers, 0, headers.Length);
                    Started.Set();
                    if (stream.ReadByte() == -1) Closed.Set();
                }
            }
            catch (IOException) { if (Started.IsSet) Closed.Set(); }
            catch (SocketException) { }
        }

        public void Dispose()
        {
            listener.Stop();
            worker.Join(1500);
        }
    }
}
