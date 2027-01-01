using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using EmberAPI;
using EmberAPI.MediaContainers;

// "Cancel" has to stop at once, also while a website does not answer, and must not leave anything half saved.
// Selected images are downloaded before the save: several at a time, each address once, failed ones keep the existing file.
static class ScrapeCancel
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks, failed, active, mostActive;
    static string root, site;
    static readonly ConcurrentQueue<string> requests = new ConcurrentQueue<string>();
    static readonly ConcurrentBag<TcpClient> open = new ConcurrentBag<TcpClient>();

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static byte[] Picture(int number)
    {
        using (var image = new Bitmap(60 + number, 40))
        using (var stream = new MemoryStream()) { image.Save(stream, ImageFormat.Jpeg); return stream.ToArray(); }
    }

    static void Serve(TcpListener listener)
    {
        while (true)
        {
            var client = listener.AcceptTcpClient();
            new Thread(() =>
            {
                try
                {
                    var stream = client.GetStream();
                    string line = null, path = null;
                    var reader = new StreamReader(stream);
                    while (!string.IsNullOrEmpty(line = reader.ReadLine())) if (path == null) path = line.Split(' ')[1];
                    if (path == null) return;
                    requests.Enqueue(path);
                    byte[] body = null;
                    if (path.StartsWith("/image/"))
                    {
                        int now = Interlocked.Increment(ref active);
                        lock (requests) mostActive = Math.Max(mostActive, now);
                        Thread.Sleep(250);
                        Interlocked.Decrement(ref active);
                        body = Picture(int.Parse(path.Split('/')[2]));
                    }
                    else if (!path.StartsWith("/missing")) { open.Add(client); return; } // never answers
                    var head = Encoding.ASCII.GetBytes((body == null ? "HTTP/1.1 404 Not Found" : "HTTP/1.1 200 OK\r\nContent-Type: image/jpeg") + "\r\nContent-Length: " + (body == null ? 0 : body.Length) + "\r\nConnection: close\r\n\r\n");
                    stream.Write(head, 0, head.Length);
                    if (body != null) stream.Write(body, 0, body.Length);
                    client.Close();
                }
                catch (IOException) { }
            }) { IsBackground = true }.Start();
        }
    }

    static Func<bool> CancelAfter(int milliseconds) { var watch = Stopwatch.StartNew(); return () => watch.ElapsedMilliseconds > milliseconds; }

    static T Quick<T>(string what, Func<T> work)
    {
        var watch = Stopwatch.StartNew();
        var result = work();
        Check(watch.ElapsedMilliseconds < 1500, what + " stops at once: " + watch.ElapsedMilliseconds + " ms");
        return result;
    }

    static EmberAPI.MediaContainers.Image Web(string path) => new EmberAPI.MediaContainers.Image { URLOriginal = site + path };
    static int Requested(string path) => requests.Count(r => r == path);
    static bool Same(string file, int number) => File.Exists(file) && File.ReadAllBytes(file).SequenceEqual(Picture(number));

    static bool Prepare(Database.DBElement item, bool withEpisodes, Func<bool> cancel) =>
        (bool)typeof(Database).Assembly.GetType("EmberAPI.ArtworkDownloads", true).GetMethod("Prepare").Invoke(null, new object[] { item, withEpisodes, cancel });

    static Database.DBElement NewMovie(string name)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName, video = Path.Combine(folder, name + ".mkv");
        File.WriteAllBytes(video, new byte[0]);
        return new Database.DBElement(Enums.ContentType.Movie) { Filename = video, IsSingle = true, IsOnline = true, Source = new Database.DBSource { Path = root }, Movie = new Movie { Title = name } };
    }

    static void Movies()
    {
        var movie = NewMovie("Heat");
        string folder = Path.GetDirectoryName(movie.Filename), poster = Path.Combine(folder, "Heat-poster.jpg"), fanart = Path.Combine(folder, "Heat-fanart.jpg");
        movie.ImagesContainer.Poster = Web("/image/1");
        movie.ImagesContainer.Fanart = Web("/silent/fanart");
        Check(!Quick("the image download", () => Prepare(movie, false, CancelAfter(400))), "a cancelled download is reported");
        Check(Directory.GetFiles(folder).Length == 1, "nothing is written after Cancel");
        Check(!Prepare(movie, false, () => true) && Requested("/silent/fanart") == 1, "no download starts after Cancel");

        movie.ImagesContainer.Poster = Web("/image/1");
        movie.ImagesContainer.Fanart = Web("/image/2");
        Master.DB.Save_Movie(movie, false, true, true, false, false);
        Check(Same(poster, 1) && Same(fanart, 2), "the selected images are saved unchanged");
        Check(Requested("/image/2") == 1, "saved images are requested once: " + Requested("/image/2"));

        // names that are new in the database are offered in the lists of the settings, also after they were removed there
        movie.Movie.Studios.Add("New Studio"); movie.Movie.Countries.Add("New Country"); movie.Movie.Genres.Add("New Genre");
        for (int run = 1; run <= 2; run++)
        {
            Master.DB.Save_Movie(movie, false, false, false, false, false);
            Check(APIXML.StudioMapping.Mappings.Count(m => m.Input == "New Studio") == 1 && APIXML.CountryMapping.Mappings.Count(m => m.Input == "New Country") == 1 &&
                APIXML.GenreMapping.Mappings.Count(m => m.SearchString == "New Genre") == 1, "new names are listed once, save " + run);
            APIXML.StudioMapping.Mappings.RemoveAll(m => m.Input == "New Studio");
        }

        // a new image which is not available any longer
        movie.ImagesContainer.Poster = Web("/missing/poster");
        movie.ImagesContainer.Fanart = Web("/image/3");
        Check(Prepare(movie, false, () => false), "a failed download is not a cancellation");
        Master.DB.Save_Movie(movie, false, true, true, false, false);
        Check(Same(poster, 1), "the existing poster stays if the new one cannot be loaded");
        Check(Same(fanart, 3), "the other image is replaced");
        Check(Requested("/missing/poster") == 1, "a failed download is not repeated while saving: " + Requested("/missing/poster"));
        movie.ImagesContainer.Poster = Web("/missing/poster");
        Master.DB.Save_Movie(movie, false, true, true, false, false);
        Check(Requested("/missing/poster") == 2 && Same(poster, 1), "a later save tries again");
    }

    static void Show()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "show")).FullName;
        var source = new Database.DBSource { Path = root };
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, IsOnline = true, Source = source, TVShow = new TVShow { Title = "Show" } };
        Master.DB.Save_TVShow(ref show, false, false, false, false);
        for (int number = 1; number <= 6; number++)
        {
            string video = Path.Combine(folder, "Show S0" + number + "E01.mkv");
            File.WriteAllBytes(video, new byte[0]);
            var season = new Database.DBElement(Enums.ContentType.TVSeason) { ShowID = show.ID, ShowPath = folder, IsOnline = true, Source = source, TVSeason = new SeasonDetails { Season = number } };
            season.ImagesContainer.Poster = Web("/image/" + (10 + number));
            show.Seasons.Add(season);
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { ShowID = show.ID, ShowPath = folder, Filename = video, IsOnline = true, Source = source, TVEpisode = new EpisodeDetails { Season = number, Episode = 1, Title = "One" } };
            episode.ImagesContainer.Poster = Web("/image/" + (20 + number));
            show.Episodes.Add(episode);
        }
        show.ImagesContainer.Poster = Web("/image/30");
        show.ImagesContainer.Fanart = Web("/image/11"); // the same address as a season
        mostActive = 0;
        var watch = Stopwatch.StartNew();
        Master.DB.Save_TVShow(ref show, false, true, true, true);
        Console.WriteLine("Passed information: 13 images of 250 ms and the save took " + watch.ElapsedMilliseconds + " ms, " + mostActive + " at a time");
        Check(mostActive == 4, "four images at a time: " + mostActive);
        Check(watch.ElapsedMilliseconds < 13 * 250 * 2 / 3, "faster than one after another");
        Check(Same(Path.Combine(folder, "poster.jpg"), 30) && Same(Path.Combine(folder, "fanart.jpg"), 11), "show images");
        Check(Enumerable.Range(1, 6).All(n => Same(Path.Combine(folder, "season0" + n + "-poster.jpg"), 10 + n)), "season images");
        Check(Enumerable.Range(1, 6).All(n => Same(Path.Combine(folder, "Show S0" + n + "E01-thumb.jpg"), 20 + n)), "episode images");
        Check(Enumerable.Range(11, 6).Concat(Enumerable.Range(21, 6)).All(n => Requested("/image/" + n) == 1), "each address is requested once");
        Check(Master.DB.Load_TVShow(show.ID, true, true, false).Episodes.Count == 6, "everything is in the database");
    }

    static Assembly Module(string name) => Assembly.LoadFrom(Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Modules"), name + ".dll", SearchOption.AllDirectories).Single());

    static void IMDb()
    {
        var module = Module("scraper.data.imdb");
        var scraperType = module.GetTypes().Single(t => t.Name == "Scraper" && t.GetMethod("GetMovieInfo", Any) != null);
        var settings = Activator.CreateInstance(module.GetTypes().Single(t => t.Name == "SpecialSettings" && t.DeclaringType.Name == "IMDB_Data"));
        settings.GetType().GetField("PrefLanguage", Any).SetValue(settings, "en-US");
        var constructor = scraperType.GetConstructors(Any).Single(c => c.GetParameters().Length == 4);
        var scraper = constructor.Invoke(new object[] { settings, site + "/silent", (Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow), CancelAfter(400) });
        var result = Quick("IMDb", () => scraperType.GetMethod("GetMovieInfo", Any).Invoke(scraper, new object[] { "tt0113277", false, new Structures.ScrapeOptions { bMainPlot = true } }));
        Check(result == null && !(bool)scraperType.GetProperty("RetrievalFailed", Any).GetValue(scraper), "a cancelled IMDb request is not a failure");
        Check(requests.Any(r => r.Contains("tt0113277")), "IMDb was asked");
    }

    static void TheTVDB()
    {
        var module = Module("scraper.data.tvdb");
        var scraperType = module.GetTypes().Single(t => t.Name == "Scraper" && t.GetMethod("GetTVShowInfo", Any) != null);
        var settings = Activator.CreateInstance(module.GetTypes().Single(t => t.Name == "SpecialSettings"));
        foreach (var field in settings.GetType().GetFields(Any).Where(f => f.FieldType == typeof(string))) field.SetValue(settings, "en");
        foreach (var property in settings.GetType().GetProperties().Where(p => p.PropertyType == typeof(string) && p.CanWrite)) property.SetValue(settings, "en");
        var scraper = scraperType.GetConstructors(Any).Single(c => c.GetParameters().Length == 2).Invoke(new object[] { settings, site + "/silent" });
        scraperType.GetProperty("CancellationPending", Any).SetValue(scraper, CancelAfter(400));
        Check(Quick("TheTVDB", () => Cancelled(() => scraperType.GetMethod("GetTVShowInfo", Any).Invoke(scraper,
            new object[] { "78901", new Structures.ScrapeModifiers { MainNFO = true }, new Structures.ScrapeOptions { bMainPlot = true }, false }))), "TheTVDB reports the cancellation");
        Check(requests.Any(r => r.Contains("78901")), "TheTVDB was asked");
    }

    static bool Cancelled(Action work)
    {
        try { work(); return false; }
        catch (TargetInvocationException ex) { return ex.InnerException is OperationCanceledException; }
        catch (OperationCanceledException) { return true; }
    }

    static void MovieSets()
    {
        var module = Module("scraper.data.tmdb");
        var provider = Activator.CreateInstance(module.GetTypes().Single(t => t.Name == "TMDB_Data"));
        var api = provider.GetType().GetField("_TMDBAPI_MovieSet", Any).GetValue(provider);
        // the module has started to connect, but the website does not answer
        var constructor = api.GetType().GetConstructors(Any).Single(c => c.GetParameters().Length == 3);
        var factoryType = constructor.GetParameters()[0].ParameterType;
        var clientType = factoryType.GetGenericArguments()[1];
        var create = typeof(ScrapeCancel).GetMethod("SilentClient", Any).MakeGenericMethod(clientType).CreateDelegate(factoryType);
        provider.GetType().GetField("_TMDBAPI_MovieSet", Any).SetValue(provider, constructor.Invoke(new object[] { create, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1) }));
        var settings = provider.GetType().GetField("_SpecialSettings_MovieSet", Any);
        var value = settings.GetValue(provider);
        value.GetType().GetField("APIKey", Any)?.SetValue(value, "fixture");
        value.GetType().GetProperty("APIKey", Any)?.SetValue(value, "fixture");
        settings.SetValue(provider, value);
        var set = new Database.DBElement(Enums.ContentType.MovieSet) { IsOnline = true, MovieSet = new Movieset { Title = "Heat Collection" } };
        set.MovieSet.UniqueIDs.TMDbId = 42;
        var result = Quick("TMDb movie sets", () => ((Interfaces.CancellableMovieSetMetadataProvider)provider).ScrapeMovieSet(ref set,
            ref modifiers, ref type, ref options, CancelAfter(400)));
        Check(result.Cancelled && result.Result == null, "TMDb movie sets report the cancellation");
        Check(requests.Any(r => r.StartsWith("/3/")), "TMDb was asked");
    }
    static Structures.ScrapeModifiers modifiers = new Structures.ScrapeModifiers { MainNFO = true };
    static Enums.ScrapeType type = Enums.ScrapeType.AllAuto;
    static Structures.ScrapeOptions options = new Structures.ScrapeOptions { bMainPlot = true, bMainTitle = true };
    static T SilentClient<T>(string key)
    {
        var constructor = typeof(T).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var values = constructor.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        values[0] = key; values[1] = false; values[2] = new Uri(site).Authority;
        return (T)constructor.Invoke(values);
    }

    static void PartNumbers()
    {
        const string pattern = @"(.*?)([ _.-]*(?:cd|dvd|p(?:ar)?t|dis[ck])[0-9]+)(.*?)(\.[^.]+)$";
        var paths = from folder in new[] { @"D:\Movies\", @"\\nas\CD1 rips\", @"D:\part of it\" } from title in new[] { "Heat", "Heat (1995)", "Apollo 13", "Script 2" }
                    from part in new[] { "", " cd1", "-CD2", ".dvd1", "_part12", " pt3", " Disc 1", " disk4", " parts", " cd" } from end in new[] { ".mkv", " 1080p.mkv", "" } select folder + title + part + end;
        foreach (string path in paths)
        {
            var match = System.Text.RegularExpressions.Regex.Match(path, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string expected = match.Success ? path.Replace(match.Groups[2].Value, "") : path;
            Check(EmberAPI.FileUtils.Common.RemoveStackingMarkers(path) == expected, "part number of " + path);
        }
    }

    static void Waiting()
    {
        Check(CancellableWait.Run(() => 7, () => false) == 7 && CancellableWait.Run(() => 8, null) == 8, "work without cancellation returns its result");
        Check(Quick("a wait", () => Cancelled(() => CancellableWait.Run(() => { Thread.Sleep(5000); return 1; }, CancelAfter(200)))), "a wait reports the cancellation");
        string message = null;
        try { CancellableWait.Run<int>(() => { throw new InvalidDataException("broken"); }, () => false); } catch (InvalidDataException ex) { message = ex.Message; }
        Check(message == "broken", "errors keep their type");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var path = e.RequestingAssembly == null ? null : Path.Combine(Path.GetDirectoryName(e.RequestingAssembly.Location), new AssemblyName(e.Name).Name + ".dll");
            return path != null && File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        return Run();
    }

    static int Run()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(50);
        site = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(() => Serve(listener)) { IsBackground = true }.Start();
        // Windows does not limit connections to this computer. Use its limit for websites to see that Ember raises it.
        ServicePointManager.FindServicePoint(new Uri(site)).ConnectionLimit = 2;
        root = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        Master.eSettings = new Settings();
        foreach (var p in typeof(Settings).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite && (p.Name.StartsWith("TV") || p.Name.StartsWith("Movie")) && p.Name.EndsWith("Frodo")))
            p.SetValue(Master.eSettings, true);
        Master.eSettings.FileSystemValidExts.Clear();
        Master.eSettings.FileSystemValidExts.AddRange(new[] { ".mkv", ".mp4" });
        AdvancedSettings.Start();
        if (!Master.DB.Connect_MyVideos()) return 3;
        try { Waiting(); PartNumbers(); Movies(); Show(); IMDb(); TheTVDB(); MovieSets(); }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("Passed {0} cancel assertions, {1} failed", checks - failed, failed);
        return failed == 0 ? 0 : 1;
    }
}
