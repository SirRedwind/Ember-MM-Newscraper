using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;

static class LibraryScan
{
    static int checks;
    static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        checks++;
    }

    [STAThread]
    static void Main(string[] args)
    {
        var root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Master.eSettings = new Settings {
            MovieGeneralIgnoreLastScan = true, TVGeneralIgnoreLastScan = true,
            MovieScraperMetaDataScan = false
        };
        AdvancedSettings.Start();
        using (var settings = new AdvancedSettings())
        {
            settings.SetSetting("FileStacking", @"(.*?)([ _.-]*(?:cd|dvd|p(?:ar)?t|dis[ck])[0-9]+)(.*?)(\.[^.]+)$", "*EmberAPP");
            settings.SetSetting("FolderStacking", "((cd|dvd|dis[ck])[0-9]+)$", "*EmberAPP");
            settings.SetSetting("NotValidFileContains", @"[^\w\s]\s?trailer|[^\w\s]\s?sample", "*EmberAPP");
        }
        Master.DB.Connect_MyVideos();
        try
        {
            if (args.Contains("--persistence"))
            {
                VerifyPersistence(root);
                Console.WriteLine("Passed {0} scan persistence assertions.", checks);
                return;
            }
            var scanner = new Scanner {
                MoviePaths = Master.DB.GetAll_Paths_Movie(),
                TVEpisodePaths = Master.DB.GetAll_Paths_TVEpisode()
            };
            Console.WriteLine("Database path keys: movies {0}, TV files {1}.", scanner.MoviePaths.Count, scanner.TVEpisodePaths.Count);
            string movieRoot = Path.Combine(root, "known-movies");
            Directory.CreateDirectory(movieRoot);
            const int folders = 6;
            for (int i = 0; i < folders; i++)
            {
                var folder = Directory.CreateDirectory(Path.Combine(movieRoot, "Movie" + i));
                string known = Path.Combine(folder.FullName, "Known CD1.mkv");
                File.WriteAllBytes(known, new byte[0]);
                File.WriteAllBytes(Path.Combine(folder.FullName, "Another.mkv"), new byte[0]);
                scanner.MoviePaths.Add(EmberAPI.FileUtils.Common.RemoveStackingMarkers(known).ToLower());
            }
            string missing = @"\\nas\library\absent.mkv";
            scanner.MoviePaths.Add(missing);
            int before = scanner.MoviePaths.Count;
            var source = new Database.DBSource { Path = movieRoot, IsSingle = true, Recursive = true };
            var watch = Stopwatch.StartNew();
            scanner.ScanSourceDirectory_Movie(source, true);
            watch.Stop();
            Check(scanner.MoviePaths.Count == before && scanner.MoviePaths.Contains(missing), "known single folders and missing paths unchanged");
            Console.WriteLine("Movie scan: {0} known two-file folders in {1} ms.", folders, watch.ElapsedMilliseconds);

            string tvRoot = Path.Combine(root, "known-tv");
            Directory.CreateDirectory(tvRoot);
            var show = new Database.DBElement(Enums.ContentType.TVShow);
            for (int i = 0; i < 600; i++)
            {
                string file = Path.Combine(tvRoot, "Episode" + i.ToString("D4") + ".mkv");
                File.WriteAllBytes(file, new byte[0]);
                scanner.TVEpisodePaths.Add(file.ToLower());
            }
            string fresh = Path.Combine(tvRoot, "Episode-New.mkv");
            File.WriteAllBytes(fresh, new byte[0]);
            File.WriteAllBytes(Path.Combine(tvRoot, "Episode-trailer.mkv"), new byte[0]);
            File.WriteAllBytes(Path.Combine(tvRoot, "Episode.nfo"), new byte[0]);
            watch.Restart();
            scanner.ScanForFiles_TV(ref show, tvRoot);
            watch.Stop();
            Check(show.Episodes.Count == 1 && show.Episodes[0].Filename == fresh, "TV membership and ignore results");
            Check(scanner.TVEpisodePaths.Count > 600, "TV known keys preserved");
            Console.WriteLine("TV discovery: 603 directory files in {0} ms.", watch.ElapsedMilliseconds);
            Console.WriteLine("Passed {0} scan assertions.", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }

    static void VerifyPersistence(string root)
    {
        var settings = Master.eSettings;
        settings.GeneralNotificationAddedMovie = settings.GeneralNotificationAddedTVEpisode = false;
        settings.MovieCleanDB = settings.MovieSetCleanDB = settings.TVCleanDB = false;
        settings.TVScraperMetaDataScan = false;
        settings.TVShowMatching.Add(new Settings.regexp { Regexp = @"s(\d+)e(\d+)()", defaultSeason = 1 });
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        string single = Directory.CreateDirectory(Path.Combine(root, "single")).FullName;
        string multi = Directory.CreateDirectory(Path.Combine(root, "multi")).FullName;
        string tv = Directory.CreateDirectory(Path.Combine(root, "tv")).FullName;
        string knownFolder = Directory.CreateDirectory(Path.Combine(single, "Known")).FullName;
        string known = Path.Combine(knownFolder, "Known CD1.mkv");
        string missing = Path.Combine(single, "Missing", "Missing.mkv");
        File.WriteAllBytes(known, new byte[0]);
        File.WriteAllBytes(Path.Combine(knownFolder, "Other.mkv"), new byte[0]);
        string freshFolder = Directory.CreateDirectory(Path.Combine(single, "Fresh")).FullName;
        string fresh = Path.Combine(freshFolder, "Fresh.mkv");
        File.WriteAllBytes(fresh, new byte[0]);
        string stack1 = Path.Combine(multi, "Stack CD1.mkv");
        File.WriteAllBytes(stack1, new byte[0]);
        File.WriteAllBytes(Path.Combine(multi, "Stack CD2.mkv"), new byte[0]);
        File.WriteAllBytes(Path.Combine(multi, "Stack-trailer.mkv"), new byte[0]);
        string showFolder = Directory.CreateDirectory(Path.Combine(tv, "Fixture Show")).FullName;
        string first = Path.Combine(showFolder, "Fixture S01E01.mkv");
        string second = Path.Combine(showFolder, "Fixture S01E02.mkv");
        File.WriteAllBytes(first, new byte[0]);
        File.WriteAllBytes(second, new byte[0]);

        void Execute(string sql, params string[] values)
        {
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = sql;
                for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("p" + i, values[i]);
                command.ExecuteNonQuery();
            }
        }
        string[] Query(string sql)
        {
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = sql;
                using (var reader = command.ExecuteReader())
                {
                    var rows = new List<string>();
                    while (reader.Read()) rows.Add(reader[0].ToString());
                    return rows.ToArray();
                }
            }
        }

        Execute("INSERT INTO moviesource(idSource,strName,strPath,bRecursive,bSingle) VALUES(90001,'Single',?,1,1)", single);
        Execute("INSERT INTO moviesource(idSource,strName,strPath,bRecursive,bSingle) VALUES(90002,'Multi',?,1,0)", multi);
        Execute("INSERT INTO tvshowsource(idSource,strName,strPath,strLastScan,strLanguage,iOrdering,bExclude,iEpisodeSorting,bSingle) " +
            "VALUES(90003,'TV',?,'1900/01/01','en-US',0,0,0,0)", tv);
        Execute("UPDATE movie SET idSource=90001, MoviePath=? WHERE idMovie=26197", known);
        Execute("UPDATE movie SET idSource=90001, MoviePath=? WHERE idMovie=(SELECT min(idMovie) FROM movie WHERE idMovie<>26197)", missing);
        var scan = new Scanner();
        bool ended = false;
        scan.ProgressUpdate += progress =>
        {
            if (progress.EventType == Enums.ScannerEventType.ScannerEnded) ended = true;
        };
        void Run()
        {
            ended = false;
            scan.Start(new Structures.ScanOrClean { Movies = true, TV = true }, new List<long> { 90001, 90002, 90003 }, "");
            var timer = Stopwatch.StartNew();
            while (!ended)
            {
                Application.DoEvents();
                Thread.Sleep(10);
                if (timer.ElapsedMilliseconds > 120000) throw new TimeoutException("isolated scanner completion");
            }
        }
        string[] Movies() => Query("SELECT MoviePath FROM movie WHERE idSource IN(90001,90002) ORDER BY MoviePath");
        string[] Episodes() => Query("SELECT f.strFilename FROM episode e JOIN files f ON f.idFile=e.idFile JOIN tvshow s ON s.idShow=e.idShow WHERE s.idSource=90003 ORDER BY f.strFilename");

        Run();
        var moviePaths = Movies();
        Check(moviePaths.SequenceEqual(new[] { known, missing, fresh, stack1 }.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)), "single folder, stack, new and missing movie persistence");
        Check(Episodes().SequenceEqual(new[] { first, second }), "new episodes persisted");
        File.Delete(first);
        string third = Path.Combine(showFolder, "Fixture S01E03.mkv");
        File.WriteAllBytes(third, new byte[0]);
        Run();
        Check(Movies().SequenceEqual(moviePaths), "repeat movie scan unchanged");
        Check(Episodes().SequenceEqual(new[] { first, second, third }), "known and missing episodes preserved; new episode added");
        Check(Query("PRAGMA integrity_check").SequenceEqual(new[] { "ok" }), "isolated database integrity");
        Console.WriteLine("Persistence: 4 movie rows, 3 episode rows after repeat; integrity ok.");
    }
}
