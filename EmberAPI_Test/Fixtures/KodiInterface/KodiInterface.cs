using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;
using Newtonsoft.Json.Linq;

// Updating Kodi keeps what only Kodi knows (watched marks, ratings, its own images), reaches every configured Kodi, and removes nothing unasked.
// Uses two small local servers that answer like Kodi 22, and a hidden desktop for the settings window. --shot saves a picture of that window.
static class KodiInterface
{
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr s);
    [DllImport("user32", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string type, string title);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
    [DllImport("user32")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static int checks, failed;
    static Assembly module;
    static Type tHost, tSource, tApi, tModule;
    static string root;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    // A Kodi with one movie, one show, one episode and one movie set.
    sealed class FakeKodi
    {
        public readonly int Port;
        public readonly List<JObject> Requests = new List<JObject>();
        public readonly Dictionary<string, string[]> Folders = new Dictionary<string, string[]>();
        public JObject MovieArt = new JObject();
        public JObject ShowArt = new JObject();
        public string StoredFile; // the only movie in the library, with the path that Kodi uses
        public int Silent; // questions about the scan that get no answer while it is running
        public bool Scanning, Empty, Stale, ScanStarts; public int Stopped; // Stopped: how often a scan was stopped by another request, as Kodi does;  Empty: a library without movies, Stale: only the answer about videos is old
        public int FailingEpisode, Delay, ClosesAfter = -1; // number of answers until this Kodi is closed

        public JArray Episodes;
        public JObject FoundByScan;

        public FakeKodi()
        {
            HttpListener server;
            for (var random = new Random(Guid.NewGuid().GetHashCode()); ;)
            {
                Port = random.Next(20000, 60000);
                server = new HttpListener();
                server.Prefixes.Add("http://localhost:" + Port + "/");
                try { server.Start(); break; } catch (HttpListenerException) { }
            }
            new Thread(() =>
            {
                while (true)
                {
                    var context = server.GetContext();
                    JObject request;
                    using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) request = JObject.Parse(reader.ReadToEnd());
                    if (ClosesAfter == 0) { context.Response.Abort(); continue; }
                    if (ClosesAfter > 0) ClosesAfter--;
                    lock (Requests) Requests.Add(request);
                    if (Delay > 0) Thread.Sleep(Delay);
                    var result = Answer((string)request["method"], request["params"] as JObject ?? new JObject());
                    var answer = new JObject { ["jsonrpc"] = "2.0", ["id"] = request["id"] };
                    if (result == null) answer["error"] = new JObject { ["code"] = -32602, ["message"] = "Invalid params." }; else answer["result"] = result;
                    var bytes = Encoding.UTF8.GetBytes(answer.ToString());
                    context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    context.Response.Close();
                }
            }) { IsBackground = true }.Start();
        }

        JToken Answer(string method, JObject p)
        {
            var movie = new JObject { ["movieid"] = 1, ["title"] = "Film", ["file"] = StoredFile, ["playcount"] = 1, ["lastplayed"] = "2026-11-01 20:00:00", ["userrating"] = 8, ["art"] = MovieArt, ["uniqueid"] = new JObject { ["tmdb"] = "1", ["old"] = "x" } };
            var show = new JObject { ["tvshowid"] = 2, ["title"] = "Show", ["art"] = ShowArt, ["uniqueid"] = new JObject() };
            var episode = new JObject { ["episodeid"] = 3, ["title"] = "Episode", ["episode"] = 1, ["season"] = 1, ["playcount"] = 1, ["lastplayed"] = "2026-11-02 20:00:00", ["art"] = new JObject { ["thumb"] = "image://video@x/" } };
            var set = new JObject { ["setid"] = 4, ["title"] = "Set", ["art"] = new JObject { ["fanart"] = "image://http%3a%2f%2fexample.invalid%2ff.jpg/" } };
            // like Kodi: an empty text in a list rejects the whole item
            if (method.Contains(".Set") && p.Properties().Any(v => v.Value is JArray list && list.Any(t => string.IsNullOrWhiteSpace((string)t)))) return null;
            switch (method)
            {
                case "JSONRPC.Ping": return "pong";
                case "JSONRPC.Version": return new JObject { ["version"] = new JObject { ["major"] = 13, ["minor"] = 2000, ["patch"] = 0 } };
                case "VideoLibrary.GetMovies":
                    if (StoredFile != null)
                    {
                        // like Kodi: the whole name of the entry, or a part of it
                        var rule = p["filter"]["and"][1]; string wanted = (string)rule["value"], stored = StoredFile.StartsWith("stack://") ? StoredFile : StoredFile.Split('/').Last();
                        bool match = (string)rule["operator"] == "contains" ? stored.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0 : string.Equals(stored, wanted, StringComparison.OrdinalIgnoreCase);
                        return new JObject { ["movies"] = match ? new JArray(movie) : new JArray() };
                    }
                    return new JObject { ["movies"] = Empty ? new JArray() : new JArray(movie) };
                case "VideoLibrary.GetMovieDetails": return new JObject { ["moviedetails"] = movie };
                case "VideoLibrary.GetTVShows": return new JObject { ["tvshows"] = Empty ? new JArray() : new JArray(show) };
                case "VideoLibrary.GetTVShowDetails": return new JObject { ["tvshowdetails"] = show };
                case "VideoLibrary.GetSeasons": return new JObject { ["seasons"] = new JArray(new JObject { ["seasonid"] = 5, ["season"] = 1, ["label"] = "Season 1" }) };
                case "VideoLibrary.GetSeasonDetails": return new JObject { ["seasondetails"] = new JObject { ["seasonid"] = 5, ["season"] = 1, ["label"] = "Season 1", ["art"] = new JObject() } };
                case "VideoLibrary.SetEpisodeDetails": return FailingEpisode > 0 && ((string)p["title"]).EndsWith(" " + FailingEpisode) ? null : (JToken)"OK";
                case "VideoLibrary.GetEpisodes":
                    var fileRule = (p["filter"]?["and"] as JArray)?.FirstOrDefault(f => (string)f["field"] == "filename");
                    if (Episodes != null && fileRule != null) return new JObject { ["episodes"] = new JArray(Episodes.Where(e => ((string)e["file"]).EndsWith("/" + (string)fileRule["value"])).Select(e => Asked((JObject)e, p))) };
                    return new JObject { ["episodes"] = Episodes ?? new JArray(episode) };
                case "VideoLibrary.GetEpisodeDetails": return new JObject { ["episodedetails"] = Episodes?.FirstOrDefault(e => (int)e["episodeid"] == (int)p["episodeid"]) ?? episode };
                case "VideoLibrary.GetMovieSets": return new JObject { ["sets"] = new JArray(set) };
                case "VideoLibrary.GetMovieSetDetails": return new JObject { ["setdetails"] = set };
                case "XBMC.GetInfoBooleans" when Scanning && Silent > 0: Silent--; return null;
                case "XBMC.GetInfoBooleans": return (string)p["booleans"][0] == "Library.IsScanning" ? new JObject { ["Library.IsScanning"] = Scanning && !Stale } : new JObject { ["Library.IsScanningVideo"] = Scanning };
                case "Textures.GetTextures": return new JObject { ["textures"] = new JArray() };
                case "Settings.GetSettingValue": return new JObject { ["value"] = "/storage/Movies/MovieSets/" };
                case "Files.GetSources": return new JObject { ["sources"] = new JArray(Folders.Keys.Where(k => k.Split('/').Length == 4).Select(k => new JObject { ["file"] = k, ["label"] = k })) };
                case "Files.GetDirectory":
                    var folder = (string)p["directory"];
                    return Folders.ContainsKey(folder) ? new JObject { ["files"] = new JArray(Folders[folder].Select(n => new JObject { ["file"] = folder + n + "/", ["label"] = n, ["filetype"] = "directory" })) } : null;
                case "VideoLibrary.Scan":
                    if (FoundByScan != null) { Episodes.Add(FoundByScan); FoundByScan = null; }
                    if (Scanning && !Stale) { Scanning = false; Stopped++; } else if (ScanStarts) Scanning = true;
                    return "OK";
                default: return "OK";
            }
        }

        // like Kodi: the ID, the label and only the fields that were asked for
        static JObject Asked(JObject item, JObject p)
        {
            var fields = (p["properties"] as JArray)?.Select(f => (string)f).ToList() ?? new List<string>();
            return new JObject(item.Properties().Where(f => f.Name == "episodeid" || f.Name == "label" || fields.Contains(f.Name)));
        }
        public JObject Last(string method) { lock (Requests) return Requests.LastOrDefault(r => (string)r["method"] == method)?["params"] as JObject; }
        public int Count(string part) { lock (Requests) return Requests.Count(r => ((string)r["method"]).Contains(part)); }
        public void Clear() { lock (Requests) Requests.Clear(); }
    }

    static void Set(object target, string name, object value) => target.GetType().GetProperty(name).SetValue(target, value);
    static object NewHost(FakeKodi kodi, string label, string movies, string tv)
    {
        var host = Activator.CreateInstance(tHost, true);
        Set(host, "Label", label); Set(host, "Address", "localhost"); Set(host, "Port", kodi.Port); Set(host, "RealTimeSync", true); Set(host, "MovieSetArtworksPath", "/storage/Movies/MovieSets/");
        AddSource(host, root + @"\Movies\Action", movies, Enums.ContentType.Movie);
        AddSource(host, root + @"\TV", tv, Enums.ContentType.TV);
        return host;
    }
    static void AddSource(object host, string local, string remote, Enums.ContentType type)
    {
        var source = Activator.CreateInstance(tSource, true);
        Set(source, "LocalPath", local); Set(source, "RemotePath", remote); Set(source, "ContentType", type);
        ((IList)tHost.GetProperty("Sources").GetValue(host)).Add(source);
    }
    static object Api(object host, bool automatic = false) => tApi.GetConstructors()[0].Invoke(new[] { host, automatic });
    static bool Update(object host, string method, Database.DBElement element)
    {
        var info = tApi.GetMethod(method);
        var args = new object[info.GetParameters().Length];
        args[0] = element; if (args.Length > 1) args[1] = false;
        return Task.Run(() => (Task<bool>)info.Invoke(Api(host), args)).Result;
    }
    // why an update failed, or null if it worked
    static string Why(object host, string method, Database.DBElement element)
    {
        object api = Api(host); var info = tApi.GetMethod(method);
        var args = new object[info.GetParameters().Length];
        args[0] = element; if (args.Length > 1) args[1] = false;
        return Task.Run(() => (Task<bool>)info.Invoke(api, args)).Result ? null : (string)tApi.GetProperty("FailureReason", Any).GetValue(api);
    }
    static T Static<T>(string name, params object[] args) => (T)tApi.GetMethods(Any).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(null, args);
    static string Touch(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, "x"); return path; }

    static Database.DBElement Movie(int playcount = 0)
    {
        string name = root + @"\Movies\Action\Film\Film";
        var element = new Database.DBElement(Enums.ContentType.Movie) { Filename = name + ".mkv", NfoPath = name + ".nfo", IsOnline = true, Source = new Database.DBSource { Path = root + @"\Movies\Action" }, Movie = new Movie { Title = "Film", Plot = "New", PlayCount = playcount } };
        element.ImagesContainer = new ImagesContainer();
        element.ImagesContainer.Poster.LocalFilePath = name + "-poster.jpg";
        element.Movie.UniqueIDs.TMDbId = 2;
        return element;
    }
    static Database.DBElement Show()
    {
        var element = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = root + @"\TV\Show", NfoPath = root + @"\TV\Show\tvshow.nfo", IsOnline = true, Source = new Database.DBSource { Path = root + @"\TV" }, TVShow = new TVShow { Title = "Show", Runtime = "45" } };
        element.ImagesContainer = new ImagesContainer();
        element.TVShow.UniqueIDs.TVDbId = 77;
        return element;
    }

    static void Paths()
    {
        Func<string, string, string, string> translate = (path, local, remote) => Static<string>("TranslatePath", path, local, remote);
        Check(translate(@"G:\NAS\Movies\Action\A\a.mkv", @"g:\nas\movies", "/storage/Movies/") == "/storage/Movies/Action/A/a.mkv", "folder on Linux");
        Check(translate(@"G:\Movies\A\", @"G:\Movies\", "smb://nas/Movies") == "smb://nas/Movies/A/", "network address, end of a folder stays");
        Check(translate(@"G:\Movies\A\a.mkv", @"G:\Movies", @"\\nas\m$\Movies\") == @"\\nas\m$\Movies\A\a.mkv", "hidden share");
        Check(translate(@"G:\Movies Shared\a.mkv", @"G:\Movies", "/m/") == "", "another folder with a similar name");
        Check(translate(@"G:\Movies", @"G:\Movies", "/m/") == "/m/", "the source itself");
        var host = Activator.CreateInstance(tHost, true);
        AddSource(host, @"G:\Movies", "/all/", Enums.ContentType.Movie); AddSource(host, @"G:\Movies\Kids", "/kids/", Enums.ContentType.Movie); AddSource(host, @"G:\TV", "", Enums.ContentType.TV);
        var remote2 = tApi.GetMethod("GetRemotePath");
        Check((string)remote2.Invoke(Api(host), new object[] { @"G:\Movies\Kids\a.mkv" }) == "/kids/a.mkv", "the nearest source is used");
        Check((string)remote2.Invoke(Api(host), new object[] { @"G:\TV\a.mkv" }) == "", "a source without a Kodi folder is unknown");
    }

    static void Artwork()
    {
        var ember = new Dictionary<string, string> { ["poster"] = "/p.jpg", ["banner"] = null, ["fanart"] = null, ["keyart"] = "", ["clearart"] = null };
        var kodi = new Dictionary<string, string> { ["poster"] = "image://old/", ["banner"] = "image:///storage/banner.jpg/", ["fanart"] = "image://https%3a%2f%2fexample.invalid%2ff.jpg/", ["keyart"] = "image:///k.jpg/", ["characterart"] = "image:///c.jpg/", ["fanart1"] = "image:///1.jpg/", ["fanart2"] = "image:///2.jpg/", ["fanart3"] = "image://http%3a%2f%2fexample.invalid%2f3.jpg/" };
        var changes = Static<Dictionary<string, string>>("GetArtworkChanges", ember, kodi, null);
        Check(changes.Count == 2 && changes["poster"] == "/p.jpg" && changes["banner"] == null, "only known images change: " + string.Join(",", changes.Keys));
        changes = Static<Dictionary<string, string>>("GetArtworkChanges", ember, kodi, new Dictionary<string, string> { ["fanart1"] = "/1.jpg", ["fanart4"] = "/4.jpg" });
        Check(changes.Count == 5 && changes["fanart1"] == "/1.jpg" && changes["fanart4"] == "/4.jpg" && changes["fanart2"] == null, "numbered fanart follows the disk: " + string.Join(",", changes.Keys));
        Check(Static<Dictionary<string, string>>("GetArtworkChanges", ember, null, null).Count == 1, "an item without images in Kodi");
        var ids = Static<Dictionary<string, string>>("GetUniqueIDChanges", new[] { new KeyValuePair<string, string>("imdb", "tt1"), new KeyValuePair<string, string>("imdb", "tt2"), new KeyValuePair<string, string>("tmdb", "") }, new Dictionary<string, string> { ["tvdb"] = "3" });
        Check(ids.Count == 2 && ids["imdb"] == "tt2" && ids["tvdb"] == null, "a repeated or empty ID does no harm");
    }

    static void Updates(FakeKodi kodi, object host)
    {
        Touch(root + @"\Movies\Action\Film\Film.mkv"); Touch(root + @"\Movies\Action\Film\Film.nfo"); Touch(root + @"\Movies\Action\Film\Film-poster.jpg");
        Touch(root + @"\Movies\Action\Film\Film-fanart1.jpg"); Touch(root + @"\Movies\Action\Film\fanart2.jpg"); Touch(root + @"\Movies\Action\Film\Other-fanart3.jpg");
        Touch(root + @"\TV\Show\tvshow.nfo"); Touch(root + @"\TV\Show\fanart1.jpg");
        kodi.MovieArt = new JObject { ["fanart1"] = "image://x/", ["characterart"] = "image://c/", ["set.poster"] = "image://s/" };
        kodi.ShowArt = new JObject { ["fanart1"] = "image://x/", ["fanart2"] = "image://gone/" };

        Check(Update(host, "UpdateInfo_Movie", Movie()), "movie updated");
        var sent = kodi.Last("VideoLibrary.SetMovieDetails");
        foreach (string name in new[] { "playcount", "lastplayed", "userrating", "rating", "runtime", "year", "imdbnumber" }) Check(sent[name] == null, "movie: " + name + " is not overwritten");
        var art = (JObject)sent["art"];
        Check((string)art["poster"] == "/storage/Movies/Action/Film/Film-poster.jpg" && (string)art["fanart1"] == "/storage/Movies/Action/Film/Film-fanart1.jpg" && (string)art["fanart2"] == "/storage/Movies/Action/Film/fanart2.jpg", "movie images: " + art);
        Check(art.Count == 3, "movie: other images stay, " + art.Count);
        Check((string)sent["uniqueid"]["tmdb"] == "2" && sent["uniqueid"]["old"].Type == JTokenType.Null, "movie IDs");
        Update(host, "UpdateInfo_Movie", Movie(3));
        Check((int?)kodi.Last("VideoLibrary.SetMovieDetails")["playcount"] == 3, "a higher watched count of Ember is added");

        Check(Update(host, "UpdateInfo_TVShow", Show()), "show updated");
        sent = kodi.Last("VideoLibrary.SetTVShowDetails");
        Check((int)sent["runtime"] == 2700, "show runtime in seconds, was " + sent["runtime"]);
        Check(sent["art"]["fanart1"].Type == JTokenType.String && sent["art"]["fanart2"].Type == JTokenType.Null, "show: a deleted numbered fanart goes, the others stay");

        var show = Show();
        var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { ShowPath = show.ShowPath, Filename = Touch(root + @"\TV\Show\S01E01.mkv"), Source = show.Source, IsOnline = true, TVShow = show.TVShow, TVEpisode = new EpisodeDetails { Title = "Episode", Season = 1, Episode = 1 } };
        episode.ImagesContainer = new ImagesContainer();
        Check(Update(host, "UpdateInfo_TVEpisode", episode), "episode updated");
        sent = kodi.Last("VideoLibrary.SetEpisodeDetails");
        foreach (string name in new[] { "playcount", "lastplayed", "userrating", "dateadded" }) Check(sent[name] == null, "episode: " + name + " is not overwritten");
        episode.TVEpisode.Directors = new List<string> { "" }; episode.TVEpisode.Credits = new List<string> { "Writer", " " };
        Check(Update(host, "UpdateInfo_TVEpisode", episode), "episode with an empty director updated");
        sent = kodi.Last("VideoLibrary.SetEpisodeDetails");
        Check(!sent["director"].Any() && sent["writer"].Count() == 1, "episode: only names with text are sent");
        var blank = Movie(); blank.Movie.Directors = new List<string> { "", "Director" }; blank.Movie.Studios = new List<string> { "" };
        Check(Update(host, "UpdateInfo_Movie", blank) && kodi.Last("VideoLibrary.SetMovieDetails")["director"].Count() == 1, "movie with an empty director and studio updated");

        var set = new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new Movieset { Title = "Set" } };
        set.ImagesContainer = new ImagesContainer();
        set.ImagesContainer.Poster.LocalFilePath = root + @"\Sets\Set\poster.jpg";
        Check(Update(host, "UpdateInfo_MovieSet", set), "movie set updated");
        art = (JObject)kodi.Last("VideoLibrary.SetMovieSetDetails")["art"];
        Check(art.Count == 1 && (string)art["poster"] == "/storage/Movies/MovieSets/Set/poster.jpg", "movie set images: " + art);
    }

    // Kodi joins "CD1" and "CD2", but also "Part 1" and "Part 2" of different movies
    static void Stacks(FakeKodi kodi, object host)
    {
        const string folder = "/storage/Movies/Action/";
        string reason = null;
        Func<string, bool> update = name =>
        {
            kodi.Clear();
            var movie = Movie(); movie.Filename = Touch(root + @"\Movies\Action\" + name);
            var api = Api(host);
            bool done = Task.Run(() => (Task<bool>)tApi.GetMethod("UpdateInfo_Movie").Invoke(api, new object[] { movie, false, null, null })).Result;
            reason = (string)tApi.GetProperty("FailureReason", Any).GetValue(api);
            return done;
        };
        kodi.StoredFile = "stack://" + folder + "Girl,, Interrupted - CD01.avi , " + folder + "Girl,, Interrupted - CD02.avi";
        Check(update("Girl, Interrupted - CD01.avi"), "a movie in two files with a comma in its name: " + reason);
        kodi.StoredFile = "stack://" + folder + "Film - CD01.avi , " + folder + "Film - CD02.avi";
        Check(update("Film - CD01.avi"), "a movie in two files: " + reason);
        kodi.StoredFile = folder + "Lonely CD1.avi";
        Check(update("Lonely CD1.avi"), "the only part of a movie: " + reason);
        kodi.StoredFile = folder + "One, Two.mkv";
        Check(update("One, Two.mkv"), "a comma in the name of one file: " + reason);
        kodi.StoredFile = "stack://" + folder + "Bat,, Man Part 1.mkv , " + folder + "Bat,, Man Part 2.mkv";
        foreach (string name in new[] { "Bat, Man Part 1.mkv", "Bat, Man Part 2.mkv" })
        {
            Check(!update(name) && kodi.Count("SetMovieDetails") == 0, "a joined movie does not get the details of one part");
            Check(kodi.Count("VideoLibrary.Scan") == 0, "Kodi does not search for it, that would change nothing");
            Check(reason.Contains("one movie: Bat, Man Part 1.mkv, Bat, Man Part 2.mkv.") && reason.Contains("Part One"), "the reason names the files and the way out: " + reason);
        }
        Check(!update("Another Part 3.mkv") && reason.Contains("not in its library") && kodi.Count("VideoLibrary.Scan") == 1, "a movie that Kodi does not have: " + reason);
        kodi.StoredFile = null;
        var elsewhere = Movie(); elsewhere.Filename = Touch(root + @"\Elsewhere\Film.mkv"); elsewhere.Source.Path = root + @"\Elsewhere";
        var other = Api(host);
        Check(!Task.Run(() => (Task<bool>)tApi.GetMethod("UpdateInfo_Movie").Invoke(other, new object[] { elsewhere, false, null, null })).Result, "a folder without a Kodi folder");
        reason = (string)tApi.GetProperty("FailureReason", Any).GetValue(other);
        Check(reason.Contains(@"\Elsewhere") && reason.Contains("settings of the Kodi Interface"), "it is named: " + reason);
    }

    // a Kodi that reported a running scan forever stopped all updates (found in 1.17.0)
    static void EndlessScan(FakeKodi kodi, object host)
    {
        var limit = tApi.GetField("ScanWaitItem", Any); var normal = limit.GetValue(null);
        kodi.Clear(); kodi.Empty = true; kodi.ScanStarts = true;
        limit.SetValue(null, TimeSpan.FromSeconds(1.5));
        var clock = Stopwatch.StartNew();
        Check(!Update(host, "UpdateInfo_Movie", Movie()), "a movie that Kodi does not find is not updated");
        Check(clock.ElapsedMilliseconds >= 1400 && clock.ElapsedMilliseconds < 8000, "an endless scan ends at the time limit: " + clock.ElapsedMilliseconds + " ms");
        limit.SetValue(null, TimeSpan.FromSeconds(30));
        clock.Restart(); Update(host, "UpdateInfo_Movie", Movie());
        Check(clock.ElapsedMilliseconds < 12000, "the next movie does not wait for the whole time again: " + clock.ElapsedMilliseconds + " ms");
        Check(kodi.Stopped == 0 && kodi.Count("VideoLibrary.Scan") == 1, "a running scan is not stopped by the next movie: " + kodi.Stopped + ", " + kodi.Count("VideoLibrary.Scan"));
        string reason = Why(host, "UpdateInfo_Movie", Movie());
        Check(reason.Contains("is scanning its library") && kodi.Stopped == 0, "the reason names the scan: " + reason);
        kodi.Scanning = false; kodi.ScanStarts = false; Update(host, "UpdateInfo_Movie", Movie());
        kodi.Clear(); kodi.ScanStarts = true;
        Task.Delay(6500).ContinueWith(t => { kodi.Empty = false; kodi.Scanning = false; });
        Check(Update(host, "UpdateInfo_Movie", Movie()) && kodi.Count("SetMovieDetails") == 1, "after a finished scan the full time counts again and the new movie is updated");
        // no answer is not the end of the scan
        kodi.Clear(); kodi.Empty = true; kodi.Silent = 2;
        Task.Delay(4500).ContinueWith(t => { kodi.Empty = false; kodi.Scanning = false; });
        Check(Update(host, "UpdateInfo_Movie", Movie()) && kodi.Count("SetMovieDetails") == 1, "a new movie is updated although Kodi did not answer for a moment");
        kodi.Empty = true; kodi.Silent = 1000; clock.Restart();
        Check(!Update(host, "UpdateInfo_Movie", Movie()) && clock.ElapsedMilliseconds > 7000 && clock.ElapsedMilliseconds < 25000, "a Kodi that never answers is given up: " + clock.ElapsedMilliseconds + " ms");
        kodi.Silent = 0;
        // a minimized Kodi repeats an old answer, found by asking the other way
        var cross = tApi.GetField("ScanWaitCrossCheck", Any); var minute = cross.GetValue(null); cross.SetValue(null, TimeSpan.FromSeconds(1.5));
        kodi.Empty = true; kodi.Scanning = false; kodi.Stale = true;
        clock.Restart(); Update(host, "UpdateInfo_Movie", Movie());
        Check(clock.ElapsedMilliseconds >= 1400 && clock.ElapsedMilliseconds < 8000, "an old answer is noticed before the time limit: " + clock.ElapsedMilliseconds + " ms");
        kodi.Stale = false; kodi.ScanStarts = false; cross.SetValue(null, minute);
        kodi.Empty = false; kodi.Scanning = false; limit.SetValue(null, normal); Update(host, "UpdateInfo_Movie", Movie());
    }

    static void TwoKodis(FakeKodi first, FakeKodi second, object firstHost, object secondHost)
    {
        first.Clear(); second.Clear();
        var instance = Activator.CreateInstance(tModule);
        var settings = tModule.GetField("_SpecialSettings", Any).GetValue(instance);
        var hosts = (IList)settings.GetType().GetProperty("Hosts").GetValue(settings);
        hosts.Add(firstHost); hosts.Add(secondHost);
        var run = tModule.GetMethod("RunGeneric");
        Action<Enums.ModuleEventType> send = type => run.Invoke(instance, new object[] { type, null, null, Movie() });
        Func<bool> busy = () => (bool)tModule.GetProperty("IsBusy").GetValue(instance);
        Action wait = () => { var clock = Stopwatch.StartNew(); while (busy() && clock.ElapsedMilliseconds < 20000) { Application.DoEvents(); Thread.Sleep(5); } Check(!busy(), "tasks finished"); };

        Parallel.For(0, 20, i => send(Enums.ModuleEventType.Sync_Movie));
        wait();
        Check(first.Count("SetMovieDetails") == 20 && second.Count("SetMovieDetails") == 20, "saves from several threads reach both Kodis: " + first.Count("SetMovieDetails") + " and " + second.Count("SetMovieDetails"));
        foreach (var kodi in new[] { first, second })
        {
            int scans = kodi.Count("VideoLibrary.Scan"); var scan = kodi.Last("VideoLibrary.Scan");
            Check(scans >= 1 && scans <= 3, "the home screen is reloaded after the saves, not after each one: " + scans);
            Check((string)scan["directory"] == "special://temp/ember-reload-home-screen/" && (bool?)scan["showdialogs"] == false, "only an empty folder is scanned: " + scan);
            lock (kodi.Requests) Check((string)kodi.Requests.Last()["method"] == "VideoLibrary.Scan", "the reload comes last");
        }
        first.Clear(); first.Scanning = true;
        send(Enums.ModuleEventType.Sync_Movie); wait();
        Check(first.Count("SetMovieDetails") == 1 && first.Count("VideoLibrary.Scan") == 0, "a running scan of Kodi is not stopped");
        first.Scanning = false;
        Check((string)second.Last("VideoLibrary.SetMovieDetails")["art"]["poster"] == @"\\nas\Movies\Action\Film\Film-poster.jpg", "each Kodi gets its own paths");
        send(Enums.ModuleEventType.Remove_Movie); wait();
        Check(first.Count("RemoveMovie") + second.Count("RemoveMovie") == 0, "nothing is removed from Kodi unless it is wanted");
        Set(secondHost, "RemoveItems", true);
        send(Enums.ModuleEventType.Remove_Movie); wait();
        Check(first.Count("RemoveMovie") == 0 && second.Count("RemoveMovie") == 1, "removed only from the Kodi where it is wanted");
        second.Empty = true;
        foreach (string action in new[] { "Remove_Movie", "Remove_TVShow" })
            Check(Update(secondHost, action, action == "Remove_Movie" ? Movie(0) : Show()), action + ": what Kodi does not have needs no removal");
        var nameless = Show(); nameless.ShowPath = root + @"\TV\Stuart";
        Touch(nameless.ShowPath + @"\Stuart Little 1.avi");
        string reason = Why(secondHost, "UpdateInfo_TVShow", nameless);
        Check(reason != null && reason.Contains("no season and episode number"), "a show without numbered files is explained: " + reason);
        Touch(nameless.ShowPath + @"\Stuart S01E01.avi");
        if (Master.eSettings.TVShowMatching.Count == 0) Master.eSettings.TVShowMatching.Add(new Settings.regexp { ID = 0, byDate = false, defaultSeason = -2, Regexp = @"s([0-9]+)[ ._-]*e([0-9]+)([^\\/]*)$" });
        reason = Why(secondHost, "UpdateInfo_TVShow", nameless);
        Check(reason != null && reason.Contains("still not in its library"), "a show with a numbered file has another reason: " + reason);
        second.Empty = false; second.Clear();
        Set(secondHost, "RemoveItems", false);

        // a folder that only the first Kodi has
        AddSource(firstHost, root + @"\Movies\Extra", "/storage/Extra/", Enums.ContentType.Movie);
        first.Clear(); second.Clear();
        var extra = Movie(); extra.Filename = Touch(root + @"\Movies\Extra\Film\Film.mkv");
        run.Invoke(instance, new object[] { Enums.ModuleEventType.Sync_Movie, null, null, extra }); wait();
        Check(first.Count("SetMovieDetails") == 1 && second.Count("") == 0, "a Kodi without this folder is left alone: " + first.Count("SetMovieDetails") + ", " + second.Count(""));

        // the first Kodi is switched off
        Set(firstHost, "Address", "localhost"); Set(firstHost, "Port", 1);
        second.Clear();
        var time = Stopwatch.StartNew();
        for (int i = 0; i < 10; i++) send(Enums.ModuleEventType.Sync_Movie);
        wait();
        Check(second.Count("SetMovieDetails") == 10, "one Kodi that is off does not stop the other");
        Check(time.ElapsedMilliseconds < 12000, "a Kodi that is off is asked once, took " + time.ElapsedMilliseconds + " ms");
        Set(firstHost, "Port", first.Port);
    }

    // One save of a show: every part is sent once, the user gets one message, and only real failures open a window.
    static void Messages(FakeKodi kodi, object host, bool shot)
    {
        kodi.Clear();
        var instance = Activator.CreateInstance(tModule);
        var settings = tModule.GetField("_SpecialSettings", Any).GetValue(instance);
        ((IList)settings.GetType().GetProperty("Hosts").GetValue(settings)).Add(host);
        tModule.GetField("_Enabled", Any).SetValue(instance, true);
        ModulesManager.Instance.externalGenericModules.Add(new ModulesManager._externalGenericModuleClass { ProcessorModule = (Interfaces.GenericModule)instance });
        Master.eSettings.GeneralNotificationInformation = Master.eSettings.GeneralNotificationError = true;
        var messages = new List<string>();
        Notifications.ShowNotification += (timeout, title, message, icon) => { lock (messages) messages.Add(message); };
        Action finish = () => Notifications.FinishGroups(Notifications.Type.Information); // forgets how many have been shown
        Func<bool> busy = () => (bool)tModule.GetProperty("IsBusy").GetValue(instance);
        bool seen = false;
        using (var main = new Form { Text = "Main", ClientSize = new Size(800, 400), StartPosition = FormStartPosition.Manual })
        {
            var strip = new ToolStrip(); main.Controls.Add(strip);
            foreach (var field in tModule.GetFields(Any).Where(f => f.Name.Contains("TaskManager"))) strip.Items.Add((ToolStripItem)field.GetValue(instance));
            main.Show();
            tModule.GetMethod("RefreshTaskManager", Any).Invoke(instance, null);
            Func<int> visible = () => strip.Items.Cast<ToolStripItem>().Count(i => i.Available);
            Action<int> pump = ms => { var clock = Stopwatch.StartNew(); while (clock.ElapsedMilliseconds < ms || busy()) { Application.DoEvents(); if (visible() > 0) seen = true; Thread.Sleep(5); if (clock.ElapsedMilliseconds > 20000) break; } };
            Func<Form> window = () => Application.OpenForms.Cast<Form>().SingleOrDefault(f => f.GetType().Name == "dlgFailures");
            Check(strip.Items.Count == 11 && visible() == 0, "the task manager is hidden without tasks: " + visible());

            var show = Show();
            foreach (int season in new[] { 0, 1 }) show.Seasons.Add(new Database.DBElement(Enums.ContentType.TVSeason) { ShowPath = show.ShowPath, Source = show.Source, IsOnline = true, ImagesContainer = new ImagesContainer(), TVSeason = new SeasonDetails { Season = season } });
            show.Seasons[1].ImagesContainer.Poster.LocalFilePath = Touch(root + @"\TV\Show\season01-poster.jpg");
            Action<int, int, bool> add = (season, number, file) =>
            {
                var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { ShowPath = show.ShowPath, Source = show.Source, IsOnline = true, ImagesContainer = new ImagesContainer(), TVEpisode = new EpisodeDetails { Title = "Episode " + number, Season = season, Episode = number } };
                if (file) episode.Filename = Touch(root + @"\TV\Show\S0" + season + "E0" + number + ".mkv");
                show.Episodes.Add(episode);
            };
            // a new show: its episodes are not in the database yet
            Master.DB.Save_TVShow(ref show, false, true, true, false); pump(100);
            Check(kodi.Count("SetSeasonDetails") >= 1, "the season of a new show is sent");
            // the season 0 of this Kodi is unknown, and Ember does not list its episodes as missing yet
            finish(); window()?.Close(); messages.Clear(); kodi.Clear();
            for (int i = 1; i <= 4; i++) add(1, i, true);
            add(0, 1, false); add(0, 2, false);
            foreach (var episode in show.Episodes) episode.ShowID = show.ID;
            Master.DB.Save_TVShow(ref show, false, true, true, true);
            pump(100);
            Check(kodi.Count("SetTVShowDetails") == 1 && kodi.Count("SetEpisodeDetails") == 4 && kodi.Count("SetSeasonDetails") == 1, "everything is sent once: " + kodi.Count("SetTVShowDetails") + " show, " + kodi.Count("SetSeasonDetails") + " season, " + kodi.Count("SetEpisodeDetails") + " episodes");
            Check(messages.Count == 1 && messages[0] == "One | Show: Sync OK", "one message for the show: " + string.Join("; ", messages));
            Check(window() == null, "specials without videos are no failure");
            Check(kodi.Count("VideoLibrary.Scan") == 1, "Kodi does not search for specials without videos: " + kodi.Count("VideoLibrary.Scan"));

            messages.Clear(); kodi.FailingEpisode = 3; kodi.Clear();
            Master.DB.Save_TVShow(ref show, false, true, true, true);
            pump(100);
            var failures = window();
            Check(failures != null && failures.Visible, "a failure opens a window");
            var list = failures.Controls.OfType<ListView>().Single();
            Check(list.Items.Count == 1 && list.Items[0].SubItems[1].Text == "Show S01E03 Episode 3" && list.Items[0].Text == "One", "it names the episode: " + string.Join("; ", list.Items.Cast<ListViewItem>().Select(i => i.Text + " " + i.SubItems[1].Text)));
            Check(list.Items[0].SubItems[2].Text.StartsWith("Kodi ") && failures.Controls.OfType<TextBox>().Single().Text == list.Items[0].SubItems[2].Text, "and the reason: " + list.Items[0].SubItems[2].Text);
            // sent by a library update or a save: nothing to say about a movie without NFO, a short note if Kodi does not have it yet
            Action<Database.DBElement> automatic = movie => { tModule.GetMethod("RunGeneric").Invoke(instance, new object[] { Enums.ModuleEventType.Sync_Movie, null, null, movie }); pump(100); };
            Action<Database.DBElement> byHand = movie =>
            {
                var task = Activator.CreateInstance(tModule.GetNestedType("KodiTask", Any));
                foreach (var part in new Dictionary<string, object> { ["mDBElement"] = movie, ["mHost"] = host, ["mType"] = Enums.ModuleEventType.Sync_Movie }) task.GetType().GetField(part.Key, Any).SetValue(task, part.Value);
                tModule.GetMethod("AddTask", Any).Invoke(instance, new[] { task }); pump(100);
            };
            var unscraped = Movie(); unscraped.NfoPath = ""; unscraped.Movie.Title = "Never scraped";
            messages.Clear();
            automatic(unscraped);
            Check(list.Items.Count == 1 && messages.Count == 0, "a new movie without NFO is no failure: " + list.Items.Count + " " + string.Join("; ", messages));
            var absent = Movie(); absent.Movie.Title = "Not in Kodi"; kodi.Empty = true;
            automatic(absent);
            Check(list.Items.Count == 1 && messages.Count == 1 && messages[0].StartsWith("Not in Kodi is saved in Ember. It is not in the library of the Kodi \"One\" yet."), "a movie that Kodi does not have yet is no failure: " + string.Join("; ", messages));
            byHand(absent);
            Check(list.Items.Count == 2 && list.Items[1].SubItems[2].Text.Contains("still not in its library"), "it is one if the user sends it");
            list.Items[1].Remove(); kodi.Empty = false;
            byHand(unscraped);
            var row = list.Items.Cast<ListViewItem>().SingleOrDefault(i => i.SubItems[1].Text == "Never scraped");
            Check(row != null && row.SubItems[2].Text.Contains("Scrape it in Ember first"), "a movie that was never scraped says so");
            if (shot) { kodi.StoredFile = "stack:///storage/Movies/Action/Batman Knightfall Part 1.mkv , /storage/Movies/Action/Batman Knightfall Part 2.mkv"; var joined = Movie(); joined.Filename = Touch(root + @"\Movies\Action\Batman Knightfall Part 2.mkv"); joined.Movie.Title = "Batman: Knightfall Part 2"; tModule.GetMethod("RunGeneric").Invoke(instance, new object[] { Enums.ModuleEventType.Sync_Movie, null, null, joined }); pump(100); kodi.StoredFile = null; list.Items[0].Selected = false; list.Items[2].Selected = true; pump(50); }
            Check(!messages.Any(m => m.Contains("failed")), "no second message about the failure: " + string.Join("; ", messages));
            if (shot) using (var picture = new Bitmap(failures.Width, failures.Height)) { failures.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size)); picture.Save("dlgFailures.png"); }
            foreach (ListViewItem extra in list.Items.Cast<ListViewItem>().Where(i => !i.SubItems[1].Text.StartsWith("Show")).ToList()) extra.Remove();
            Master.DB.Save_TVShow(ref show, false, true, true, true);
            pump(100);
            Check(window() == failures && list.Items.Count == 1, "the same failure is listed once: " + list.Items.Count);

            finish(); kodi.FailingEpisode = 0; kodi.Clear(); messages.Clear();
            var again = failures.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().Single(b => b.Text == "Try Again");
            again.PerformClick(); pump(100);
            Check(window() == null && kodi.Count("SetTVShowDetails") == 1 && messages.SequenceEqual(new[] { "One | Show: Sync OK" }), "Try Again sends the show again and closes the window: " + kodi.Count("SetTVShowDetails"));

            finish(); messages.Clear();
            for (int i = 1; i <= 6; i++) { var movie = Movie(); movie.Movie.Title = "Saved " + i; automatic(movie); }
            Check(messages.Count == 3 && messages[2] == "One | Saved 3: Sync OK", "the first of many saves are shown: " + string.Join("; ", messages));
            finish();
            Check(messages.Count == 4 && messages[3] == "3 more items were sent to Kodi", "the others are one message: " + messages.Last());

            messages.Clear(); seen = false;
            var run = tModule.GetMethod("RunGeneric");
            for (int i = 0; i < 40; i++) { var movie = Movie(); movie.Movie.Title = "Film " + i; run.Invoke(instance, new object[] { Enums.ModuleEventType.Sync_Movie, null, null, movie }); }
            pump(900);
            Check(messages.Count >= 1 && messages.Count <= 2 && messages.Last().EndsWith(" items: Sync OK"), "one message for many movies: " + string.Join("; ", messages));
            kodi.Delay = 250;
            for (int i = 0; i < 3; i++) run.Invoke(instance, new object[] { Enums.ModuleEventType.Sync_Movie, null, null, Movie() });
            pump(100); kodi.Delay = 0;
            Check(seen, "the task manager is shown while a longer update runs");
            pump(100);
            Check(visible() == 0, "and hidden afterwards");
        }
        ModulesManager.Instance.externalGenericModules.Clear();
    }

    // A Kodi that was switched off gets the changes when it is running again, also after a restart of Ember.
    // The marks of Kodi are saved in Ember, and the main window is told that the show changed, not only the episode.
    static void WatchedMarks(FakeKodi kodi, object host)
    {
        var show = Show(); show.ShowPath = root + @"\TV\Show"; Touch(show.NfoPath);
        new System.Data.SQLite.SQLiteCommand("INSERT INTO tvshowsource(strName, strPath) VALUES('TV', '" + root + "\\TV')", Master.DB.MyVideosDBConn).ExecuteNonQuery();
        show.Source.ID = Master.DB.MyVideosDBConn.LastInsertRowId;
        show = Master.DB.Save_TVShow(ref show, false, false, false, false);
        var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { ShowID = show.ID, ShowPath = show.ShowPath, Filename = Touch(root + @"\TV\Show\S01E01.mkv"), NfoPath = Touch(root + @"\TV\Show\S01E01.nfo"), Source = show.Source, IsOnline = true, TVShow = show.TVShow, TVEpisode = new EpisodeDetails { Title = "Episode", Season = 1, Episode = 1 } };
        episode.ImagesContainer = new ImagesContainer();
        episode = Master.DB.Save_TVEpisode(episode, false, false, false, true, false);
        Check(show.ID > 0 && episode.ID > 0, "a show with an episode is in the database");
        var instance = Activator.CreateInstance(tModule);
        var settings = tModule.GetField("_SpecialSettings", Any).GetValue(instance); ((IList)settings.GetType().GetProperty("Hosts").GetValue(settings)).Add(host);
        var events = new List<string>();
        GenericEventHandler(instance, (type, id) => { lock (events) events.Add(type + " " + id); });
        foreach (var kind in new[] { Enums.ContentType.TVShow, Enums.ContentType.TVSeason, Enums.ContentType.TVEpisode })
        {
            new System.Data.SQLite.SQLiteCommand("UPDATE episode SET Playcount = NULL, iLastPlayed = NULL", Master.DB.MyVideosDBConn).ExecuteNonQuery();
            lock (events) events.Clear();
            var element = kind == Enums.ContentType.TVShow ? Master.DB.Load_TVShow(show.ID, true, true) : kind == Enums.ContentType.TVSeason ? Master.DB.Load_TVSeason(show.ID, 1, true, true) : Master.DB.Load_TVEpisode(episode.ID, true);
            var tTask = tModule.GetNestedType("KodiTask", Any); var task = Activator.CreateInstance(tTask);
            foreach (var field in new[] { ("mDBElement", (object)element), ("mHost", host), ("mInternalType", Enum.Parse(tModule.GetNestedType("InternalType", Any), "GetPlaycount")), ("mType", Enums.ModuleEventType.Task) })
            {
                var member = tTask.GetField(field.Item1, Any); if (member != null) member.SetValue(task, field.Item2); else tTask.GetProperty(field.Item1, Any).SetValue(task, field.Item2);
            }
            tModule.GetMethod("AddTask", Any).Invoke(instance, new[] { task });
            var clock = Stopwatch.StartNew(); while (!(bool)tModule.GetField("TasksDone", Any).GetValue(instance) && clock.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
            string all; lock (events) all = string.Join(", ", events);
            Check(Master.DB.Load_TVEpisode(episode.ID, true).TVEpisode.Playcount == 1, kind + ": the mark of Kodi is saved");
            Check(all.Contains("AfterEdit_TVEpisode " + episode.ID) && all.EndsWith("AfterEdit_TVShow " + show.ID), kind + ": the show is refreshed after the episode: " + all);
        }

        // Marks of all episodes at once: every episode of one file has its own mark.
        // a name that bobrap reported
        const string twoParts = "Buck Rogers in the 25th Century - S01E03E04 - Planet of the Slave Girls (Bluray-1080p x265 - EAC3 2.0)";
        var file = Touch(root + @"\TV\Show\" + twoParts + ".mkv");
        var parts = new List<Database.DBElement>();
        foreach (int number in new[] { 3, 4 })
        {
            var part = new Database.DBElement(Enums.ContentType.TVEpisode) { ShowID = show.ID, ShowPath = show.ShowPath, Filename = file, NfoPath = Path.ChangeExtension(file, ".nfo"), Source = show.Source, IsOnline = true, TVShow = show.TVShow, TVEpisode = new EpisodeDetails { Title = "Part " + number, Season = 1, Episode = number } };
            part.ImagesContainer = new ImagesContainer();
            parts.Add(Master.DB.Save_TVEpisode(part, false, false, false, true, false));
        }
        Func<int, int, string, JObject> stored = (number, count, name) => new JObject { ["episodeid"] = 10 + number, ["title"] = "Part " + number, ["label"] = "Part " + number, ["season"] = 1, ["episode"] = number, ["playcount"] = count, ["lastplayed"] = count > 0 ? "2026-11-03 20:00:00" : "", ["file"] = "/storage/TV/Show/" + name };
        foreach (bool second in new[] { true, false })
        {
            kodi.Episodes = new JArray(stored(1, 0, "S01E01.mkv"), stored(3, second ? 0 : 1, twoParts + ".mkv"), stored(4, second ? 1 : 0, twoParts + ".mkv"));
            var tTask = tModule.GetNestedType("KodiTask", Any); var task = Activator.CreateInstance(tTask);
            foreach (var field in new[] { ("mHost", (object)host), ("mInternalType", Enum.Parse(tModule.GetNestedType("InternalType", Any), "GetPlaycount_AllTVEpisodes")), ("mType", Enums.ModuleEventType.Task) })
            {
                var member = tTask.GetField(field.Item1, Any); if (member != null) member.SetValue(task, field.Item2); else tTask.GetProperty(field.Item1, Any).SetValue(task, field.Item2);
            }
            tModule.GetMethod("AddTask", Any).Invoke(instance, new[] { task });
            var clock = Stopwatch.StartNew(); while (!(bool)tModule.GetField("TasksDone", Any).GetValue(instance) && clock.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
            string marks = string.Join(" ", parts.Select(p => Master.DB.Load_TVEpisode(p.ID, true).TVEpisode.Playcount));
            Check(marks == (second ? "0 1" : "1 0"), "all episodes: each part of a double episode has its own mark: " + marks);
            Check(Master.DB.Load_TVEpisode(episode.ID, true).TVEpisode.Playcount == 0, "all episodes: a single episode follows Kodi");
        }
        // Each part of a double episode is updated in Kodi, with its own ID.
        kodi.Episodes = new JArray(stored(1, 0, "S01E01.mkv"), stored(3, 0, twoParts + ".mkv"), stored(4, 0, twoParts + ".mkv"));
        foreach (var part in parts)
        {
            kodi.Clear();
            Check(Update(host, "UpdateInfo_TVEpisode", Master.DB.Load_TVEpisode(part.ID, true)), "part " + part.TVEpisode.Episode + " of a double episode is updated in Kodi");
            Check((int?)kodi.Last("VideoLibrary.SetEpisodeDetails")?["episodeid"] == 10 + part.TVEpisode.Episode && kodi.Count("VideoLibrary.Scan") == 0, "part " + part.TVEpisode.Episode + " is found at once, with its own ID");
        }
        // Kodi lost the first part: the second one does not get its details, Kodi is asked to scan and has both again.
        var firstPart = stored(3, 0, twoParts + ".mkv"); var secondPart = stored(4, 0, twoParts + ".mkv");
        kodi.Episodes = new JArray(secondPart); kodi.FoundByScan = firstPart; kodi.Clear();
        Check(Update(host, "UpdateInfo_TVEpisode", Master.DB.Load_TVEpisode(parts[0].ID, true)), "a part that Kodi lost is updated after a scan");
        Check((int?)kodi.Last("VideoLibrary.SetEpisodeDetails")?["episodeid"] == 13 && kodi.Count("VideoLibrary.Scan") == 1 && kodi.Count("SetEpisodeDetails") == 1, "and not written over the other part");
        kodi.Episodes = new JArray(secondPart); kodi.FoundByScan = null; kodi.Clear();
        Check(!Update(host, "UpdateInfo_TVEpisode", Master.DB.Load_TVEpisode(parts[0].ID, true)) && kodi.Count("SetEpisodeDetails") == 0, "without it nothing is written");
        Check(Update(host, "UpdateInfo_TVEpisode", Master.DB.Load_TVEpisode(parts[1].ID, true)) && (int?)kodi.Last("VideoLibrary.SetEpisodeDetails")?["episodeid"] == 14, "the part that Kodi has is updated");
        // A duplicate is removed in Ember: the episode stays in Kodi. A part that is really gone is removed, only that one.
        kodi.Episodes = new JArray(stored(3, 0, twoParts + ".mkv"), stored(4, 0, twoParts + ".mkv")); kodi.Clear();
        var duplicate = Master.DB.Load_TVEpisode(parts[0].ID, true); duplicate.ID = 999999;
        Check(Update(host, "Remove_TVEpisode", duplicate) && kodi.Count("RemoveEpisode") == 0, "a duplicate of Ember is not removed from Kodi");
        Check(Update(host, "Remove_TVEpisode", Master.DB.Load_TVEpisode(parts[0].ID, true)) && kodi.Count("RemoveEpisode") == 1 && (int)kodi.Last("VideoLibrary.RemoveEpisode")["episodeid"] == 13, "a removed part is removed from Kodi, only that one");
        Master.eSettings.TVUseFrodo = Master.eSettings.TVEpisodeNFOFrodo = true;
        // The marks of one show, season or episode: also for both parts of a double episode, in the database, the NFO files and the list.
        foreach (var kind in new[] { Enums.ContentType.TVShow, Enums.ContentType.TVSeason, Enums.ContentType.TVEpisode })
        {
            new System.Data.SQLite.SQLiteCommand("UPDATE episode SET Playcount = NULL, iLastPlayed = NULL", Master.DB.MyVideosDBConn).ExecuteNonQuery();
            foreach (var old in Directory.GetFiles(show.ShowPath, twoParts + "*.nfo")) File.Delete(old);
            Touch(Path.ChangeExtension(file, ".nfo"));
            kodi.Episodes = new JArray(stored(1, 1, "S01E01.mkv"), stored(3, 1, twoParts + ".mkv"), stored(4, 1, twoParts + ".mkv"));
            lock (events) events.Clear();
            var elements = kind == Enums.ContentType.TVShow ? new[] { Master.DB.Load_TVShow(show.ID, true, true) } : kind == Enums.ContentType.TVSeason ? new[] { Master.DB.Load_TVSeason(show.ID, 1, true, true) } : parts.Select(p => Master.DB.Load_TVEpisode(p.ID, true)).ToArray();
            foreach (var element in elements)
            {
                var tTask = tModule.GetNestedType("KodiTask", Any); var task = Activator.CreateInstance(tTask);
                foreach (var field in new[] { ("mDBElement", (object)element), ("mHost", host), ("mInternalType", Enum.Parse(tModule.GetNestedType("InternalType", Any), "GetPlaycount")), ("mType", Enums.ModuleEventType.Task) })
                {
                    var member = tTask.GetField(field.Item1, Any); if (member != null) member.SetValue(task, field.Item2); else tTask.GetProperty(field.Item1, Any).SetValue(task, field.Item2);
                }
                tModule.GetMethod("AddTask", Any).Invoke(instance, new[] { task });
            }
            var clock = Stopwatch.StartNew(); while (!(bool)tModule.GetField("TasksDone", Any).GetValue(instance) && clock.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
            string marks = string.Join(" ", parts.Select(p => Master.DB.Load_TVEpisode(p.ID, true).TVEpisode.Playcount));
            Check(marks == "1 1", kind + ": both parts of a double episode get the mark of Kodi: " + marks);
            string all; lock (events) all = string.Join(", ", events);
            Check(parts.All(p => all.Contains("AfterEdit_TVEpisode " + p.ID)), kind + ": both parts are refreshed in the list: " + all);
            string nfo = File.ReadAllText(Path.ChangeExtension(file, ".nfo"));
            Check(System.Text.RegularExpressions.Regex.Matches(nfo, "<playcount>1</playcount>").Count == 2, kind + ": the NFO file has both marks: " + nfo.Length);
        }
        kodi.Episodes = null;
    }
    static void GenericEventHandler(object instance, Action<Enums.ModuleEventType, object> action)
    {
        ((Interfaces.GenericModule)instance).GenericEvent += (Enums.ModuleEventType type, ref List<object> values) => action(type, values?.FirstOrDefault());
    }

    static void CatchUp(FakeKodi first, FakeKodi second, object firstHost, object secondHost)
    {
        first.Clear(); second.Clear(); first.FailingEpisode = 0;
        string file = Path.Combine(Master.SettingsPath, "Interface.Kodi.Missed.xml");
        Check(!File.Exists(file), "nothing has been missed yet");
        var messages = new List<string>();
        Notifications.ShowNotification += (timeout, title, message, icon) => { lock (messages) messages.Add(message); };
        Master.eSettings.GeneralNotificationWarning = true;
        Func<string> all = () => { lock (messages) return string.Join("; ", messages); };
        var info = tModule.GetMethod("RunGeneric");
        object instance = null;
        Action start = () =>
        {
            instance = Activator.CreateInstance(tModule);
            var settings = tModule.GetField("_SpecialSettings", Any).GetValue(instance);
            var hosts = (IList)settings.GetType().GetProperty("Hosts").GetValue(settings);
            hosts.Add(firstHost); hosts.Add(secondHost);
        };
        Func<bool> done = () => (bool)tModule.GetField("TasksDone", Any).GetValue(instance);
        Action wait = () => { var clock = Stopwatch.StartNew(); while (!done() && clock.ElapsedMilliseconds < 20000) { Application.DoEvents(); Thread.Sleep(5); } Check(done(), "tasks finished"); };
        Action look = () => { Check(Task.Run(() => (Task)tModule.GetMethod("CatchUp", Any).Invoke(instance, null)).Wait(15000), "looked for the Kodi"); wait(); }; // like the timer, on a thread of its own
        Func<int> missed = () => ((IList)tModule.GetField("_missed", Any).FieldType.GetMethod("ToList", Any).Invoke(tModule.GetField("_missed", Any).GetValue(instance), null)).Count;
        Action<Enums.ModuleEventType, Database.DBElement> send = (type, element) => { info.Invoke(instance, new object[] { type, null, null, element }); };
        Func<string, Database.DBElement> newMovie = name =>
        {
            var movie = Movie(); movie.Filename = Touch(root + @"\Movies\Action\" + name + "\\" + name + ".mkv"); movie.NfoPath = Touch(root + @"\Movies\Action\" + name + "\\" + name + ".nfo"); movie.Movie.Title = name;
            return Master.DB.Save_Movie(movie, false, false, false, false, false);
        };

        start();
        var a = newMovie("Alpha"); var b = newMovie("Beta");
        Check(a.ID > 0 && b.ID > 0, "movies are in the database");
        first.ClosesAfter = 0;
        for (int i = 0; i < 3; i++) { send(Enums.ModuleEventType.Sync_Movie, a); send(Enums.ModuleEventType.Sync_Movie, b); wait(); }
        Check(second.Count("SetMovieDetails") == 6, "the other Kodi gets everything at once: " + second.Count("SetMovieDetails"));
        Check(missed() == 2 && File.Exists(file), "each movie is noted once: " + missed());
        Check(messages.Count(m => m.Contains("did not answer")) == 1 && !all().Contains("failed"), "one notice, no error: " + all());
        Check(!File.ReadAllText(file).ToLower().Contains("password"), "no password in the list");

        lock (messages) messages.Clear(); second.Clear();
        look();
        Check(missed() == 2 && messages.Count == 0, "still switched off: waits quietly, " + missed() + " " + all());

        // changed again without a Kodi, then Ember is started again
        a.Movie.Title = "Alpha new"; Master.DB.Save_Movie(a, false, false, false, false, false);
        start();
        first.ClosesAfter = -1; first.Scanning = true;
        look();
        Check(first.Count("SetMovieDetails") == 0 && missed() == 2, "waits while Kodi scans its library");
        first.Scanning = false; first.Clear();
        look();
        var titles = new List<string>(); lock (first.Requests) titles.AddRange(first.Requests.Where(q => (string)q["method"] == "VideoLibrary.SetMovieDetails").Select(q => (string)q["params"]["title"]));
        Check(titles.OrderBy(t => t).SequenceEqual(new[] { "Alpha new", "Beta" }), "the current details are sent, each movie once: " + string.Join(",", titles));
        Check(second.Count("") == 0, "the Kodi that missed nothing is left alone");
        Check(first.Count("VideoLibrary.Scan") == 1, "the home screen is reloaded once: " + first.Count("VideoLibrary.Scan"));
        Check(missed() == 0 && !File.Exists(file), "the list is empty and its file is gone");
        Check(messages.Count == 1 && messages[0] == "The 2 changes that had to wait for the Kodi \"One\" were sent.", "one message: " + all());

        // a request for a scan would stop the scan of the user without a word (found in 1.18.2)
        lock (messages) messages.Clear(); first.Clear(); second.Clear();
        first.Empty = true; first.Scanning = true; first.Stopped = 0;
        send(Enums.ModuleEventType.Sync_Movie, a); send(Enums.ModuleEventType.Sync_Movie, b); wait();
        Check(first.Scanning && first.Stopped == 0 && first.Count("VideoLibrary.Scan") == 0, "new movies do not stop the scan of Kodi: " + first.Count("VideoLibrary.Scan"));
        Check(missed() == 2 && second.Count("SetMovieDetails") == 2, "they are kept for this Kodi, the other one gets them: " + missed() + ", " + second.Count("SetMovieDetails"));
        Check(messages.Count(m => m.Contains("is scanning its library. Ember sends")) == 1 && !all().ToLower().Contains("failed"), "one notice, no error: " + all());
        look(); Check(missed() == 2 && first.Stopped == 0, "they wait for the end of the scan");
        lock (messages) messages.Clear();
        foreach (string menu in new[] { "mnuHostScanVideoLibrary_Click", "mnuHostCleanVideoLibrary_Click" })
        { tModule.GetMethod(menu, Any).Invoke(instance, new object[] { new ToolStripMenuItem { Tag = firstHost }, EventArgs.Empty }); wait(); }
        Check(first.Scanning && first.Stopped == 0 && first.Count("VideoLibrary.Clean") == 0 && messages.Count(m => m.Contains("already scanning or cleaning")) == 2, "nor does the menu: " + all());
        first.Scanning = false; first.Empty = false; first.Clear(); lock (messages) messages.Clear(); look();
        for (int i = 0; i < 100 && !all().Contains("had to wait"); i++) { Application.DoEvents(); Thread.Sleep(50); }
        Check(missed() == 0 && first.Count("SetMovieDetails") == 2 && all().Contains("The 2 changes that had to wait"), "and are sent then: " + missed() + ", " + all());

        // a Kodi that is closed during an update
        lock (messages) messages.Clear(); first.Clear();
        first.ClosesAfter = 4;
        send(Enums.ModuleEventType.Sync_Movie, a); wait();
        Check(missed() == 1 && !all().Contains("Failed"), "closed halfway: sent later, no failure: " + missed() + " " + all());
        first.ClosesAfter = -1; first.Clear(); look();
        // on a busy computer the message can appear a moment after the change has been sent
        for (int i = 0; i < 100 && !all().Contains("The change that had to wait"); i++) { Application.DoEvents(); Thread.Sleep(50); }
        Check(missed() == 0 && first.Count("SetMovieDetails") == 1 && all().Contains("The change that had to wait for the Kodi \"One\" was sent: Alpha new"), "sent after that: " + all());

        // closed again while the missed changes are being sent
        first.ClosesAfter = 0;
        foreach (string name in new[] { "C1", "C2", "C3", "C4" }) send(Enums.ModuleEventType.Sync_Movie, newMovie(name));
        wait(); Check(missed() == 4, "four missed: " + missed());
        first.Clear(); first.ClosesAfter = 14; look();
        int sent = first.Count("SetMovieDetails");
        Check(sent > 0 && sent < 4 && missed() >= 4 - sent && missed() < 4, "the rest stays in the list: " + sent + " sent, " + missed() + " left");
        int left = missed();
        first.ClosesAfter = -1; first.Clear(); look();
        Check(missed() == 0 && first.Count("SetMovieDetails") == left, "and is sent the next time: " + first.Count("SetMovieDetails"));

        // removed items
        var removedEverywhere = newMovie("Gone"); var addedAgain = newMovie("Again"); var untouched = newMovie("Unwanted");
        first.ClosesAfter = 0; first.Clear();
        send(Enums.ModuleEventType.Remove_Movie, untouched); wait();
        Check(missed() == 0, "a removal that Kodi would not get is not noted");
        Set(firstHost, "RemoveItems", true);
        send(Enums.ModuleEventType.Sync_Movie, removedEverywhere); send(Enums.ModuleEventType.Remove_Movie, removedEverywhere); send(Enums.ModuleEventType.Remove_Movie, addedAgain); send(Enums.ModuleEventType.Sync_Movie, b); wait();
        Check(missed() == 3, "the removal replaces the change of the same movie: " + missed());
        foreach (long id in new[] { removedEverywhere.ID, addedAgain.ID, b.ID }) using (var command = Master.DB.MyVideosDBConn.CreateCommand()) { command.CommandText = "DELETE FROM movie WHERE idMovie=" + id; command.ExecuteNonQuery(); }
        newMovie("Again");
        start(); first.ClosesAfter = -1; look();
        Check(first.Count("RemoveMovie") == 1 && first.Count("SetMovieDetails") == 0 && missed() == 0, "only what is really gone is removed: " + first.Count("RemoveMovie") + ", " + first.Count("SetMovieDetails") + ", " + missed());
        Set(firstHost, "RemoveItems", false);

        // a show with its episodes, followed by a change of the show alone; the Kodi has another name now
        var show = Show(); show.NfoPath = Touch(show.NfoPath);
        for (int i = 5; i <= 6; i++) show.Episodes.Add(new Database.DBElement(Enums.ContentType.TVEpisode) { ShowPath = show.ShowPath, Source = show.Source, IsOnline = true, ImagesContainer = new ImagesContainer(), Filename = Touch(root + @"\TV\Show\S01E0" + i + ".mkv"), NfoPath = Touch(root + @"\TV\Show\S01E0" + i + ".nfo"), TVEpisode = new EpisodeDetails { Title = "Episode " + i, Season = 1, Episode = i } });
        using (var command = Master.DB.MyVideosDBConn.CreateCommand()) { command.CommandText = "DELETE FROM episode; DELETE FROM seasons; DELETE FROM tvshow;"; command.ExecuteNonQuery(); }
        Master.DB.Save_TVShow(ref show, false, false, false, false);
        foreach (var episode in show.Episodes) episode.ShowID = show.ID;
        Master.DB.Save_TVShow(ref show, false, false, false, true);
        Check(Master.DB.Load_TVShow(show.ID, true, true).Episodes.Count == 2, "the episodes are in the database");
        first.ClosesAfter = 0; send(Enums.ModuleEventType.Sync_TVShow, show); send(Enums.ModuleEventType.Sync_TVShow, Master.DB.Load_TVShow(show.ID, false, false)); wait();
        Check(missed() == 1, "one entry for the show: " + missed());
        Set(firstHost, "Label", "Living room"); first.ClosesAfter = -1; first.Clear(); lock (messages) messages.Clear(); look();
        Check(first.Count("SetTVShowDetails") == 1 && first.Count("SetEpisodeDetails") == 2 && missed() == 0, "the show is sent with its episodes: " + first.Count("SetTVShowDetails") + ", " + first.Count("SetEpisodeDetails") + ", " + missed());
        Check(all().Contains("had to wait for the Kodi \"Living room\""), "its new name is used: " + all());

        // closing Ember or opening its settings does not wait for missed changes
        first.ClosesAfter = 0; send(Enums.ModuleEventType.Sync_Movie, a); wait();
        first.ClosesAfter = -1; first.Delay = 100; first.Clear();
        var running = Task.Run(() => (Task)tModule.GetMethod("CatchUp", Any).Invoke(instance, null));
        bool wasRunning = false, busy = false;
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 20000 && !(running.IsCompleted && done()); Thread.Sleep(5)) { Application.DoEvents(); if (!done()) { wasRunning = true; busy |= (bool)tModule.GetProperty("IsBusy").GetValue(instance); } }
        first.Delay = 0;
        Check(wasRunning && !busy && first.Count("SetMovieDetails") == 1, "sending missed changes does not make Ember wait: " + wasRunning + " " + busy);

        // a damaged list
        // another program, like a virus scanner, may still have the file open for a moment
        for (int tries = 0; ; tries++) try { File.WriteAllText(file, "<broken"); break; } catch (IOException) when (tries < 40) { Thread.Sleep(50); }
        start();
        Check(missed() == 0 && File.Exists(file + ".bad"), "a damaged list does no harm");
        File.Delete(file); Set(firstHost, "Label", "One");
    }

    static void Settings(FakeKodi kodi, bool shot)
    {
        foreach (string name in new[] { "Alpha", "Beta", "Gamma" }) { Directory.CreateDirectory(root + @"\A\Movies\Classics\" + name); Directory.CreateDirectory(root + @"\B\Movies\Kids TV\" + name + " Kids"); }
        Directory.CreateDirectory(root + @"\B\Other\Unknown");
        // two folders with the same name on different computers, only the contents tell them apart
        kodi.Folders["/storage/Movies/"] = new[] { "Classics" }; kodi.Folders["/storage/Movies/Classics/"] = new[] { "Something", "Else" };
        kodi.Folders["/storage/More/"] = new[] { "Classics" }; kodi.Folders["/storage/More/Classics/"] = new[] { "Alpha", "Beta", "Gamma" };
        kodi.Folders["/storage/KidsTV/"] = new[] { "Alpha Kids", "Beta Kids", "Gamma Kids" };
        foreach (string path in new[] { @"\A\Movies\Classics", @"\B\Movies\Kids TV", @"\B\Other" })
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = "INSERT INTO moviesource (strName, strPath, bRecursive, bFoldername, bSingle, strLastScan) VALUES ('m" + path.Length + "', '" + (root + path).Replace("'", "''") + "', 1, 0, 0, '')";
                command.ExecuteNonQuery();
            }

        var original = Activator.CreateInstance(tHost, true);
        Set(original, "Label", "Media PC"); Set(original, "Address", "localhost"); Set(original, "Port", kodi.Port);
        string message = null;
        IntPtr desktop = Desktop;
        var closer = new Thread(() =>
        {
            SetThreadDesktop(desktop);
            for (int i = 0; i < 400 && message == null; i++)
            {
                Thread.Sleep(50);
                var box = FindWindow("#32770", null);
                if (box == IntPtr.Zero) continue;
                var text = new StringBuilder(2000);
                for (var child = IntPtr.Zero; (child = FindWindowEx(box, child, "Static", null)) != IntPtr.Zero;) { var part = new StringBuilder(2000); GetWindowText(child, part, 2000); text.Append(part); }
                if (text.Length == 0) continue; // the box is still being created
                PostMessage(box, 0x10, IntPtr.Zero, IntPtr.Zero);
                message = text.ToString();
            }
        }) { IsBackground = true };
        closer.Start();
        using (var form = (Form)Activator.CreateInstance(module.GetTypes().Single(t => t.Name == "dlgHost"), new[] { original }))
        {
            Func<string, Control> find = name => form.Controls.Find(name, true).Single();
            form.Shown += (s, e) => form.BeginInvoke(new Action(() =>
            {
                Check(!find("chkHostRemoveItems").Enabled && !((CheckBox)find("chkHostRemoveItems")).Checked, "removing is off, and needs automatic updates");
                ((CheckBox)find("chkHostRealTimeSync")).Checked = true;
                Check(find("chkHostRemoveItems").Enabled, "removing can be chosen");
                ((Button)find("btnHostPopulateSources")).PerformClick();
                var grid = (DataGridView)find("dgvHostSources");
                Func<string, string> remote = path => (string)grid.Rows.Cast<DataGridViewRow>().Single(r => (string)r.Cells[0].Value == root + path).Cells[1].Value ?? "";
                Check(remote(@"\A\Movies\Classics") == "/storage/More/Classics/", "recognized by its contents: " + remote(@"\A\Movies\Classics"));
                Check(remote(@"\B\Movies\Kids TV") == "/storage/KidsTV/", "recognized with another name: " + remote(@"\B\Movies\Kids TV"));
                Check(remote(@"\B\Other") == "", "an unknown folder stays empty: " + remote(@"\B\Other"));
                Check(find("txtHostMoviesetPath").Text == "/storage/Movies/MovieSets/", "movie set folder read from Kodi");
                if (shot) using (var picture = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size)); picture.Save("dlgHost.png"); }
                form.DialogResult = DialogResult.Cancel;
            }));
            form.ShowDialog();
        }
        Check(message != null && message.Contains("2 ") && message.Contains(@"\B\Other"), "the message names what is missing: " + message);
        Check(((IList)tHost.GetProperty("Sources").GetValue(original)).Count == 0 && !(bool)tHost.GetProperty("RealTimeSync").GetValue(original), "Cancel changes nothing");
    }

    static IntPtr Desktop;
    static string step;
    static void Step(string name) => step = name;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { MovieSetUseMatrix = true, MovieSetPathMatrix = root + @"\Sets" };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Modules\generic.interface.kodi");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { string file = Path.Combine(folder, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(file) ? Assembly.LoadFrom(file) : null; };
        module = Assembly.LoadFrom(Path.Combine(folder, "generic.Interface.Kodi.dll"));
        tModule = module.GetTypes().Single(t => t.Name == "KodiInterface"); tHost = tModule.GetNestedType("Host", Any); tSource = tModule.GetNestedType("Source", Any); tApi = module.GetTypes().Single(t => t.Name == "APIKodi");
        FakeKodi first = new FakeKodi(), second = new FakeKodi();
        object firstHost = NewHost(first, "One", "/storage/Movies/Action/", "/storage/TV/"), secondHost = NewHost(second, "Two", @"\\nas\Movies\Action", @"\\nas\TV");
        if (args.Contains("--watched")) { Step("WatchedMarks"); WatchedMarks(first, firstHost); Master.DB.Close_MyVideos(); return; }
        Step("Version");
        Func<string, string> latest = json => HTTP.FindLatestVersion(json)?.ToString();
        Check(latest("[{\"tag_name\":\"v1.9.12-sirredwind.1\"},{\"tag_name\": \"v1.13.6-sirredwind.1\"},{\"tag_name\":\"v1.12.1\"}]") == "1.13.6", "the highest published version is found");
        Check(latest(null) == null && latest("[]") == null && latest("<html>1.99.0</html>") == null && latest("[{\"tag_name\":\"nightly\"}]") == null, "no version is guessed");
        Step("Paths"); Paths();
        Step("Artwork"); Artwork();
        Step("Updates"); Updates(first, firstHost);
        Step("EndlessScan"); Stacks(first, firstHost); EndlessScan(first, firstHost);
        Step("TwoKodis"); TwoKodis(first, second, firstHost, secondHost);
        Step("Messages"); Messages(first, firstHost, args.Contains("--shot"));
        Step("CatchUp"); CatchUp(first, second, firstHost, secondHost);
        Step("Settings"); Settings(first, args.Contains("--shot"));
        Master.DB.Close_MyVideos();
    }

    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (s, e) => { Console.WriteLine("Unhandled " + e.ExceptionObject); Environment.Exit(2); };
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, false);
        new Thread(() => { Thread.Sleep(50000); Console.WriteLine("FAILED no result after 50 seconds in " + step); Environment.Exit(3); }) { IsBackground = true }.Start();
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        WebRequest.DefaultWebProxy = null;
        root = Directory.CreateDirectory("library").FullName;
        Desktop = CreateDesktop("EmberKodiFixture" + Process.GetCurrentProcess().Id, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        var thread = new Thread(() =>
        {
            // Run is a method of its own, because Ember's classes create windows as soon as they are loaded
            if (!SetThreadDesktop(Desktop)) throw new Exception("no hidden desktop " + Marshal.GetLastWin32Error());
            Run(args);
        });
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start(); thread.Join();
        Console.WriteLine(failed == 0 ? "Passed {0} Kodi interface assertions." : "FAILED {1} of {0} assertions.", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
