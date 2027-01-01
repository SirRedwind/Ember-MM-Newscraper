using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;
using FileUtils = EmberAPI.FileUtils;

static class TVSeasonArtworkSave
{
    static readonly DateTime OldTimestamp = new DateTime(2001, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static int checks;

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        checks++;
    }

    static void MakeImage(string path, Color color)
    {
        using (var bitmap = new Bitmap(64, 64))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(color);
            bitmap.Save(path, ImageFormat.Jpeg);
        }
    }

    static void Save(ref Database.DBElement season, string source)
    {
        season.ImagesContainer = new ImagesContainer();
        season.ImagesContainer.Poster.LocalFilePath = source;
        Master.DB.Save_TVSeason(ref season, false, true, false);
    }

    static void VerifySeason(string media, int number, bool baseline)
    {
        var season = new Database.DBElement(Enums.ContentType.TVSeason)
        {
            ShowID = 1, ShowPath = media,
            TVSeason = new SeasonDetails { Season = number, Title = "Fixture season" }
        };
        var modifier = number == -1 ? Enums.ModifierType.AllSeasonsPoster : Enums.ModifierType.SeasonPoster;
        var paths = number == -1 ? FileUtils.GetFilenameList.TVShow(season, modifier) :
            FileUtils.GetFilenameList.TVSeason(season, modifier);
        Check(paths.Count == 2, "fixture has two enabled artwork destinations");
        string primary = paths[0], alternate = paths[1];
        MakeImage(primary, Color.Blue);
        File.Copy(primary, alternate);
        File.SetLastWriteTimeUtc(primary, OldTimestamp);
        File.SetLastWriteTimeUtc(alternate, OldTimestamp);
        byte[] expected = File.ReadAllBytes(primary);

        Save(ref season, primary);
        Check(season.IDSpecified, "season row saved");
        long id = season.ID;
        Check(File.ReadAllBytes(primary).SequenceEqual(expected) && File.ReadAllBytes(alternate).SequenceEqual(expected),
            "both destinations retain the exact source bytes");
        Check(Master.DB.Get_ArtForItem(id, "season", "poster") == alternate, "last configured destination remains the database reference");
        int unchanged = paths.Count(path => File.GetLastWriteTimeUtc(path) == OldTimestamp);
        Check(unchanged == (baseline ? 0 : 2), "identical artwork destination timestamps");

        byte[] changed = (byte[])expected.Clone();
        changed[changed.Length / 2] ^= 1;
        File.WriteAllBytes(alternate, changed);
        File.SetLastWriteTimeUtc(primary, OldTimestamp);
        File.SetLastWriteTimeUtc(alternate, OldTimestamp);
        Save(ref season, primary);
        Check(season.ID == id && File.ReadAllBytes(alternate).SequenceEqual(expected), "different same-length destination is replaced and season ID is stable");
        Check(File.GetLastWriteTimeUtc(alternate) != OldTimestamp, "changed destination is written");
        Check((File.GetLastWriteTimeUtc(primary) == OldTimestamp) != baseline, "unchanged sibling destination behavior");

        File.Delete(alternate);
        Save(ref season, primary);
        Check(File.Exists(alternate) && File.ReadAllBytes(alternate).SequenceEqual(expected), "missing destination is created");
        Check(Master.DB.Get_ArtForItem(id, "season", "poster") == alternate, "database reference remains valid after recreation");

        if (number == 1)
        {
            string source = Path.Combine(Path.GetDirectoryName(media), "resize-source.jpg");
            MakeImage(source, Color.Red);
            Master.eSettings.TVSeasonPosterResize = true;
            Master.eSettings.TVSeasonPosterWidth = 32;
            Master.eSettings.TVSeasonPosterHeight = 32;
            Save(ref season, source);
            using (var image = System.Drawing.Image.FromFile(alternate))
                Check(image.Width == 32 && image.Height == 32, "configured resize still writes resized artwork");
            Check(File.ReadAllBytes(primary).SequenceEqual(File.ReadAllBytes(alternate)), "resized artwork is written to both destinations");
            Check(Master.DB.Get_ArtForItem(id, "season", "poster") == alternate, "resized artwork retains its database reference");
            Master.eSettings.TVSeasonPosterResize = false;
        }

        Console.WriteLine("Season {0}: {1}/2 identical destinations left untouched.", number, unchanged);
    }

    static void VerifyFailedSeasonArtwork(string media, int number, bool reproduceFailure)
    {
        bool all = number == -1;
        string prefix = all ? "integrity-all" : "integrity-season";
        string[] types = { "banner", "fanart", "landscape", "poster" };
        string blue = Path.Combine(media, prefix + "-blue.jpg");
        string green = Path.Combine(media, prefix + "-green.jpg");
        MakeImage(blue, Color.Blue);
        MakeImage(green, Color.Green);
        var season = new Database.DBElement(Enums.ContentType.TVSeason)
        {
            ShowID = 1, ShowPath = media,
            TVSeason = new SeasonDetails { Season = number, Title = "Artwork integrity fixture" }
        };
        Master.eSettings.TVUseFrodo = false;
        Master.eSettings.TVUseExpert = true;
        string Name(string type, string suffix) => prefix + "-" + type + "-" + suffix + ".jpg";
        string[] Paths(string suffix) => types.Select(type => Path.Combine(media, Name(type, suffix))).ToArray();
        void Configure(string suffix, bool partial = false)
        {
            string Target(string type) => suffix == "" ? "" : Name(type, suffix) + (partial ? "," + Name(type, "blocked") : "");
            if (all)
            {
                Master.eSettings.TVAllSeasonsBannerExpert = Target("banner");
                Master.eSettings.TVAllSeasonsFanartExpert = Target("fanart");
                Master.eSettings.TVAllSeasonsLandscapeExpert = Target("landscape");
                Master.eSettings.TVAllSeasonsPosterExpert = Target("poster");
            }
            else
            {
                Master.eSettings.TVSeasonBannerExpert = Target("banner");
                Master.eSettings.TVSeasonFanartExpert = Target("fanart");
                Master.eSettings.TVSeasonLandscapeExpert = Target("landscape");
                Master.eSettings.TVSeasonPosterExpert = Target("poster");
            }
        }
        void SaveArtwork(string source)
        {
            season.ImagesContainer = new ImagesContainer();
            season.ImagesContainer.Banner.LocalFilePath = source;
            season.ImagesContainer.Fanart.LocalFilePath = source;
            season.ImagesContainer.Landscape.LocalFilePath = source;
            season.ImagesContainer.Poster.LocalFilePath = source;
            Master.DB.Save_TVSeason(ref season, false, true, false);
        }
        bool References(string[] paths) => types.Select(type => Master.DB.Get_ArtForItem(season.ID, "season", type)).SequenceEqual(paths);
        bool SameBytes(string[] paths, string source) => paths.All(path => File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(source)));

        Configure("original");
        SaveArtwork(blue);
        Check(season.IDSpecified && References(Paths("original")), "all four original references persisted");
        long id = season.ID;
        var blocked = Paths("blocked");
        foreach (var path in blocked) File.Copy(blue, path);
        var locks = new System.Collections.Generic.List<FileStream>();
        try
        {
            foreach (var path in blocked) locks.Add(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read));
            Configure("blocked");
            season.ID = -1; // The save must resolve the existing logical season identity.
            SaveArtwork(green);
            Check(season.ID == id && SameBytes(blocked, blue) && SameBytes(Paths("original"), blue), "blocked writes preserve logical season ID and file bytes");
            Check(References(Paths(reproduceFailure ? "blocked" : "original")), "blocked writes retain stored references for the resolved season");
            if (reproduceFailure) return;
            Configure("alternate", true);
            SaveArtwork(green);
            Check(References(Paths("alternate")) && SameBytes(Paths("alternate"), green) && SameBytes(blocked, blue), "partial success records only confirmed artwork paths");
        }
        finally { foreach (var handle in locks) handle.Dispose(); }

        Configure("directory");
        foreach (var path in Paths("directory")) Directory.CreateDirectory(path);
        SaveArtwork(blue);
        Check(References(Paths("alternate")) && Paths("directory").All(Directory.Exists), "directory destinations retain confirmed references");
        if (!all)
        {
            var newSeason = new Database.DBElement(Enums.ContentType.TVSeason)
            {
                ID = id, ShowID = 1, ShowPath = media,
                TVSeason = new SeasonDetails { Season = 3, Title = "New season with stale ID" }
            };
            newSeason.ImagesContainer.Banner.LocalFilePath = blue;
            newSeason.ImagesContainer.Fanart.LocalFilePath = blue;
            newSeason.ImagesContainer.Landscape.LocalFilePath = blue;
            newSeason.ImagesContainer.Poster.LocalFilePath = blue;
            Master.DB.Save_TVSeason(ref newSeason, false, true, false);
            Check(newSeason.IDSpecified && newSeason.ID != id &&
                types.All(type => Master.DB.Get_ArtForItem(newSeason.ID, "season", type) == "") && References(Paths("alternate")),
                "new season with stale incoming ID cannot inherit another season's artwork references");
        }

        foreach (var path in blocked) File.SetAttributes(path, FileAttributes.ReadOnly);
        Configure("blocked");
        try
        {
            Configure("blocked");
            SaveArtwork(green);
            Check(References(Paths("alternate")) && SameBytes(blocked, blue), "read-only changed destinations preserve references and bytes");
        }
        finally { foreach (var path in blocked) File.SetAttributes(path, FileAttributes.Normal); }
        SaveArtwork(green);
        Check(References(blocked) && SameBytes(blocked, green), "successful retry updates all four references");
        Configure("");
        SaveArtwork(blue);
        Check(References(types.Select(t => "").ToArray()), "disabled destinations retain prior clear behavior");
        Check(!Directory.GetFiles(media, "*.tmp").Any(), "staged files cleaned up");
        Master.eSettings.TVUseFrodo = true;
    }

    // Every season and All Seasons image type has its own size limit.
    static void VerifyResize(string media)
    {
        Master.eSettings.TVUseFrodo = false;
        Master.eSettings.TVUseExpert = true;
        string large = Path.Combine(media, "large.jpg");
        MakeImage(large, Color.Red);
        foreach (int number in new[] { -1, 4 })
            foreach (string type in new[] { "Banner", "Fanart", "Poster" })
            {
                string prefix = number == -1 ? "TVAllSeasons" : "TVSeason", name = "resize" + number + type + ".jpg";
                Action<string, object> set = (setting, value) => typeof(Settings).GetProperty(prefix + type + setting).SetValue(Master.eSettings, value);
                set("Expert", name); set("Resize", true); set("Width", 32); set("Height", 32);
                var season = new Database.DBElement(Enums.ContentType.TVSeason) { ShowID = 1, ShowPath = media, TVSeason = new SeasonDetails { Season = number, Title = "Resize" } };
                ((EmberAPI.MediaContainers.Image)typeof(ImagesContainer).GetProperty(type).GetValue(season.ImagesContainer)).LocalFilePath = large;
                Master.DB.Save_TVSeason(ref season, false, true, false);
                using (var saved = new Bitmap(Path.Combine(media, name))) Check(saved.Width == 32, prefix + type + " size limit");
                set("Resize", false); set("Expert", "");
            }
        Master.eSettings.TVUseFrodo = true;
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        string media = Directory.CreateDirectory(Path.Combine(root, "media")).FullName;
        Master.eSettings = new Settings
        {
            TVUseFrodo = true, TVSeasonPosterFrodo = true, TVUseExpert = true,
            TVSeasonPosterExpert = "season{0}-alternate.jpg", TVAllSeasonsPosterExpert = "season-all-alternate.jpg",
            TVSeasonPosterResize = false, TVAllSeasonsPosterResize = false
        };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated fixture database opened");
        try
        {
            using (var command = new SQLiteCommand("INSERT INTO tvshow(idShow,idSource,TVShowPath,Title) VALUES (1,1,@path,'Fixture show')", Master.DB.MyVideosDBConn))
            {
                command.Parameters.AddWithValue("@path", media);
                command.ExecuteNonQuery();
            }
            if (args.Contains("--season-write-baseline"))
            {
                VerifyFailedSeasonArtwork(media, 2, true);
                VerifyFailedSeasonArtwork(media, -1, true);
                Console.WriteLine("Baseline reproduced unconfirmed season artwork references ({0} assertions).", checks);
                return;
            }
            VerifySeason(media, 1, baseline);
            VerifySeason(media, -1, baseline);
            if (!baseline)
            {
                VerifyFailedSeasonArtwork(media, 2, false);
                VerifyFailedSeasonArtwork(media, -1, false);
                VerifyResize(media);
            }
            using (var command = new SQLiteCommand("PRAGMA quick_check", Master.DB.MyVideosDBConn))
                Check((string)command.ExecuteScalar() == "ok", "database integrity preserved");
            Console.WriteLine("{0}: passed {1} season artwork save assertions.", baseline ? "Baseline" : "Corrected", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
