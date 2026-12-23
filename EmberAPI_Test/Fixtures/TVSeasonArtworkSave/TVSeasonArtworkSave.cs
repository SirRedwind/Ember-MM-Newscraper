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

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N"))).FullName;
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
            VerifySeason(media, 1, baseline);
            VerifySeason(media, -1, baseline);
            using (var command = new SQLiteCommand("PRAGMA quick_check", Master.DB.MyVideosDBConn))
                Check((string)command.ExecuteScalar() == "ok", "database integrity preserved");
            Console.WriteLine("{0}: passed {1} season artwork save assertions.", baseline ? "Baseline" : "Corrected", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
