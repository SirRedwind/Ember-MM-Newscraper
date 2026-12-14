using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmberAPI;
using EmberAPI.MediaContainers;
using Scraper = ScraperModule.TelevisionTunes.Scraper;

static class TelevisionTunes
{
    static readonly byte[] Mp3 = { 73, 68, 51, 4, 0, 0, 0, 0, 0, 0 };
    static int assertions;

    [STAThread]
    static void Main(string[] args)
    {
        Check(!Environment.Is64BitProcess, "x86");
        ThreadPool.SetMinThreads(12, 12);
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        if (args.Contains("--live"))
        {
            Live();
        }
        else
        {
            WebRequest.DefaultWebProxy = null;
            VerifyCatalog();
            VerifyProductionTitle();
            VerifyDownloads();
            VerifyFailureAndCancellation();
            if (args.Length == 1) VerifyPickerDownload(args[0]);
        }
        Console.WriteLine("Passed {0} assertions.", assertions);
    }

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        assertions++;
    }

    static Scraper Create(Server server, int limit = 3, int timeoutMs = 1500, int ttlMs = 10000)
    {
        return (Scraper)Activator.CreateInstance(typeof(Scraper), BindingFlags.NonPublic | BindingFlags.Instance,
            null, new object[] { new Uri(server.Url), TimeSpan.FromMilliseconds(timeoutMs), TimeSpan.FromMilliseconds(ttlMs), limit }, null);
    }

    static List<MediaFile> Search(Scraper scraper, string title, Func<bool> cancelled = null)
    {
        try
        {
            return (List<MediaFile>)typeof(Scraper).GetMethod("Search", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(scraper, new object[] { title, cancelled });
        }
        catch (TargetInvocationException ex)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    static void Measure(Server server, string label, int requests, Action action)
    {
        int initial = server.Requests.Count;
        var sw = Stopwatch.StartNew();
        action();
        int actual = server.Requests.Count - initial;
        Check(actual == requests, label + " request count: " + actual);
        Console.WriteLine("{0}: {1} requests, {2} ms.", label, actual, sw.ElapsedMilliseconds);
    }

    static void VerifyCatalog()
    {
        using (var http = new Server())
        {
            http.Reply = target =>
            {
                if (target.Contains("page=2"))
                    return Html(Card("b", "Duplicate") + Card("c", "One &amp; Two", "Second Cut") + Card("d", "Excess") + Next("test", 3));
                return Html(Card("a", "First", "Main Theme", "/uploads/audio/a.mp3") + Card("b", "Second") + Next("test", 2));
            };
            var scraper = Create(http);
            List<MediaFile> list = null;
            Measure(http, "Cold catalog", 2, () => list = Search(scraper, "test"));
            Check(list.Select(x => x.Title).SequenceEqual(new[] { "First", "Second", "One & Two - Second Cut" }), "site order, distinct songs, decoded title/version");
            Check(http.Requests.All(x => x.StartsWith("/search?")) && !http.Requests.Any(x => x.Contains("page=3")),
                "result cap stops pagination and search fetches zero details");
            Check(list[0].Streams.AudioStreams.Count == 1 && list[1].Streams.AudioStreams.Count == 0, "direct and deferred catalog entries coexist");

            list[0].Title = "Edited by caller";
            list[0].Streams.AudioStreams.Clear();
            Measure(http, "Warm catalog", 0, () =>
            {
                var warm = Search(scraper, "test");
                Check(warm[0].Title == "First" && warm[0].Streams.AudioStreams.Count == 1, "cache returns fresh media objects");
            });
            Measure(http, "Different title", 1, () => Check(Search(scraper, "other").Count == 2, "cache is scoped to query"));

            http.Reply = target => Html(Card("a", "First") + Next("cycle", 1));
            Measure(http, "Pagination cycle", 2, () => Check(Search(scraper, "cycle").Count == 1, "cyclic links terminate"));

            var expiring = Create(http, ttlMs: 70);
            http.Reply = target => Html(Card("a", "First"));
            Measure(http, "Cache expiry", 2, () =>
            {
                Search(expiring, "expire");
                Thread.Sleep(120);
                Search(expiring, "expire");
            });
            var bounded = Create(http);
            for (int i = 0; i < 65; i++) Search(bounded, "capacity" + i);
            Measure(http, "Capacity evicts oldest catalog", 1, () => Search(bounded, "capacity0"));
            Measure(http, "Newest catalog still cached", 0, () => Search(bounded, "capacity64"));

            http.Reply = target => Html("<div class='jp-title'><ul><li><a href='/old.html'>Legacy &amp; title</a></li></ul></div>");
            Check(Search(scraper, "legacy").Single().Title == "Legacy & title", "old public song markup still parses");
        }
    }

    static void VerifyDownloads()
    {
        using (var http = new Server())
        {
            http.Reply = target =>
            {
                switch (target.Split('?')[0])
                {
                    case "/search": return Html(Card("a", "First", audio: "/uploads/audio/a.mp3") + Card("b", "Second"));
                    case "/b.html": return Html("<a class='btn' href='/download.php?f=b'>Download MP3</a>");
                    case "/download.php": return new Reply { Status = "302 Found", Location = "/uploads/audio/b.mp3?download=1" };
                    default: return new Reply { Body = Mp3, Type = "audio/mpeg" };
                }
            };
            var scraper = Create(http);
            var list = Search(scraper, "download");
            Measure(http, "Download listed MP3", 1, () =>
                Check(MediaFiles.PrepareThemeDownload(list[0], null) && list[0].FileOriginal.Extension == ".mp3", "first listed track downloads without details"));
            Measure(http, "Download missing catalog URL", 3, () =>
                Check(MediaFiles.PrepareThemeDownload(list[1], null) && list[1].FileOriginal.HasMemoryStream, "selected song details + same-origin redirect resolve MP3"));
            Check(http.Requests.All(x => !x.StartsWith("/a.html")), "direct result never requests a song page");
            var second = Search(scraper, "download")[1];
            Measure(http, "Cached detail URL", 2, () => Check(MediaFiles.PrepareThemeDownload(second, null), "successful detail is reused"));

            http.Reply = target =>
            {
                if (target == "/other.html") return Html("<audio id='inlineAudioPlayer'><source type='audio/mpeg' src='/player.mp3'></audio>");
                if (target == "/player.mp3") return new Reply { Body = Mp3 };
                if (target.Contains("/search?")) return Html(Card("bad", "Invalid", audio: "/invalid.mp3") + Card("other", "Fallback"));
                return Html("<h1>Not MP3</h1>");
            };
            list = Search(scraper, "fallback");
            var selected = MediaFiles.SelectThemeDownload(list, null);
            Check(selected == list[1] && selected.FileOriginal.HasMemoryStream && !list[0].FileOriginal.HasMemoryStream,
                "automatic selection skips an unavailable result and uses the next available result");
        }
    }

    static void VerifyProductionTitle()
    {
        var log = new NLog.Targets.MemoryTarget { Layout = "${message}" };
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Fatal, log);
        NLog.LogManager.Configuration = config;
        using (var http = new Server())
        {
            const string title = "Star Trek: The Next Generation";
            http.Reply = target => Uri.UnescapeDataString(target).Contains("Star Trek - The Next Generation") ?
                Html(Card("Different_Track", "Unrelated") + Card("Star_Trek_-_The_Next_Generation", title, "Main Theme")) : Html(
                Card("hub", title).Replace("/hub.html", "/show/Star%20Trek%3A%20The%20Next%20Generation") +
                Card("wrong", "External result").Replace("/wrong.html", "https://example.test/wrong.html") +
                Card("overture", title, "Overture", "/uploads/audio/overture.mp3") +
                Card("suite", title, "Suite"));
            var scraper = Create(http);
            var candidates = Search(scraper, title);
            Check(http.Requests.Select(Uri.UnescapeDataString).SequenceEqual(new[] { "/search?q=" + title, "/search?q=Star Trek - The Next Generation" }),
                "the original title is tried first with one alternate lookup");
            Check(candidates.Select(item => item.Title).SequenceEqual(new[] { title, title + " - Overture", title + " - Suite" }),
                "exact alternate leads the original candidates and unrelated alternate results are excluded");
            Check(log.Logs.Any(line => line.Contains("requests=2; candidates=3") && line.Contains("examined=6; outcome=alternate-title")),
                "retrieval logs examination and accepted candidate counts");
            Search(scraper, title);
            Check(log.Logs.Any(line => line.Contains("requests=0; candidates=3") && line.Contains("outcome=cache-hit")),
                "warm catalog is distinguishable in the trace");
            http.Reply = target => Html(Card("Star_Trek_-_The_Next_Generation", title));
            Measure(http, "Main track already present", 1, () =>
                Check(Search(Create(http), title).Count == 1, "the alternate spelling is skipped when the original search has the main track"));
        }
    }

    static void VerifyFailureAndCancellation()
    {
        using (var http = new Server())
        {
            bool recovered = false;
            http.Reply = target => target.Contains("page=2") ?
                (recovered ? Html(Card("b", "Second")) : new Reply { Status = "503 Unavailable" }) :
                Html(Card("a", "First") + Next("partial", 2));
            var scraper = Create(http);
            Check(Search(scraper, "partial").Count == 1, "usable partial results survive a failed page");
            recovered = true;
            Measure(http, "Partial catalog retry", 2, () => Check(Search(scraper, "partial").Count == 2, "partial results do not poison cache"));

            http.Reply = target => target.Contains("page=2") ? Html("<h1>Unexpected page</h1>") : Html(Card("a", "First") + Next("markup", 2));
            Check(Search(scraper, "markup").Count == 1, "unrecognized next page leaves usable results");
            Measure(http, "Unrecognized page retry", 2, () => Search(scraper, "markup"));

            http.Reply = target => new Reply { Stall = true };
            var limited = Create(http, timeoutMs: 420);
            var clock = Stopwatch.StartNew();
            Check(Search(limited, "stalled").Count == 0, "deadline returns an empty catalog");
            Check(http.Closed.Wait(1000) && clock.ElapsedMilliseconds < 1100, "deadline physically closes stalled catalog body");
            Console.WriteLine("Stalled catalog closed in {0} ms.", clock.ElapsedMilliseconds);
        }
        using (var http = new Server())
        using (var cancel = new CancellationTokenSource())
        {
            http.Reply = target => target.StartsWith("/search?") ? Html(Card("a", "Theme", audio: "/a.mp3")) : new Reply { Stall = true };
            var candidate = Search(Create(http), "cancel").Single();
            var pending = Task.Run(() => MediaFiles.PrepareThemeDownload(candidate, () => cancel.IsCancellationRequested));
            Check(http.Started.Wait(1000), "selected audio transfer starts");
            var clock = Stopwatch.StartNew();
            cancel.Cancel();
            Check(!pending.GetAwaiter().GetResult(), "worker cancellation returns cleanly");
            Check(http.Closed.Wait(1000) && clock.ElapsedMilliseconds < 1000 && !candidate.FileOriginal.HasMemoryStream,
                "active audio cancellation discards incomplete bytes and closes socket");
            Console.WriteLine("Cancelled selected audio closed in {0} ms.", clock.ElapsedMilliseconds);
        }
    }

    static void Live()
    {
        var log = new NLog.Targets.MemoryTarget { Layout = "${message}" };
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Fatal, log);
        NLog.LogManager.Configuration = config;
        var clock = Stopwatch.StartNew();
        var cold = Scraper.FindThemes("Star Trek", null);
        Console.WriteLine("Live cold catalog: {0} candidates in {1} ms.", cold.Count, clock.ElapsedMilliseconds);
        Check(cold.Count == 20 && cold[0].Title.Contains("Star Trek"), "live catalog reaches existing limit");
        Check(cold[0].Streams.AudioStreams.Count == 1, "live search supplied the first MP3 URL");
        clock.Restart();
        var warm = new Scraper("Star Trek").ThemeList;
        Console.WriteLine("Live repeat: {0} candidates in {1} ms.", warm.Count, clock.ElapsedMilliseconds);
        Check(warm.Select(c => c.UrlWebsite).SequenceEqual(cold.Select(c => c.UrlWebsite)), "live warm order matches");
        clock.Restart();
        var selected = warm[0];
        Check(MediaFiles.PrepareThemeDownload(selected, null) && selected.FileOriginal.Extension == ".mp3", "selected live MP3 loaded");
        Console.WriteLine("Selected live MP3 validated in {0} ms.", clock.ElapsedMilliseconds);
        var deferred = cold[0];
        deferred.Streams.AudioStreams.Clear();
        clock.Restart();
        Check(MediaFiles.PrepareThemeDownload(deferred, null) && deferred.FileOriginal.Extension == ".mp3", "live song-page download selector and redirect");
        Console.WriteLine("Selected song-page fallback validated in {0} ms.", clock.ElapsedMilliseconds);
        foreach (var entry in log.Logs.Where(entry => entry.StartsWith("[TelevisionTunes]"))) Console.WriteLine(entry);
    }

    static void VerifyPickerDownload(string application)
    {
        using (var http = new Server())
        {
            http.Reply = target => target == "/picker.html" ? Html("<audio src='/picker.mp3'></audio>") :
                target == "/picker.mp3" ? new Reply { Body = Mp3 } : Html(Card("picker", "Picker"));
            var candidate = Search(Create(http), "picker").Single();
            var pickerType = Assembly.LoadFrom(Path.GetFullPath(application)).GetType("Ember_Media_Manager.dlgMediaFileSelect", true);
            object picker = Activator.CreateInstance(pickerType, Enums.ModifierType.MainTheme, false);
            using ((IDisposable)picker)
            using (var worker = new BackgroundWorker { WorkerSupportsCancellation = true })
            {
                pickerType.GetProperty("Result").SetValue(picker, candidate);
                var method = pickerType.GetMethod("bwDownloadMediaFile_DoWork", BindingFlags.NonPublic | BindingFlags.Instance);
                var result = new DoWorkEventArgs(null);
                Measure(http, "Picker downloads a deferred theme", 2, () => method.Invoke(picker, new object[] { worker, result }));
                Check(result.Result is bool success && success && candidate.FileOriginal.HasMemoryStream,
                    "the real picker worker downloads the selected item");
            }
        }
    }

    static string Card(string slug, string title, string version = "", string audio = "") =>
        "<div class=\"song-item-wrap\" data-song-id=\"1\">" +
        (audio == "" ? "" : "<div onclick=\"playInBar('" + audio + "','Example')\"></div>") +
        "<a class=\"song-info\" href=\"/" + slug + ".html\"><div class=\"song-title\">" + title +
        "</div><div class=\"song-version\">" + version + "</div></a></div>";

    static string Next(string query, int page) =>
        "<a rel='next' href='/search?q=" + query + "&amp;page=" + page + "'><b>Next</b></a>";

    static Reply Html(string content) => new Reply { Body = Encoding.UTF8.GetBytes("<main>" + content + "</main>"), Type = "text/html" };

    sealed class Reply
    {
        public string Status = "200 OK";
        public string Type = "text/html";
        public string Location;
        public byte[] Body = Array.Empty<byte>();
        public bool Stall;
    }

    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        public readonly ConcurrentQueue<string> Requests = new ConcurrentQueue<string>();
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        public readonly ManualResetEventSlim Closed = new ManualResetEventSlim();
        public volatile Func<string, Reply> Reply;
        public string Url => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";

        public Server()
        {
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }

        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                ThreadPool.QueueUserWorkItem(_ => Serve(client));
            }
        }

        void Serve(TcpClient client)
        {
            bool stalled = false;
            try
            {
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                {
                    string target = reader.ReadLine().Split(' ')[1];
                    for (string line = reader.ReadLine(); !string.IsNullOrEmpty(line); line = reader.ReadLine()) { }
                    Requests.Enqueue(target);
                    var response = Reply(target);
                    stalled = response.Stall;
                    string location = response.Location == null ? "" : "Location: " + response.Location + "\r\n";
                    var header = Encoding.ASCII.GetBytes("HTTP/1.1 " + response.Status + "\r\nContent-Type: " +
                        response.Type + "\r\n" + location + "Content-Length: " + (stalled ? 9000 : response.Body.Length) + "\r\nConnection: close\r\n\r\n");
                    stream.Write(header, 0, header.Length);
                    if (stalled)
                    {
                        stream.WriteByte(73);
                        Started.Set();
                        if (stream.ReadByte() == -1) Closed.Set();
                    }
                    else stream.Write(response.Body, 0, response.Body.Length);
                }
            }
            catch (IOException) { if (stalled) Closed.Set(); }
        }

        public void Dispose()
        {
            listener.Stop();
            accept.Join();
        }
    }
}
