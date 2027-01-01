using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

// Files that exist beside the media but are not in the database must survive "Rewrite Content" (load, then save everything).
// Images the user removes are still deleted.
static class UnknownFiles
{
    static int checks, failed;
    static string root, picture;
    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }
    static string[] Add(string folder, params string[] names)
    {
        var paths = names.Select(n => Path.Combine(folder, n)).ToArray();
        for (int i = 0; i < paths.Length; i++)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(paths[i]));
            using (var image = new Bitmap(40 + i, 30))
            using (var graphics = Graphics.FromImage(image)) { graphics.Clear(Color.FromArgb(9 * i % 255, 90, 40)); image.Save(paths[i], ImageFormat.Jpeg); }
        }
        return paths;
    }
    static string Missing(IEnumerable<string> paths) => string.Join(", ", paths.Where(p => !File.Exists(p)).Select(Path.GetFileName));
    static Dictionary<string, byte[]> Bytes(IEnumerable<string> paths) => paths.ToDictionary(p => p, File.ReadAllBytes);
    static bool Unchanged(Dictionary<string, byte[]> before) => before.All(b => File.Exists(b.Key) && File.ReadAllBytes(b.Key).SequenceEqual(b.Value));

    static void Show(bool numbered)
    {
        Master.eSettings.TVShowExtrafanartsNumbered = numbered;
        string folder = Directory.CreateDirectory(Path.Combine(root, "show" + numbered)).FullName, video = Path.Combine(folder, "Show S01E01.mkv");
        File.WriteAllBytes(video, new byte[0]);
        var source = new Database.DBSource { Path = root };
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, IsOnline = true, Source = source, TVShow = new TVShow { Title = "Show" } };
        Master.DB.Save_TVShow(ref show, false, false, false, false);
        foreach (int number in new[] { -1, 1 })
            show.Seasons.Add(new Database.DBElement(Enums.ContentType.TVSeason) { ShowID = show.ID, ShowPath = folder, IsOnline = true, Source = source, TVSeason = new SeasonDetails { Season = number } });
        show.Episodes.Add(new Database.DBElement(Enums.ContentType.TVEpisode) { ShowID = show.ID, ShowPath = folder, Filename = video, IsOnline = true, Source = source, TVEpisode = new EpisodeDetails { Season = 1, Episode = 1, Title = "One" } });
        Master.DB.Save_TVShow(ref show, false, false, true, true);

        var files = Add(folder, "poster.jpg", "fanart.jpg", "banner.jpg", "season-all-poster.jpg", "season-all-fanart.jpg", "season-all-banner.jpg",
            "season01-poster.jpg", "season01-fanart.jpg", "season01-banner.jpg", "Show S01E01-thumb.jpg", @"extrafanart\x.jpg", @"extrafanart\y.jpg", @".actors\Somebody.jpg");
        var before = Bytes(files);
        for (int run = 1; run <= 2; run++)
        {
            var loaded = Master.DB.Load_TVShow(show.ID, true, true, false);
            Master.DB.Save_TVShow(ref loaded, true, true, true, true);
            Check(Unchanged(before), "show, rewrite " + run + ", numbered " + numbered + ", missing: " + Missing(files));
        }
        var known = Master.DB.Load_TVShow(show.ID, true, true, false);
        var season = known.Seasons.First(s => s.TVSeason.Season == 1);
        Check(known.ImagesContainer.Poster.LocalFilePath == files[0] && known.ImagesContainer.Fanart.LocalFilePath == files[1] && known.ImagesContainer.Banner.LocalFilePath == files[2], "show images are known now");
        Check(season.ImagesContainer.Poster.LocalFilePath == files[6] && season.ImagesContainer.Banner.LocalFilePath == files[8], "season images are known now");
        Check(known.Seasons.First(s => s.TVSeason.IsAllSeasons).ImagesContainer.Poster.LocalFilePath == files[3], "all seasons images are known now");
        Check(known.Episodes[0].ImagesContainer.Poster.LocalFilePath == files[9], "episode image is known now");
        Check(known.ImagesContainer.Extrafanarts.Count == 2 && known.ExtrafanartsPath == Path.Combine(folder, numbered ? "fanart" : "extrafanart"), "extrafanarts are known now: " + known.ExtrafanartsPath);
        Check(!numbered || File.Exists(Path.Combine(folder, "fanart2.jpg")), "unknown extrafanarts are written as numbered files");

        // the user removes images
        known.ImagesContainer.Banner = new EmberAPI.MediaContainers.Image();
        known.ImagesContainer.Extrafanarts.Clear();
        season.ImagesContainer.Poster = new EmberAPI.MediaContainers.Image();
        known.Episodes[0].ImagesContainer.Poster = new EmberAPI.MediaContainers.Image();
        Master.DB.Save_TVShow(ref known, true, true, true, true);
        Check(!File.Exists(files[2]) && !File.Exists(files[6]) && !File.Exists(files[9]) && !Directory.Exists(Path.Combine(folder, "extrafanart")) && !File.Exists(Path.Combine(folder, "fanart1.jpg")), "removed images are deleted");
        Check(File.Exists(files[0]) && File.Exists(files[1]) && File.Exists(files[8]) && File.Exists(files[12]), "the other images stay");
        var again = Master.DB.Load_TVShow(show.ID, true, true, false);
        Check(again.ImagesContainer.Extrafanarts.Count == 0 && string.IsNullOrEmpty(again.ImagesContainer.Banner.LocalFilePath), "removed images stay removed");
    }

    static void Movie()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "movie")).FullName, video = Path.Combine(folder, "Heat.mkv");
        File.WriteAllBytes(video, new byte[0]);
        var movie = new Database.DBElement(Enums.ContentType.Movie) { Filename = video, IsSingle = true, IsOnline = true, Source = new Database.DBSource { Path = root }, Movie = new Movie { Title = "Heat" } };
        Master.DB.Save_Movie(movie, false, false, true, false, false);
        var files = Add(folder, "Heat-poster.jpg", "Heat-fanart.jpg", @"extrafanart\x.jpg", @"extrathumbs\thumb1.jpg", @"extrathumbs\thumb2.jpg", @".actors\Somebody.jpg").ToList();
        string trailer = Path.Combine(folder, "Heat-trailer.mkv");
        File.WriteAllText(trailer, "trailer");
        files.Add(trailer);
        var before = Bytes(files);
        for (int run = 1; run <= 2; run++)
        {
            Master.DB.Save_Movie(Master.DB.Load_Movie(movie.ID), true, true, true, true, false);
            Check(Unchanged(before), "movie, rewrite " + run + ", missing: " + Missing(files));
        }
        var known = Master.DB.Load_Movie(movie.ID);
        Check(known.ImagesContainer.Poster.LocalFilePath == files[0] && known.ImagesContainer.Extrafanarts.Count == 1 && known.ImagesContainer.Extrathumbs.Count == 2 && known.Trailer.LocalFilePath == trailer, "movie files are known now");
        known.ImagesContainer.Poster = new EmberAPI.MediaContainers.Image();
        known.ImagesContainer.Extrathumbs.Clear();
        known.Trailer = new MediaFile();
        Master.DB.Save_Movie(known, true, true, true, true, false);
        Check(!File.Exists(files[0]) && !Directory.Exists(Path.Combine(folder, "extrathumbs")) && !File.Exists(trailer) && File.Exists(files[1]) && File.Exists(files[2]), "removed movie files are deleted, the others stay");
    }

    static void Set()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "sets")).FullName;
        Master.eSettings.MovieSetUseMatrix = true;
        Master.eSettings.MovieSetPathMatrix = folder;
        Master.eSettings.MovieSetPosterMatrix = Master.eSettings.MovieSetFanartMatrix = true;
        var set = new Database.DBElement(Enums.ContentType.MovieSet) { IsOnline = true, MovieSet = new Movieset { Title = "Heat Collection" } };
        set = Master.DB.Save_MovieSet(set, false, false, true, false, false);
        var files = Add(Path.Combine(folder, "Heat Collection"), "poster.jpg", "fanart.jpg");
        var before = Bytes(files);
        Master.DB.Save_MovieSet(Master.DB.Load_Movieset(set.ID), true, true, true, true, true);
        Check(Unchanged(before), "movie set, missing: " + Missing(files));
        var known = Master.DB.Load_Movieset(set.ID);
        Check(known.ImagesContainer.Poster.LocalFilePath == files[0], "movie set images are known now");
        known.ImagesContainer.Poster = new EmberAPI.MediaContainers.Image();
        Master.DB.Save_MovieSet(known, true, true, true, true, true);
        Check(!File.Exists(files[0]) && File.Exists(files[1]), "removed movie set image is deleted");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        root = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        Master.eSettings = new Settings();
        foreach (var p in typeof(Settings).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite && (p.Name.StartsWith("TV") || p.Name.StartsWith("Movie")) && (p.Name.EndsWith("Frodo"))))
            p.SetValue(Master.eSettings, true);
        Master.eSettings.FileSystemValidExts.Clear();
        Master.eSettings.FileSystemValidExts.AddRange(new[] { ".mkv", ".mp4" });
        AdvancedSettings.Start();
        if (!Master.DB.Connect_MyVideos()) return 3;
        try { Show(false); Show(true); Movie(); Set(); }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} unknown file assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
