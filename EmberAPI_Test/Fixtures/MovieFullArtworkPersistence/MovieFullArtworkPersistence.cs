using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;
using FileUtils = EmberAPI.FileUtils;

static class MovieFullArtworkPersistence
{
    static readonly string[] Types = { "banner", "clearart", "clearlogo", "discart", "fanart", "keyart", "landscape", "poster" };
    static readonly DateTime OldTimestamp = new DateTime(2001, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static int checks;
    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }
    static void CreateImage(string path, Color color)
    {
        using (var image = new Bitmap(64, 64))
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(color);
            image.Save(path, ImageFormat.Jpeg);
        }
    }
    static Database.DBElement Movie(string folder, string title)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "movie.mkv");
        File.WriteAllBytes(path, new byte[0]);
        return new Database.DBElement(Enums.ContentType.Movie) { Filename = path, IsSingle = true, Movie = new EmberAPI.MediaContainers.Movie { Title = title } };
    }
    static void Configure(string suffix, bool partial = false)
    {
        string Target(string type) => suffix == "" ? "" : type + "-" + suffix + ".jpg" + (partial ? "," + type + "-blocked.jpg" : "");
        var settings = Master.eSettings;
        settings.MovieUseFrodo = false;
        settings.MovieUseExpert = true;
        settings.MovieBannerExpertSingle = Target("banner");
        settings.MovieClearArtExpertSingle = Target("clearart");
        settings.MovieClearLogoExpertSingle = Target("clearlogo");
        settings.MovieDiscArtExpertSingle = Target("discart");
        settings.MovieFanartExpertSingle = Target("fanart");
        settings.MovieKeyartExpertSingle = Target("keyart");
        settings.MovieLandscapeExpertSingle = Target("landscape");
        settings.MoviePosterExpertSingle = Target("poster");
    }
    static void Save(Database.DBElement movie, string source, bool force = false, bool posterOnly = false)
    {
        movie.ImagesContainer = new ImagesContainer();
        var images = movie.ImagesContainer;
        images.Poster.LocalFilePath = source;
        if (!posterOnly)
            foreach (var image in new[] { images.Banner, images.ClearArt, images.ClearLogo, images.DiscArt, images.Fanart, images.Keyart, images.Landscape })
                image.LocalFilePath = source;
        Master.DB.Save_Movie(movie, false, false, true, false, force);
    }
    static string[] References(Database.DBElement movie) => Types.Select(type => Master.DB.Get_ArtForItem(movie.ID, "movie", type)).ToArray();
    static string PosterReference(Database.DBElement movie) => Master.DB.Get_ArtForItem(movie.ID, "movie", "poster");
    static bool SameBytes(string[] paths, string source) => paths.All(path => File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(source)));
    static string[] Paths(string folder, string suffix) => Types.Select(type => Path.Combine(folder, type + "-" + suffix + ".jpg")).ToArray();

    static void VerifyOrdinarySave(string root, string blue, string green, bool baseline)
    {
        string media = Path.Combine(root, "ordinary");
        var movie = Movie(media, "Ordinary movie fixture");
        Configure("original");
        Save(movie, blue);
        long id = movie.ID;
        var original = Paths(media, "original");
        Check(movie.IDSpecified && References(movie).SequenceEqual(original) && SameBytes(original, blue), "initial movie artwork references confirmed");
        var blocked = Paths(media, "blocked");
        foreach (var path in blocked) File.Copy(blue, path);
        var handles = new List<FileStream>();
        try
        {
            foreach (var path in blocked) handles.Add(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read));
            Configure("blocked");
            Save(movie, green);
            Check(movie.ID == id && SameBytes(blocked, blue) && SameBytes(original, blue), "locked files and movie identity preserved");
            Check(References(movie).SequenceEqual(baseline ? blocked : original), "failed full-save writes retain only previously confirmed references");
            if (baseline) return;
            Configure("alternate", true);
            Save(movie, green);
            var alternate = Paths(media, "alternate");
            Check(References(movie).SequenceEqual(alternate) && SameBytes(alternate, green) && SameBytes(blocked, blue), "partial success records last confirmed destinations");
        }
        finally { foreach (var handle in handles) handle.Dispose(); }

        var alternatePaths = Paths(media, "alternate");
        Configure("directory");
        foreach (var path in Paths(media, "directory")) Directory.CreateDirectory(path);
        Save(movie, blue);
        Check(References(movie).SequenceEqual(alternatePaths), "directory destination retains earlier references");
        Configure("blocked");
        foreach (var path in blocked) File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Save(movie, green);
            Check(References(movie).SequenceEqual(alternatePaths) && SameBytes(blocked, blue), "read-only destinations retain bytes and previous references");
        }
        finally { foreach (var path in blocked) File.SetAttributes(path, FileAttributes.Normal); }
        Save(movie, green);
        Check(References(movie).SequenceEqual(blocked) && SameBytes(blocked, green), "successful retry updates all references");
        foreach (var path in blocked) File.SetLastWriteTimeUtc(path, OldTimestamp);
        Save(movie, green);
        Check(blocked.All(path => File.GetLastWriteTimeUtc(path) == OldTimestamp) && SameBytes(blocked, green), "identical primary movie artwork does not get rewritten");
        Configure("directory");
        string newMedia = Path.Combine(root, "new");
        var newMovie = Movie(newMedia, "New ordinary movie fixture");
        foreach (var path in Paths(newMedia, "directory")) Directory.CreateDirectory(path);
        Save(newMovie, blue);
        Check(newMovie.IDSpecified && newMovie.ID != id && References(newMovie).All(string.IsNullOrEmpty) && References(movie).SequenceEqual(blocked), "new movie stores no unconfirmed references");
        Configure("");
        Save(movie, blue);
        Check(References(movie).All(string.IsNullOrEmpty), "disabled destinations retain prior clear behavior");
    }

    static void VerifyForcedCleanup(string root, string blue, string green, bool baseline)
    {
        string media = Path.Combine(root, "cleanup");
        var movie = Movie(media, "Forced cleanup fixture");
        Configure("");
        Master.eSettings.MovieUseExpert = false;
        Master.eSettings.MovieUseFrodo = true;
        Master.eSettings.MoviePosterFrodo = true;
        Save(movie, blue, false, true);
        string original = FileUtils.GetFilenameList.Movie(movie, Enums.ModifierType.MainPoster).Single();
        Check(PosterReference(movie) == original && SameBytes(new[] { original }, blue), "known naming-convention poster saved");
        Configure("blocked");
        string blocked = Path.Combine(media, "poster-blocked.jpg");
        File.Copy(blue, blocked);
        using (File.Open(blocked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Save(movie, green, true, true);
            if (baseline)
            {
                Check(!File.Exists(original) && PosterReference(movie) == blocked, "baseline cleanup deletes known artwork before failed replacement");
                return;
            }
            Check(File.Exists(original) && SameBytes(new[] { original, blocked }, blue) && PosterReference(movie) == original, "failed forced cleanup preserves original artwork and reference");
            Configure("alternate", true);
            Save(movie, green, true, true);
            Check(File.Exists(original) && PosterReference(movie) == Path.Combine(media, "poster-alternate.jpg"), "partial forced cleanup retains previous artwork and records successful alternate");
        }
        Configure("blocked");
        Save(movie, green, true, true);
        Check(!File.Exists(original) && SameBytes(new[] { blocked }, green) && PosterReference(movie) == blocked, "successful forced cleanup removes obsolete convention after replacement");
        Master.eSettings.MoviePosterExpertSingle = ".\\" + Path.GetFileName(original);
        Save(movie, green, true, true);
        Check(File.Exists(original) && SameBytes(new[] { original }, green) && Path.GetFullPath(PosterReference(movie)) == original,
            "forced cleanup respects the normalized configured destination");
        Check(!Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), "no staged artwork remains");
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        Master.eSettings = new Settings { MovieUseExpert = true, MovieUseFrodo = false };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            string blue = Path.Combine(root, "blue.jpg"), green = Path.Combine(root, "green.jpg");
            CreateImage(blue, Color.Blue);
            CreateImage(green, Color.Green);
            VerifyOrdinarySave(root, blue, green, baseline);
            VerifyForcedCleanup(root, blue, green, baseline);
            using (var command = new SQLiteCommand("PRAGMA integrity_check", Master.DB.MyVideosDBConn))
                Check(Convert.ToString(command.ExecuteScalar()) == "ok", "SQLite integrity preserved");
            Console.WriteLine("{0}: {1} full movie artwork assertions", baseline ? "Baseline reproduced full-save and forced-cleanup defects" : "Corrected", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
