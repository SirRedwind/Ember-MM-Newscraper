using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;

static class LibraryScan
{
    static int checks, failures;
    static void Expect(bool condition, string label)
    {
        checks++;
        if (!condition) { failures++; Console.WriteLine("FAILED " + label); }
    }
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
            VerifyLongPaths(root);
            VerifyPersistence(root);
            Console.WriteLine("Passed {0} scan assertions.", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }

    // This program does not ask Windows for long paths, so they stay blocked here. Ember itself asks for them in its manifest.
    static void VerifyLongPaths(string root)
    {
        var type = typeof(LongPaths);
        var allowed = type.GetField("_allowed", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Func<string, string> tool = path => (string)type.GetMethod("ForTool", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, new object[] { path });
        string name = new string('n', 300);
        Check(tool(@"G:\a.mkv") == @"G:\a.mkv" && tool(@"G:\" + name) == @"\\?\G:\" + name && tool(@"\\nas\" + name) == @"\\?\UNC\nas\" + name, "notation for MediaInfo");
        allowed.SetValue(null, true);
        Check(!LongPaths.IsBlocked(name, false), "nothing is blocked if Windows allows it");
        allowed.SetValue(null, false);
        Check(LongPaths.IsBlocked(name, false) && !LongPaths.IsBlocked(new string('n', 259), false) && LongPaths.IsBlocked(new string('n', 248), true) && !LongPaths.IsBlocked(new string('n', 247), true), "limits of files and folders");

        string folder = Path.Combine(root, "long", new string('m', 240 - root.Length - 6));
        Directory.CreateDirectory(folder);
        string video = Path.Combine(folder, "A very long name of a movie.mkv"), shortVideo = Path.Combine(folder, "S.mkv");
        foreach (string path in new[] { video, Path.ChangeExtension(video, ".nfo"), shortVideo })
            using (var handle = CreateFile(@"\\?\" + path, 0x40000000, 0, IntPtr.Zero, 2, 0, IntPtr.Zero)) Check(!handle.IsInvalid, "test file");
        var scanner = new Scanner();
        var show = new Database.DBElement(Enums.ContentType.TVShow);
        scanner.ScanForFiles_TV(ref show, folder); scanner.ScanForFiles_TV(ref show, folder);
        var reported = (System.Collections.Generic.List<string>)typeof(Scanner).GetField("_tooLongPaths", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(scanner);
        Check(show.Episodes.All(e => e.Filename == shortVideo) && show.Episodes.Count == 2, "a video with a short path beside it is added");
        Check(reported.SequenceEqual(new[] { video }), "the long one is reported once, its NFO file is not: " + string.Join("|", reported));
        Check(!scanner.IsValidDir(new DirectoryInfo(Path.Combine(folder, "folder with a name")), false) && reported.Count == 2, "a folder that is too long is reported");
        allowed.SetValue(null, null);
    }

    [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);

    // The date added and the watched state belong to the file, a corrected match must not lose them.
    static void VerifyRematch()
    {
        var fields = new Structures.ScrapeOptions { bMainTitle = true };
        string file = System.IO.Path.GetFullPath("Right Film (2022).mkv");
        System.IO.File.WriteAllText(file, "x");
        var source = new Database.DBSource { Path = System.IO.Path.GetDirectoryName(file) };
        var element = new Database.DBElement(Enums.ContentType.Movie) { IsOnline = true, Filename = file, Source = source, Movie = new Movie { Title = "Wrong Film", Plot = "Wrong", DateAdded = "2018-10-06 15:55:54", PlayCount = 2, LastPlayed = "2020-01-02 03:04:05" } };
        element.Movie.UniqueIDs.IMDbId = "tt0000001";
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true, DoSearch = true };
        new ModulesManager().ScrapeData_MovieWithOutcome(ref element, ref modifiers, Enums.ScrapeType.SingleAuto, fields, false, true, null);
        Expect(((element.Movie.Title + element.Movie.Plot + element.Movie.UniqueIDs.IMDbId).Contains("Wrong") || element.Movie.UniqueIDs.IMDbIdSpecified) == false, "a new match drops the wrong details");
        Expect((element.Movie.DateAdded + "|" + element.Movie.PlayCount + "|" + element.Movie.LastPlayed) == "2018-10-06 15:55:54|2|2020-01-02 03:04:05", "a new match keeps the date added and the watched state");

        var show = new Database.DBElement(Enums.ContentType.TVShow) { IsOnline = true, ShowPath = System.IO.Path.GetDirectoryName(file), Source = source, TVShow = new TVShow { Title = "Wrong Show" } };
        show.Episodes.Add(new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = file, TVEpisode = new EpisodeDetails { Title = "Wrong", Season = 1, Episode = 3, DateAdded = "2018-10-06 15:55:54", Playcount = 1, LastPlayed = "2020-01-02 03:04:05" } });
        modifiers = new Structures.ScrapeModifiers { MainNFO = true, withEpisodes = true, DoSearch = true };
        new ModulesManager().ScrapeData_TVShowWithOutcome(ref show, ref modifiers, Enums.ScrapeType.SingleAuto, fields, false, null);
        var episode = show.Episodes.Single().TVEpisode;
        Expect((episode.Title + "|" + episode.Season + "|" + episode.Episode + "|" + episode.DateAdded + "|" + episode.Playcount + "|" + episode.LastPlayed) == "|1|3|2018-10-06 15:55:54|1|2020-01-02 03:04:05", "a new show match keeps the date added and the watched state");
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
        Action<int, string> movie = (id, path) => Execute("INSERT OR REPLACE INTO movie(idMovie,idSource,MoviePath,Type,Title,Mark,Lock,OutOfTolerance,MarkCustom1,MarkCustom2,MarkCustom3,MarkCustom4) VALUES(" + id + ",90001,?,1,'Fixture',0,0,0,0,0,0,0)", path);
        movie(26197, known);
        movie(26198, missing);
        // As in Ember, all messages of a scan arrive on this thread. Otherwise the ones that follow ScannerEnded can come too late.
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var scan = new Scanner();
        bool ended = false;
        string unreachable = null, unnumbered = null, gone = null;
        List<Database.MissingFile> goneFiles = null;
        scan.ProgressUpdate += progress =>
        {
            if (progress.EventType == Enums.ScannerEventType.ScannerEnded) ended = true;
            if (progress.EventType.ToString() == "FoldersUnreachable") unreachable = progress.Message;
            if (progress.EventType.ToString() == "EpisodesNotRecognized") unnumbered = progress.Message;
            if (progress.EventType == Enums.ScannerEventType.FilesMissing) { gone = progress.Message; goneFiles = progress.MissingFiles; }
        };
        void Run()
        {
            ended = false;
            unreachable = null;
            unnumbered = null;
            gone = null;
            scan.Start(new Structures.ScanOrClean { Movies = true, TV = true }, new List<long> { 90001, 90002, 90003 }, "");
            var timer = Stopwatch.StartNew();
            while (!ended)
            {
                Application.DoEvents();
                Thread.Sleep(10);
                if (timer.ElapsedMilliseconds > 120000) throw new TimeoutException("isolated scanner completion");
            }
        }
        // One folder of a source that can be reached cannot be read: its movies and episodes stay, it is reported, and its new files are found later.
        void VerifyUnreadable()
        {
            string LastScan() => Query("SELECT strLastScan FROM moviesource WHERE idSource=90001")[0];
            string closed = Directory.CreateDirectory(Path.Combine(single, "Closed")).FullName;
            string closedMovie = Path.Combine(closed, "Closed.mkv");
            File.WriteAllBytes(closedMovie, new byte[0]);
            string closedEpisode = Path.Combine(Directory.CreateDirectory(Path.Combine(tv, "Closed Show")).FullName, "Closed S01E01.mkv");
            File.WriteAllBytes(closedEpisode, new byte[0]);
            string deletedMovie = Path.Combine(Directory.CreateDirectory(Path.Combine(single, "Deleted")).FullName, "Deleted.mkv");
            File.WriteAllBytes(deletedMovie, new byte[0]);
            Run();
            Check(Movies().Contains(closedMovie) && Movies().Contains(deletedMovie) && Episodes().Contains(closedEpisode) && unreachable == null, "entries before the folder is closed");
            string before = LastScan();
            string newFolder = Directory.CreateDirectory(Path.Combine(single, "Not Yet")).FullName;
            string newMovie = Path.Combine(newFolder, "Not Yet.mkv");
            File.WriteAllBytes(newMovie, new byte[0]);
            Thread.Sleep(1100);
            File.Delete(deletedMovie);
            var undo = new List<Action>();
            void Deny(string path, System.Security.AccessControl.FileSystemRights rights)
            {
                var denial = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User, rights, System.Security.AccessControl.AccessControlType.Deny);
                bool folder = Directory.Exists(path);
                var security = folder ? (System.Security.AccessControl.FileSystemSecurity)Directory.GetAccessControl(path) : File.GetAccessControl(path);
                Action save = () => { if (folder) Directory.SetAccessControl(path, (System.Security.AccessControl.DirectorySecurity)security); else File.SetAccessControl(path, (System.Security.AccessControl.FileSecurity)security); };
                security.AddAccessRule(denial); save();
                undo.Insert(0, () => { security.RemoveAccessRule(denial); save(); });
            }
            try
            {
                foreach (string file in new[] { closedMovie, closedEpisode }) Deny(file, System.Security.AccessControl.FileSystemRights.ReadAttributes);
                foreach (string folder in new[] { closed, Path.GetDirectoryName(closedEpisode), newFolder }) Deny(folder, System.Security.AccessControl.FileSystemRights.ListDirectory);
                Check(!File.Exists(closedMovie) && !File.Exists(closedEpisode), "Windows says that the closed files do not exist");
                Run();
                Expect(unreachable != null && unreachable.Contains(closed) && unreachable.Contains(newFolder), "closed movie folders are reported: " + unreachable);
                Expect(LastScan() == before, "a source with a closed folder is not recorded as scanned");
                Expect(gone != null && gone.Contains(deletedMovie) && !gone.Contains("Closed"), "the user is not asked to remove what cannot be read: " + gone);
                var unread = Master.DB.Clean(true, false, true, new List<long> { 90001, 90003 });
                Expect(Movies().Contains(closedMovie) && Episodes().Contains(closedEpisode), "cleaning keeps what cannot be read");
                Expect(!Movies().Contains(deletedMovie), "cleaning removes what is really gone");
                Expect(unread.Contains(closed) && unread.Contains(Path.GetDirectoryName(closedEpisode)) && unread.Count == 2, "cleaning names the closed folders: " + string.Join("|", unread));
            }
            finally { undo.ForEach(a => a()); }
            Run();
            Expect(Movies().Contains(newMovie) && LastScan() != before && unreachable == null, "the new movie is found once its folder can be read");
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

        // Entries without a file: the user is asked, only those entries go, and nothing of a folder that cannot be reached.
        Directory.Move(single, single + "-offline");
        Run();
        Check(gone == first, "nothing is said about the movies of an offline folder: " + gone);
        Directory.Move(single + "-offline", single);
        string moved = Path.Combine(Path.GetDirectoryName(zebra), "Zebra S01E02.mkv");
        File.Move(zebra, moved); File.Delete(late);
        Run();
        Check(gone != null && gone.Split(new[] { Environment.NewLine }, StringSplitOptions.None).OrderBy(p => p).SequenceEqual(new[] { missing, first, late, zebra }.OrderBy(p => p)), "movies and episodes without a file are named: " + gone);
        File.WriteAllBytes(late, new byte[0]);
        Master.DB.Delete_MissingFiles(goneFiles);
        Check(!Movies().Contains(missing) && Movies().Contains(known) && Movies().Contains(fresh), "only the movie without a file is removed");
        Check(Episodes().Contains(late) && Episodes().Contains(moved) && Episodes().Contains(second) && !Episodes().Contains(zebra) && !Episodes().Contains(first), "episodes: those whose file is gone, a file that is back stays");
        File.Delete(moved); File.Delete(fresh);
        Run();
        Check(goneFiles.Count == 2 && gone.Contains(moved) && gone.Contains(fresh), "asked about the new ones only: " + gone);
        scan.KeepMissingFiles(goneFiles.Where(f => f.FilePath == fresh));
        Master.DB.Delete_MissingFiles(goneFiles.Where(f => f.FilePath == moved));
        Check(Query("SELECT Title FROM tvshow WHERE TVShowPath='" + Path.GetDirectoryName(moved).Replace("'", "''") + "' OR Title LIKE 'Zebra%'").Length == 0, "a show without any video is removed");
        Run();
        Check(gone == null && Movies().Contains(fresh), "kept entries are not mentioned again: " + gone);
        File.WriteAllBytes(fresh, new byte[0]);
        // A DVD folder does not turn the rest of a source into "one movie per folder".
        string video = Directory.CreateDirectory(Path.Combine(multi, "A Disc", "VIDEO_TS")).FullName;
        foreach (string name in new[] { "VIDEO_TS.IFO", "VIDEO_TS.BUP", "VIDEO_TS.VOB" }) File.WriteAllBytes(Path.Combine(video, name), new byte[0]);
        string both = Directory.CreateDirectory(Path.Combine(multi, "B Double Feature")).FullName;
        foreach (string name in new[] { "One.mkv", "Two.mkv" }) File.WriteAllBytes(Path.Combine(both, name), new byte[0]);
        Run();
        Expect(Movies().Count(p => p.StartsWith(both)) == 2, "both movies in a folder after a DVD folder");
        Expect(Movies().Count(p => p.StartsWith(Path.Combine(multi, "A Disc"))) == 1, "the DVD is one movie");

        // Scanning one show finds the same files as scanning its source.
        string deep = Path.Combine(Directory.CreateDirectory(Path.Combine(season, "Disc 1", "Part 1")).FullName, "Fixture S02E05.mkv");
        File.WriteAllBytes(deep, new byte[0]);
        ended = false;
        scan.Start(new Structures.ScanOrClean { SpecificFolder = true }, new List<long>(), showFolder);
        for (var timer = Stopwatch.StartNew(); !ended && timer.ElapsedMilliseconds < 20000; Thread.Sleep(10)) Application.DoEvents();
        Expect(Episodes().Contains(deep), "a show scan includes folders inside a season folder");

        // A few new movies are named, many are counted at the end of the update.
        settings.GeneralNotificationAddedMovie = true;
        var shown = new List<string>();
        Notifications.ShowNotificationEventHandler note = (timeout, title, message, icon) => { lock (shown) shown.Add(title + ": " + message); };
        Notifications.ShowNotification += note;
        foreach (int count in new[] { 2, 7 })
        {
            shown.Clear();
            string many = Directory.CreateDirectory(Path.Combine(multi, "C Many " + count)).FullName;
            for (int i = 0; i < count; i++) File.WriteAllBytes(Path.Combine(many, "Newcomer " + (char)('A' + i) + ".mkv"), new byte[0]);
            Run();
            Expect(count == 2 ? shown.Count == 2 && shown.All(m => m.Contains("Newcomer")) : shown.Count == 4 && shown[3].EndsWith(": 4 more added"), count + " new movies: " + string.Join("; ", shown));
        }
        Notifications.ShowNotification -= note;
        settings.GeneralNotificationAddedMovie = false;

        // Saving something without the ID of an actor does not clear the ID.
        foreach (string id in new[] { "4711", "" })
            typeof(Database).GetMethod("Add_Actor", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(Master.DB, new object[] { "Fixture Actor", "", "", "", id, true, null });
        Expect(Query("SELECT strTMDB FROM actors WHERE strActor='Fixture Actor'").Single() == "4711", "the ID of an actor is not cleared");

        // Two episodes in one video: removing one keeps the video of the other.
        string Trigger() => Query("SELECT sql FROM sqlite_master WHERE name='delete_episode'")[0];
        string[] shared = null;
        bool Survives()
        {
            shared = Query("SELECT idEpisode FROM episode WHERE idFile<>-1 ORDER BY idEpisode LIMIT 2");
            string file = Query("SELECT idFile FROM episode WHERE idEpisode=" + shared[0])[0];
            Execute("UPDATE episode SET idFile=" + file + " WHERE idEpisode=" + shared[1]);
            Master.DB.Delete_TVEpisode(long.Parse(shared[0]), true, false, false);
            return Query("SELECT 1 FROM files WHERE idFile=" + file).Length == 1;
        }
        Expect(Survives(), "new database: the shared video stays");
        string last = Query("SELECT f.strFilename FROM episode e JOIN files f ON f.idFile=e.idFile WHERE e.idEpisode=" + shared[1]).FirstOrDefault();
        if (last != null)
        {
            Master.DB.Delete_TVEpisode(long.Parse(shared[1]), true, false, false);
            Expect(Query("SELECT 1 FROM files WHERE strFilename='" + last.Replace("'", "''") + "'").Length == 0, "the last episode takes the video entry with it");
        }
        const string guarded = " AND NOT EXISTS (SELECT 1 FROM episode WHERE idFile=old.idFile)";
        string original = Trigger().Replace(guarded, "");
        void Reopen(string trigger)
        {
            Execute("DROP TRIGGER delete_episode"); Execute(trigger);
            Master.DB.Close_MyVideos(); Master.DB.Connect_MyVideos();
        }
        Reopen(original);
        Expect(Trigger().Contains(guarded) && Survives(), "an existing database is repaired when it is opened");
        string custom = original.Replace("DELETE FROM art ", "DELETE  FROM art ").Replace("DELETE FROM TVSubs WHERE TVEpID=old.idEpisode;", "");
        Reopen(custom);
        Expect(Trigger() == custom, "a changed rule is left alone");
        Reopen(original);

        // The whole video goes: every episode in it is handled.
        shared = Query("SELECT idEpisode FROM episode WHERE idFile<>-1 ORDER BY idEpisode LIMIT 2");
        Execute("UPDATE episode SET idFile=(SELECT idFile FROM episode WHERE idEpisode=" + shared[0] + ") WHERE idEpisode=" + shared[1]);
        string path = Query("SELECT f.strFilename FROM episode e JOIN files f ON f.idFile=e.idFile WHERE e.idEpisode=" + shared[0])[0];
        Master.DB.Delete_TVEpisode(path, false, false);
        Expect(Query("SELECT idFile FROM episode WHERE idEpisode IN(" + string.Join(",", shared) + ")").SequenceEqual(new[] { "-1", "-1" }), "a removed video marks all its episodes as missing");
        Expect(Query("SELECT 1 FROM files WHERE strFilename='" + path.Replace("'", "''") + "'").Length == 0, "and has no entry left");
        Expect(Query("SELECT 1 FROM episode WHERE idFile<>-1 AND idFile NOT IN(SELECT idFile FROM files)").Length == 0, "no episode without its video");
        VerifyUnreadable();
        VerifyRematch();
        if (failures > 0) throw new Exception(failures + " failed");
        Check(Query("PRAGMA integrity_check").SequenceEqual(new[] { "ok" }), "isolated database integrity");
        Console.WriteLine("Offline and unreadable folders verified; integrity ok.");
    }
}
