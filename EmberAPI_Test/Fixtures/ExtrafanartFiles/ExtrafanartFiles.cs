using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using EmberAPI;
using EmberAPI.MediaContainers;
using EImage = EmberAPI.MediaContainers.Image;

// Extrafanarts in the folder "extrafanart" (default) or as numbered files beside the media, which is what current Kodi versions read.
// The numbered files share their folder with other movies, so nothing else in it may change.
static class ExtrafanartFilesTest
{
    static int checks, failed;
    static string root;
    static readonly string[] Others = { "Alien.mkv", "Alien-fanart.jpg", "Alien-fanart1b.jpg", "Alien-poster.jpg", "Alien 3.mkv", "Alien 3-fanart.jpg", "Alien 3-fanart1.jpg", "Alien 3-fanart2.jpg", "fanart1.jpg", "folder.jpg", "Alien-fanart1.txt" };

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }
    static string Picture(string name, Color color)
    {
        string path = Path.Combine(root, "source", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var image = new Bitmap(48, 32))
        using (var graphics = Graphics.FromImage(image)) { graphics.Clear(color); image.Save(path, ImageFormat.Jpeg); }
        return path;
    }
    static string Names(string folder, string pattern = "*") => Directory.Exists(folder) ? string.Join(",", Directory.GetFiles(folder, pattern).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)) : "(none)";
    static bool Same(string a, string b) => File.Exists(a) && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
    static bool OthersUntouched(string folder) => Others.All(n => File.Exists(Path.Combine(folder, n)) && File.ReadAllText(Path.Combine(folder, n)) == n);
    static List<EImage> Images(params string[] files) => files.Select(f => new EImage { LocalFilePath = f }).ToList();
    static Database.DBElement Movie(string file, bool single) => new Database.DBElement(Enums.ContentType.Movie)
        { Filename = file, IsSingle = single, IsOnline = true, Source = new Database.DBSource { Path = root }, Movie = new Movie { Title = Path.GetFileNameWithoutExtension(file) } };
    static Database.DBElement Save(Database.DBElement movie, params string[] files)
    {
        movie.ImagesContainer.Extrafanarts = Images(files);
        Master.DB.Save_Movie(movie, false, false, true, false, false);
        return Master.DB.Load_Movie(movie.ID);
    }
    static string Loaded(Database.DBElement element) => string.Join(",", element.ImagesContainer.Extrafanarts.Select(i => Path.GetFileName(i.LocalFilePath)));

    static void SharedFolder(string[] p)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "shared")).FullName;
        foreach (string name in Others) File.WriteAllText(Path.Combine(folder, name), name);
        string file = Path.Combine(folder, "Alien.mkv");

        Master.eSettings.MovieExtrafanartsNumbered = false;
        var movie = Save(Movie(file, false), p[0], p[1]);
        Check(movie.ImagesContainer.Extrafanarts.Count == 0 && Names(folder) == string.Join(",", Others.OrderBy(n => n, StringComparer.Ordinal)) && !Directory.Exists(Path.Combine(folder, "extrafanart")), "without the option nothing changes for movies in a shared folder");

        Master.eSettings.MovieExtrafanartsNumbered = true;
        movie = Save(movie, p[0], p[1], p[2]);
        Check(Loaded(movie) == "Alien-fanart1.jpg,Alien-fanart2.jpg,Alien-fanart3.jpg", "three numbered files: " + Loaded(movie));
        Check(movie.ExtrafanartsPath == Path.Combine(folder, "Alien-fanart"), "stored location: " + movie.ExtrafanartsPath);
        Check(Enumerable.Range(0, 3).All(i => Same(Path.Combine(folder, "Alien-fanart" + (i + 1) + ".jpg"), p[i])), "contents and order");
        Check(OthersUntouched(folder), "other files after saving");

        var scanned = Movie(file, false);
        new Scanner().GetFolderContents_Movie(ref scanned, false);
        Check(Loaded(scanned) == Loaded(movie) && scanned.ExtrafanartsPath == movie.ExtrafanartsPath, "scan finds the numbered files");

        // the first one is removed, the others move up; their source files are the ones that are replaced
        movie = Save(movie, movie.ImagesContainer.Extrafanarts.Skip(1).Select(i => i.LocalFilePath).ToArray());
        Check(Loaded(movie) == "Alien-fanart1.jpg,Alien-fanart2.jpg" && Same(Path.Combine(folder, "Alien-fanart1.jpg"), p[1]) && Same(Path.Combine(folder, "Alien-fanart2.jpg"), p[2]), "removing one image renumbers the others: " + Loaded(movie));
        Check(OthersUntouched(folder), "other files after renumbering");

        // an image that cannot be loaded must not cost the existing ones
        movie.ImagesContainer.Extrafanarts.Add(new EImage { URLOriginal = "http://127.0.0.1:9/none.jpg" });
        movie.ImagesContainer.Extrafanarts.Add(new EImage { LocalFilePath = p[3] });
        Master.DB.Save_Movie(movie, false, false, true, false, false);
        movie = Master.DB.Load_Movie(movie.ID);
        Check(Same(Path.Combine(folder, "Alien-fanart1.jpg"), p[1]) && Same(Path.Combine(folder, "Alien-fanart2.jpg"), p[2]) && Same(Path.Combine(folder, "Alien-fanart3.jpg"), p[3]), "a failed download keeps the existing images: " + Loaded(movie));

        using (File.Open(Path.Combine(folder, "Alien-fanart2.jpg"), FileMode.Open, FileAccess.Read, FileShare.Read))
            movie = Save(movie, p[0], p[0].Replace("a.", "d."));
        Check(Same(Path.Combine(folder, "Alien-fanart1.jpg"), p[1]) && Same(Path.Combine(folder, "Alien-fanart2.jpg"), p[2]) && Loaded(movie).Contains("Alien-fanart3.jpg"), "a file in use keeps all previous images: " + Loaded(movie));
        Check(!Directory.GetFiles(folder, "*.tmp").Any() && OthersUntouched(folder), "no leftovers after failures");

        movie = Save(movie);
        Check(movie.ImagesContainer.Extrafanarts.Count == 0 && movie.ExtrafanartsPath == "" && !File.Exists(Path.Combine(folder, "Alien-fanart1.jpg")), "removing all images");
        Check(OthersUntouched(folder) && Names(folder) == string.Join(",", Others.OrderBy(n => n, StringComparer.Ordinal)), "only the images of this movie are removed: " + Names(folder));

        movie = Save(movie, p[0], p[1]);
        Master.eSettings.MovieExtrafanartsNumbered = false;
        movie = Save(movie);
        Check(!File.Exists(Path.Combine(folder, "Alien-fanart1.jpg")) && OthersUntouched(folder), "known numbered files are removed after the option is switched off");
    }

    static void OwnFolder(string[] p)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "own")).FullName, extra = Path.Combine(folder, "extrafanart"), file = Path.Combine(folder, "Heat.mkv");
        File.WriteAllBytes(file, new byte[0]);
        Master.eSettings.MovieExtrafanartsNumbered = false;
        var movie = Save(Movie(file, true), p[0], p[1]);
        Check(Names(extra) == "a.jpg,b.jpg" && movie.ExtrafanartsPath == extra && Names(folder) == "Heat.mkv", "default stays the folder extrafanart: " + Names(extra));

        Master.eSettings.MovieExtrafanartsNumbered = true;
        var scanned = Movie(file, true);
        new Scanner().GetFolderContents_Movie(ref scanned, false);
        Check(Loaded(scanned) == "a.jpg,b.jpg" && scanned.ExtrafanartsPath == extra, "images in the previous folder are still found");
        movie = Save(movie, movie.ImagesContainer.Extrafanarts.Select(i => i.LocalFilePath).ToArray());
        Check(Loaded(movie) == "Heat-fanart1.jpg,Heat-fanart2.jpg" && Same(Path.Combine(folder, "Heat-fanart1.jpg"), p[0]) && Names(extra) == "a.jpg,b.jpg", "saving copies them to numbered files and leaves the folder");
        movie = Save(movie);
        Check(!Directory.Exists(extra) && Names(folder) == "Heat.mkv", "removing all images also clears the previous folder: " + Names(folder));

        movie = Save(movie, p[0], p[1]);
        Master.eSettings.MovieExtrafanartsNumbered = false;
        movie = Save(movie, movie.ImagesContainer.Extrafanarts.Select(i => i.LocalFilePath).ToArray());
        Check(movie.ExtrafanartsPath == extra && Names(extra) == "Heat-fanart1.jpg,Heat-fanart2.jpg", "back to the folder: " + Names(extra));

        Master.eSettings.MovieExtrafanartsNumbered = true;
        string disc = Directory.CreateDirectory(Path.Combine(root, "disc", "VIDEO_TS")).FullName, ifo = Path.Combine(disc, "VIDEO_TS.IFO");
        File.WriteAllBytes(ifo, new byte[0]);
        movie = Save(Movie(ifo, true), p[0]);
        Check(Names(Path.GetDirectoryName(disc)) == "fanart1.jpg" && Loaded(movie) == "fanart1.jpg", "DVD folder: " + Names(Path.GetDirectoryName(disc)));
    }

    static void Rename(string[] p)
    {
        string program = Functions.AppPath();
        var renamer = Assembly.LoadFrom(Directory.GetFiles(Path.Combine(program, "Modules"), "*BulkRename*.dll", SearchOption.AllDirectories).First()).GetTypes().First(t => t.Name == "FileFolderRenamer");
        string folder = Directory.CreateDirectory(Path.Combine(root, "rename")).FullName;
        foreach (string name in Others) File.WriteAllText(Path.Combine(folder, name), name);
        File.Delete(Path.Combine(folder, "Alien-fanart1b.jpg"));
        Master.eSettings.MovieExtrafanartsNumbered = true;
        var movie = Save(Movie(Path.Combine(folder, "Alien.mkv"), false), p[0], p[1]);
        movie.Source = new Database.DBSource { Path = root };
        movie.Movie.Title = "Alien (1979)";
        movie.IsOnline = true;
        var args = new object[] { movie, "$T", "$T", false, false, false };
        renamer.GetMethod("RenameSingle_Movie", BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
        movie = (Database.DBElement)args[0];
        Check(movie.ExtrafanartsPath == Path.Combine(folder, "Alien (1979)-fanart"), "location follows a renamed movie: " + movie.ExtrafanartsPath);
        Check(movie.ImagesContainer.Extrafanarts.Count == 2 && movie.ImagesContainer.Extrafanarts.All(i => File.Exists(i.LocalFilePath)) && File.Exists(Path.Combine(folder, "Alien 3-fanart1.jpg")), "renamed files");
    }

    static void Show(string[] p)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "show")).FullName;
        File.WriteAllText(Path.Combine(folder, "fanart.jpg"), "main");
        File.WriteAllText(Path.Combine(folder, "season01-fanart1.jpg"), "season");
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, IsOnline = true, Source = new Database.DBSource { Path = root }, TVShow = new TVShow { Title = "Show" } };
        Master.eSettings.TVShowExtrafanartsNumbered = false;
        show.ImagesContainer.Extrafanarts = Images(p[0]);
        Master.DB.Save_TVShow(ref show, false, false, true, false);
        Check(Names(Path.Combine(folder, "extrafanart")) == "a.jpg", "tv show default");
        Master.eSettings.TVShowExtrafanartsNumbered = true;
        show.ImagesContainer.Extrafanarts = Images(p[0], p[1]);
        Master.DB.Save_TVShow(ref show, false, false, true, false);
        var loaded = Master.DB.Load_TVShow(show.ID, false, false);
        Check(Loaded(loaded) == "fanart1.jpg,fanart2.jpg" && loaded.ExtrafanartsPath == Path.Combine(folder, "fanart"), "tv show numbered: " + Loaded(loaded));
        var scanned = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow() };
        new Scanner().GetFolderContents_TVShow(ref scanned);
        Check(Loaded(scanned) == "fanart1.jpg,fanart2.jpg", "tv show scan: " + Loaded(scanned));
        loaded.ImagesContainer.Extrafanarts.Clear();
        loaded.Source = show.Source;
        Master.DB.Save_TVShow(ref loaded, false, false, true, false);
        Check(!File.Exists(Path.Combine(folder, "fanart1.jpg")) && !Directory.Exists(Path.Combine(folder, "extrafanart")) && File.Exists(Path.Combine(folder, "season01-fanart1.jpg")), "tv show images removed: " + Names(folder));
    }

    static void Settings()
    {
        var settings = new Settings();
        Check(!settings.MovieExtrafanartsNumbered && !settings.TVShowExtrafanartsNumbered, "off by default");
        Check(ExtrafanartFiles.IsNumbered(@"C:\M\Alien-fanart") && ExtrafanartFiles.IsNumbered(@"C:\M\fanart") && !ExtrafanartFiles.IsNumbered(@"C:\M\extrafanart") && !ExtrafanartFiles.IsNumbered("") && !ExtrafanartFiles.IsNumbered(null), "kind of location");
        string many = Directory.CreateDirectory(Path.Combine(root, "many")).FullName;
        foreach (int i in new[] { 10, 2, 1 }) File.WriteAllText(Path.Combine(many, "M [x] (1)-fanart" + i + ".jpg"), "");
        Check(string.Join(",", ExtrafanartFiles.GetFiles(Path.Combine(many, "M [x] (1)-fanart")).Select(f => Path.GetFileName(f).Substring(16))) == "1.jpg,2.jpg,10.jpg", "sorted by number, special characters in the name");
        Check(ExtrafanartFiles.GetFiles(@"Q:\missing\M-fanart").Count == 0 && ExtrafanartFiles.GetFiles(@"Q:\missing\extrafanart").Count == 0, "offline folders");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        root = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        Master.eSettings = new Settings { MovieUseFrodo = true, MovieExtrafanartsFrodo = true, TVUseFrodo = true, TVShowExtrafanartsFrodo = true };
        Master.eSettings.FileSystemValidExts.AddRange(new[] { ".mkv", ".ifo" });
        AdvancedSettings.Start();
        if (!Master.DB.Connect_MyVideos()) return 3;
        try
        {
            var pictures = new[] { Picture("a.jpg", Color.Red), Picture("b.jpg", Color.Green), Picture("c.jpg", Color.Blue), Picture("d.jpg", Color.Yellow) };
            Settings();
            SharedFolder(pictures);
            OwnFolder(pictures);
            Rename(pictures);
            Show(pictures);
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} extrafanart assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
