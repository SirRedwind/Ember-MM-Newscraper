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
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested architecture");
        var root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "Profiles", "Default")).FullName;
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
            Check(scanner.TVEpisodePaths.Count >= 600, "TV known keys preserved");
            Console.WriteLine("TV discovery: 603 directory files in {0} ms.", watch.ElapsedMilliseconds);
            VerifyPersistence(root);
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
        // Recycle bins and snapshots of a NAS are never scanned, the checks below expect none of these files.
        foreach (string source in new[] { single, multi, tv })
            foreach (string bin in new[] { "@Recycle", "#recycle", "@Recently-Snapshot" })
            {
                string deleted = Directory.CreateDirectory(Path.Combine(source, bin, "Fixture Show")).FullName;
                File.WriteAllBytes(Path.Combine(deleted, "Deleted S01E09.mkv"), new byte[0]);
                File.WriteAllBytes(Path.Combine(source, bin, "Deleted S01E08.mkv"), new byte[0]);
            }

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
        Action<int, string> movie = (id, path) => Execute("INSERT OR REPLACE INTO movie(idMovie,idSource,MoviePath,Type,Title) VALUES(" + id + ",90001,?,1,'Fixture')", path);
        movie(26197, known);
        movie(26198, missing);
        // As in Ember, all messages of a scan arrive on this thread. Otherwise the ones that follow ScannerEnded can come too late.
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var scan = new Scanner();
        bool ended = false;
        string unreachable = null, unnumbered = null;
        scan.ProgressUpdate += progress =>
        {
            if (progress.EventType == Enums.ScannerEventType.ScannerEnded) ended = true;
            if (progress.EventType.ToString() == "FoldersUnreachable") unreachable = progress.Message;
            if (progress.EventType.ToString() == "EpisodesNotRecognized") unnumbered = progress.Message;
        };
        void Run()
        {
            ended = false;
            unreachable = null;
            unnumbered = null;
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
        Check(Query("SELECT Title FROM tvshow WHERE idSource=90003").Length == 1, "recycle bins are not added as tv shows");
        File.Delete(first);
        string third = Path.Combine(showFolder, "Fixture S01E03.mkv");
        File.WriteAllBytes(third, new byte[0]);
        Run();
        Check(Movies().SequenceEqual(moviePaths), "repeat movie scan unchanged");
        Check(Episodes().SequenceEqual(new[] { first, second, third }), "known and missing episodes preserved; new episode added");
        Check(unreachable == null, "no warning when every folder can be read");

        // The network folder disappears: nothing changes, the user is told, and files added meanwhile are found afterwards.
        settings.TVGeneralIgnoreLastScan = false;
        Run();
        string lastScan = Query("SELECT strLastScan FROM tvshowsource WHERE idSource=90003")[0];
        string season = Directory.CreateDirectory(Path.Combine(showFolder, "Season 2")).FullName;
        string late = Path.Combine(season, "Fixture S02E01.mkv");
        File.WriteAllBytes(late, new byte[0]);
        Thread.Sleep(1100);
        Directory.Move(tv, tv + "-offline"); Directory.Move(single, single + "-offline");
        Run();
        Check(Movies().SequenceEqual(moviePaths) && Episodes().SequenceEqual(new[] { first, second, third }), "offline folders keep their entries");
        Check(Query("SELECT strLastScan FROM tvshowsource WHERE idSource=90003")[0] == lastScan, "an offline folder is not recorded as scanned");
        Check(unreachable != null && unreachable.Contains(tv) && unreachable.Contains(single), "offline folders are reported");
        Directory.Move(tv + "-offline", tv); Directory.Move(single + "-offline", single);
        Run();
        Check(Episodes().SequenceEqual(new[] { first, second, third, late }.OrderBy(p => p, StringComparer.Ordinal)), "episodes added before the outage are found afterwards");

        // One unreadable show does not discard the rest of the update.
        settings.TVGeneralIgnoreLastScan = true;
        string denied = Directory.CreateDirectory(Path.Combine(tv, "Another Show")).FullName;
        string deniedFile = Path.Combine(denied, "Another S01E01.mkv");
        File.WriteAllBytes(deniedFile, new byte[0]);
        string zebra = Path.Combine(Directory.CreateDirectory(Path.Combine(tv, "Zebra Show")).FullName, "Zebra S01E01.mkv");
        File.WriteAllBytes(zebra, new byte[0]);
        var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User,
            System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
        var access = Directory.GetAccessControl(denied);
        access.AddAccessRule(rule);
        Directory.SetAccessControl(denied, access);
        try
        {
            Run();
            Check(Episodes().Contains(zebra) && !Episodes().Contains(deniedFile), "other shows are saved when one cannot be read");
            Check(unreachable != null && unreachable.Contains(denied), "the unreadable show is reported");
        }
        finally { access.RemoveAccessRule(rule); Directory.SetAccessControl(denied, access); }
        Run();
        Check(Episodes().Contains(deniedFile) && unreachable == null, "the show is added once it can be read");
        Check(unnumbered == null, "no message about file names when all episodes have a number");

        // Files without a season and episode number are not added, and the user is told once.
        string special = Directory.CreateDirectory(Path.Combine(tv, "Unnumbered Show")).FullName;
        foreach (string name in new[] { "Pilot.mkv", "The End.mkv" }) File.WriteAllBytes(Path.Combine(special, name), new byte[0]);
        Run();
        Check(unnumbered == special + " (2)", "files without a number are reported: " + unnumbered);
        Check(!Episodes().Any(p => p.StartsWith(special)), "files without a number are not added");
        Run();
        Check(unnumbered == null, "the same files are reported only once");
        File.WriteAllBytes(Path.Combine(special, "Reunion.mkv"), new byte[0]);
        Run();
        Check(unnumbered == special + " (1)", "a new file without a number is reported: " + unnumbered);
        Check(Query("PRAGMA integrity_check").SequenceEqual(new[] { "ok" }), "isolated database integrity");
        Console.WriteLine("Offline and unreadable folders verified; integrity ok.");
    }
}
