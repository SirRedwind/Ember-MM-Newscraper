using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

static class TVShowArtworkPersistence
{
    static readonly string[] Types = { "banner", "characterart", "clearart", "clearlogo", "fanart", "keyart", "landscape", "poster" };
    static readonly DateTime OldTimestamp = new DateTime(2001, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static int checks;
    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }
    static void MakeImage(string path, Color color)
    {
        using (var image = new Bitmap(64, 64))
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(color);
            image.Save(path, ImageFormat.Jpeg);
        }
    }
    static void Configure(string suffix, bool partial = false)
    {
        string Target(string type) => suffix == "" ? "" : type + "-" + suffix + ".jpg" + (partial ? "," + type + "-blocked.jpg" : "");
        var settings = Master.eSettings;
        settings.TVShowBannerExpert = Target("banner");
        settings.TVShowCharacterArtExpert = Target("characterart");
        settings.TVShowClearArtExpert = Target("clearart");
        settings.TVShowClearLogoExpert = Target("clearlogo");
        settings.TVShowFanartExpert = Target("fanart");
        settings.TVShowKeyartExpert = Target("keyart");
        settings.TVShowLandscapeExpert = Target("landscape");
        settings.TVShowPosterExpert = Target("poster");
    }
    static void Save(ref Database.DBElement show, string source)
    {
        show.ImagesContainer = new ImagesContainer();
        foreach (var image in new[] { show.ImagesContainer.Banner, show.ImagesContainer.CharacterArt, show.ImagesContainer.ClearArt,
            show.ImagesContainer.ClearLogo, show.ImagesContainer.Fanart, show.ImagesContainer.Keyart, show.ImagesContainer.Landscape, show.ImagesContainer.Poster })
            image.LocalFilePath = source;
        Master.DB.Save_TVShow(ref show, false, false, true, false);
    }
    static string[] References(Database.DBElement show) => Types.Select(type => Master.DB.Get_ArtForItem(show.ID, "tvshow", type)).ToArray();
    static bool SameBytes(string[] paths, string source) => paths.All(path => File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(source)));
    static string[] Paths(string media, string suffix) => Types.Select(type => Path.Combine(media, type + "-" + suffix + ".jpg")).ToArray();

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        string media = Directory.CreateDirectory(Path.Combine(root, "media")).FullName;
        Master.eSettings = new Settings { TVUseFrodo = false, TVUseExpert = true, TVShowPosterResize = false, TVShowFanartResize = false, TVShowBannerResize = false, TVShowKeyartResize = false };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            string blue = Path.Combine(root, "blue.jpg"), green = Path.Combine(root, "green.jpg");
            MakeImage(blue, Color.Blue);
            MakeImage(green, Color.Green);
            var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = media, TVShow = new TVShow { Title = "Fixture show artwork" } };
            Configure("original");
            Save(ref show, blue);
            long id = show.ID;
            var original = Paths(media, "original");
            Check(show.IDSpecified && References(show).SequenceEqual(original) && SameBytes(original, blue), "initial artwork files and references confirmed");
            var blocked = Paths(media, "blocked");
            foreach (var path in blocked) File.Copy(blue, path);
            var handles = new List<FileStream>();
            try
            {
                foreach (var path in blocked) handles.Add(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read));
                Configure("blocked");
                Save(ref show, green);
                Check(show.ID == id && SameBytes(blocked, blue) && SameBytes(original, blue), "locked files and show identity preserved");
                Check(References(show).SequenceEqual(baseline ? blocked : original), "failed writes retain only previously confirmed references");
                if (baseline)
                {
                    Console.WriteLine("Baseline reproduced unconfirmed show artwork references ({0} assertions).", checks);
                    return;
                }
                Configure("alternate", true);
                Save(ref show, green);
                var alternate = Paths(media, "alternate");
                Check(References(show).SequenceEqual(alternate) && SameBytes(alternate, green) && SameBytes(blocked, blue), "last successful configured artwork paths referenced");
            }
            finally { foreach (var handle in handles) handle.Dispose(); }
            var alternatePaths = Paths(media, "alternate");
            Configure("directory");
            foreach (var path in Paths(media, "directory")) Directory.CreateDirectory(path);
            Save(ref show, blue);
            Check(References(show).SequenceEqual(alternatePaths), "directory destination cannot replace references");
            Configure("blocked");
            foreach (var path in blocked) File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                Save(ref show, green);
                Check(References(show).SequenceEqual(alternatePaths) && SameBytes(blocked, blue), "read-only targets preserve bytes and references");
            }
            finally { foreach (var path in blocked) File.SetAttributes(path, FileAttributes.Normal); }
            Save(ref show, green);
            Check(References(show).SequenceEqual(blocked) && SameBytes(blocked, green), "successful retry updates all eight references");
            handles.Clear();
            try
            {
                foreach (var path in blocked) handles.Add(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read));
                Save(ref show, blue);
                Check(References(show).SequenceEqual(blocked) && SameBytes(blocked, green), "locked referenced artwork remains intact");
            }
            finally { foreach (var handle in handles) handle.Dispose(); }
            foreach (var path in blocked) File.SetLastWriteTimeUtc(path, OldTimestamp);
            Save(ref show, green);
            Check(blocked.All(path => File.GetLastWriteTimeUtc(path) == OldTimestamp) && SameBytes(blocked, green), "identical show artwork is not rewritten");

            string newMedia = Directory.CreateDirectory(Path.Combine(root, "new-show")).FullName;
            Configure("directory");
            foreach (var path in Paths(newMedia, "directory")) Directory.CreateDirectory(path);
            var newShow = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = newMedia, TVShow = new TVShow { Title = "New show with unavailable artwork" } };
            Save(ref newShow, blue);
            Check(newShow.IDSpecified && newShow.ID != id && References(newShow).All(string.IsNullOrEmpty) && References(show).SequenceEqual(blocked), "new show stores no paths for failed destinations");
            Configure("");
            Save(ref show, blue);
            Check(References(show).All(string.IsNullOrEmpty), "disabled destinations retain prior clear behavior");
            Check(!Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), "staged temporary files cleaned up");
            using (var command = new SQLiteCommand("PRAGMA integrity_check", Master.DB.MyVideosDBConn))
                Check(Convert.ToString(command.ExecuteScalar()) == "ok", "SQLite integrity preserved");
            Console.WriteLine("Passed {0} show artwork persistence assertions", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
