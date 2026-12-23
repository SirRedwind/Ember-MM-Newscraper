using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

// Run from an empty disposable working directory with an isolated runtime.
// --baseline reproduces the original stale-target database reference.
static class MovieArtworkPersistence
{
    static int checks;

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
    }

    static void MakeImage(string path, Color color)
    {
        using (var image = new Bitmap(24, 24))
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(color);
            image.Save(path, ImageFormat.Jpeg);
        }
    }

    static void Save(Database.DBElement movie, string source, string names)
    {
        Master.eSettings.MoviePosterExpertSingle = names;
        var chosen = new ImagesContainer();
        chosen.Poster.LocalFilePath = source;
        Master.DB.Save_MovieArtwork(movie, chosen);
    }

    static string Reference(Database.DBElement movie) => Master.DB.Get_ArtForItem(movie.ID, "movie", "poster");

    static bool SameBytes(string path, string expected) => File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(expected));

    static void AddMovie(string database, string video)
    {
        using (var connection = new SQLiteConnection("Data Source=" + database + ";Version=3;"))
        {
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO movie(idMovie,idSource,MoviePath,Title) VALUES (1,1,@path,'Fixture movie')";
                command.Parameters.AddWithValue("@path", video);
                command.ExecuteNonQuery();
            }
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Directory.CreateDirectory(Master.SettingsPath);
        Master.eSettings = new Settings { MovieUseExpert = true };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "new isolated fixture database");
        try
        {
            string media = Directory.CreateDirectory(Path.Combine(root, "media")).FullName;
            string original = Path.Combine(media, "original.jpg");
            string blocked = Path.Combine(media, "blocked.jpg");
            string alternate = Path.Combine(media, "alternate.jpg");
            string missing = Path.Combine(media, "directory.jpg");
            string blue = Path.Combine(root, "blue.jpg");
            string red = Path.Combine(root, "red.jpg");
            string green = Path.Combine(root, "green.jpg");
            MakeImage(blue, Color.Blue);
            MakeImage(red, Color.Red);
            MakeImage(green, Color.Green);
            string video = Path.Combine(media, "Movie.mkv");
            File.WriteAllBytes(video, new byte[0]);
            string database = Path.Combine(Master.SettingsPath, "MyVideos48.emm");
            AddMovie(database, video);
            var movie = new Database.DBElement(Enums.ContentType.Movie) { ID = 1, Filename = video, IsSingle = true };

            Save(movie, blue, "original.jpg");
            Check(Reference(movie) == original && SameBytes(original, blue), "new artwork and database reference");
            movie.ImagesContainer.Poster.LocalFilePath = original;
            Save(movie, red, "original.jpg");
            Check(Reference(movie) == original && SameBytes(original, red), "normal existing artwork replacement");

            File.Copy(blue, blocked);
            using (File.Open(blocked, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Save(movie, green, "blocked.jpg");
                Check(SameBytes(blocked, blue) && SameBytes(original, red), "sharing violation preserves both files");
                Check(Reference(movie) == (baseline ? blocked : original), "failed write reference outcome");
            }
            if (baseline)
            {
                Console.WriteLine("Baseline reproduced stale-target reference after write failure ({0} assertions).", checks);
                return;
            }

            // Existing referenced artwork is also preserved when its destination is locked.
            using (File.Open(original, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Save(movie, green, "original.jpg");
                Check(SameBytes(original, red) && Reference(movie) == original, "locked referenced artwork unchanged");
            }
            Directory.CreateDirectory(missing);
            Save(movie, green, "directory.jpg");
            Check(Directory.Exists(missing) && Reference(movie) == original, "unwritable new target does not change reference");
            File.SetAttributes(blocked, FileAttributes.ReadOnly);
            try
            {
                Save(movie, green, "blocked.jpg");
                Check(SameBytes(blocked, blue) && Reference(movie) == original, "read-only target and reference preserved");
            }
            finally { File.SetAttributes(blocked, FileAttributes.Normal); }
            using (File.Open(blocked, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Save(movie, green, "alternate.jpg,blocked.jpg");
                Check(SameBytes(alternate, green) && SameBytes(blocked, blue), "alternate written, blocked file preserved");
                Check(Reference(movie) == alternate, "last successful configured path is referenced");
            }
            Save(movie, green, "blocked.jpg");
            Check(SameBytes(blocked, green) && Reference(movie) == blocked, "successful retry updates reference");
            Check(!Directory.GetFiles(media, "*.tmp").Any(), "no staged artwork remains");
            using (var connection = new SQLiteConnection("Data Source=" + database + ";Version=3;"))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT url FROM art WHERE media_id=1 AND type='poster' AND media_type='movie'";
                    Check((string)command.ExecuteScalar() == blocked, "persisted reference matches successful file");
                    command.CommandText = "PRAGMA integrity_check";
                    Check((string)command.ExecuteScalar() == "ok", "SQLite database integrity");
                }
            }
            Console.WriteLine("Passed {0} focused artwork persistence assertions.", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
