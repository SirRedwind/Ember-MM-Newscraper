using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;

// The movie sets are compared with the collections of TMDB, nothing changes without the user, and only what was ticked is changed.
static class MovieCollectionsFixture
{
    static int checks, failed;
    static string folder, setFolder;
    static readonly Dictionary<string, long> ids = new Dictionary<string, long>();

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
        catch (Exception ex) { Console.WriteLine("FAILED unexpected " + ex.GetType().Name + ": " + ex.Message); return false; }
    }

    // stands for TMDB
    sealed class Provider : Interfaces.MovieCollectionLookup
    {
        public readonly Dictionary<string, MovieCollections.Collection> Known = new Dictionary<string, MovieCollections.Collection>();
        public readonly HashSet<string> Broken = new HashSet<string>();
        public bool Offline; public int Requests; public string Language; public Action OnRequest;
        public MovieCollections.Answer GetMovieCollection(string id, string language, Func<bool> cancellationPending)
        {
            Interlocked.Increment(ref Requests); Language = language; OnRequest?.Invoke();
            if (cancellationPending()) throw new OperationCanceledException();
            if (id == "9999") throw new InvalidOperationException("test");
            MovieCollections.Collection found; Known.TryGetValue(id, out found);
            return new MovieCollections.Answer { Failed = Offline || Broken.Contains(id), Collection = Offline ? null : found };
        }
    }

    static readonly Provider tmdb = new Provider();

    static void Execute(string sql) { using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn)) command.ExecuteNonQuery(); }

    static string Text(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn))
        using (var reader = command.ExecuteReader())
        {
            var rows = new List<string>();
            while (reader.Read()) rows.Add(string.Join(":", Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader[i], System.Globalization.CultureInfo.InvariantCulture))));
            return string.Join("|", rows);
        }
    }

    static string SetsOf(string movie) { return Text("SELECT s.Title FROM setlinkmovie l JOIN sets s ON s.idSet=l.idSet WHERE l.idMovie=" + ids[movie] + " ORDER BY s.Title"); }
    static string Nfo(string movie) { return Path.Combine(folder, movie + ".nfo"); }
    static string Everything() { return string.Join("#", new[] { "sets", "setlinkmovie", "movie", "uniqueid" }.Select(t => Text("SELECT * FROM " + t))) + string.Join("#", Directory.GetFiles(folder).OrderBy(f => f).Select(f => f + File.ReadAllText(f))); }

    static void Add(string title, int tmdbId, string set, int collection = 0, string collectionName = null, string imdb = null, bool locked = false, string language = "en-US")
    {
        string file = Path.Combine(folder, title + ".mkv");
        File.WriteAllText(file, "video");
        var movie = new Movie { Title = title, Year = "2000", Plot = "Plot of " + title };
        if (tmdbId > 0) movie.UniqueIDs.TMDbId = tmdbId;
        if (imdb != null) movie.UniqueIDs.IMDbId = imdb;
        if (set != null) movie.Sets.Add(new MoviesetDetails { Title = set });
        var element = new Database.DBElement(Enums.ContentType.Movie) { Filename = file, IsLock = locked, IsSingle = false, Language = language, Movie = movie, Source = Master.DB.Load_Source_Movie(1) };
        ids[title] = Master.DB.Save_Movie(element, false, true, false, false, false).ID;
        if (collection > 0) tmdb.Known[tmdbId > 0 ? tmdbId.ToString() : imdb] = new MovieCollections.Collection { ID = collection, Name = collectionName };
    }

    static MovieCollections.Comparison Compare()
    {
        var library = Master.DB.MovieCollections_Load();
        return MovieCollections.Compare(library, MovieCollections.LookUp(library, tmdb, null, CancellationToken.None));
    }

    static string Describe(MovieCollections.Item item)
    {
        return item.Kind + " " + (item.Movie == null ? item.MovieCount.ToString() : item.Movie.Title) + " [" + (item.CurrentSet == null ? "" : item.CurrentSet.Title) + " > " + item.TargetTitle + "]" +
            (item.TargetSet == null ? " new" : "") + (item.HasTwin ? " twin" : "") + (item.IsRecommended ? " *" : "");
    }

    static void Expect(MovieCollections.Comparison comparison, string test, params string[] expected)
    {
        var found = comparison.Items.Select(Describe).OrderBy(f => f, StringComparer.Ordinal).ToList();
        foreach (string missing in expected.Except(found)) Check(false, test + " misses: " + missing);
        foreach (string extra in found.Except(expected)) Check(false, test + " has too much: " + extra);
        Check(found.Count == expected.Length, test + " " + found.Count);
    }

    static void Library()
    {
        Execute("INSERT INTO moviesource (idSource, strName, strPath, bRecursive, bFoldername, bSingle, strLastScan) VALUES (1,'m','" + folder + "',1,0,0,'')");
        // complete but for one movie, which TMDB knows by its IMDb ID only
        Add("Alien", 1, "Alien Collection", 100, "Alien Collection");
        Add("Aliens", 0, null, 100, "Alien Collection", "tt0000002", true);
        // a new collection of two, one has extras with the same ID
        Add("Shrek", 3, null, 200, "Shrek Collection");
        Add("Shrek 2", 4, null, 200, "Shrek Collection");
        Add("Shrek 2 Extras", 4, null);
        // another name, one movie is missing and one is not in a collection of TMDB
        Add("Dr. No", 5, "James Bond", 300, "James Bond & Co. Collection");
        Add("Goldfinger", 6, "James Bond", 300, "James Bond & Co. Collection", null, true);
        Add("Never Say Never Again", 7, "James Bond");
        Add("Skyfall", 8, null, 300, "James Bond & Co. Collection");
        // the user has put two collections into one set
        Add("Pikachu 1", 9, "Pokemon", 400, "Pokemon Old");
        Add("Pikachu 2", 10, "Pokemon", 400, "Pokemon Old");
        Add("Detective", 11, "Pokemon", 401, "Pokemon New");
        Add("Pikachu 3", 12, null, 400, "Pokemon Old");
        // the only one of its collection
        Add("Lonely", 13, null, 500, "Lonely Collection");
        Add("Alone", 14, "Own Set");
        // a set with its ID can have its own name
        Add("Hulk", 15, "Green Man", 600, "Hulk Collection");
        Execute("UPDATE sets SET TMDBColID='600' WHERE Title='Green Man'");
        // the same collection in two sets
        Add("Rocky", 16, "Rocky A", 700, "Rocky Collection");
        Add("Rocky II", 17, "Rocky A", 700, "Rocky Collection");
        Add("Rocky III", 18, "Rocky B", 700, "Rocky Collection");
        Add("No ID", 0, null, 0, null, null, false, "es-ES");
        Add("Broken", 19, null); tmdb.Broken.Add("19");
        Add("Crash", 9999, null);
        Check(Text("SELECT TMDBColID FROM sets WHERE Title='Alien Collection'") == "", "a set without its ID");
    }

    static MovieCollections.Item Find(MovieCollections.Comparison comparison, string movie) { return comparison.Items.Single(i => i.Movie != null && i.Movie.Title == movie); }

    static void Comparing()
    {
        string before = Everything();
        var comparison = Compare();
        Check(before == Everything(), "comparing changes nothing");
        Check(tmdb.Language == "en-US", "the language of most movies is used: " + tmdb.Language);
        Check(tmdb.Requests == 20, "each ID is asked once: " + tmdb.Requests);
        Check(comparison.Failed == 2 && comparison.WithoutID == 1, "movies without an answer or ID: " + comparison.Failed + " " + comparison.WithoutID);
        Expect(comparison, "first run",
            "Missing Aliens [ > Alien Collection] *",
            "Missing Shrek [ > Shrek Collection] new *", "Missing Shrek 2 [ > Shrek Collection] new twin", "Missing Shrek 2 Extras [ > Shrek Collection] new twin",
            "Renamed 3 [James Bond > James Bond & Co. Collection] *", "Missing Skyfall [ > James Bond & Co. Collection] *".Replace("James Bond & Co. Collection", "James Bond"),
            "Moved Pikachu 1 [Pokemon > Pokemon Old] new", "Moved Pikachu 2 [Pokemon > Pokemon Old] new", "Moved Detective [Pokemon > Pokemon New] new", "Missing Pikachu 3 [ > Pokemon] *",
            "Single Lonely [ > Lonely Collection] new", "Renamed 1 [Green Man > Hulk Collection]",
            "Renamed 2 [Rocky A > Rocky Collection] *", "Moved Rocky III [Rocky B > Rocky A]");
        Check(comparison.MissingSetIDs.Count == 1 && comparison.MissingSetIDs.Values.Single() == 100, "the set that does not know its ID");

        tmdb.Offline = true; tmdb.Requests = 0;
        Check(Throws<IOException>(() => Compare()) && tmdb.Requests <= 16, "without TMDB it ends soon: " + tmdb.Requests);
        tmdb.Offline = false;
        var stop = new CancellationTokenSource(); tmdb.OnRequest = stop.Cancel;
        Check(Throws<OperationCanceledException>(() => MovieCollections.LookUp(Master.DB.MovieCollections_Load(), tmdb, null, stop.Token)), "cancelling ends the lookup");
        tmdb.OnRequest = null;
    }

    static void Applying()
    {
        string poster = Path.Combine(setFolder, "James Bond", "poster.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(poster));
        using (var image = new System.Drawing.Bitmap(20, 30)) image.Save(poster, System.Drawing.Imaging.ImageFormat.Jpeg);
        long bond = long.Parse(Text("SELECT idSet FROM sets WHERE Title='James Bond'"));
        Execute("INSERT INTO art (media_id, media_type, type, url) VALUES (" + bond + ",'set','poster','" + poster + "')");
        File.WriteAllText(Nfo("Aliens"), File.ReadAllText(Nfo("Aliens")).Replace("</movie>", "  <shelf>Attic</shelf>\r\n</movie>"));

        var comparison = Compare();
        string before = Everything();
        string backups = Path.Combine(Master.SettingsPath, "Backups");
        if (Directory.Exists(backups)) Directory.Delete(backups, true);
        File.WriteAllText(backups, "");
        Check(Throws<DatabaseBackupException>(() => Master.DB.MovieCollections_Apply(comparison, comparison.Items, null, () => false)) && before == Everything(), "without a backup nothing is done");
        File.Delete(backups);
        var canceled = Master.DB.MovieCollections_Apply(comparison, comparison.Items, null, () => true);
        Check(canceled.Checked == 0 && canceled.Total == 17 && canceled.Added + canceled.Renamed + canceled.Moved == 0, "canceled at once: " + canceled.Total);
        Check(Directory.GetFiles(backups, "*_BeforeCollections.emm").Length == 1, "a backup is made first");

        // two movies cannot be changed
        File.Move(Path.Combine(folder, "Skyfall.mkv"), Path.Combine(folder, "Skyfall.away"));
        File.SetAttributes(Nfo("Pikachu 3"), FileAttributes.ReadOnly);
        var progress = new List<int>();
        var result = Master.DB.MovieCollections_Apply(comparison, comparison.Items.Where(i => i.IsRecommended).ToList(), (done, name) => progress.Add(done), () => false);
        Check(result.Total == 9 && result.Checked == 9 && result.Added == 3 && result.Renamed == 2 && result.Moved == 0 && result.NewSets.Count == 1,
            string.Format("counts {0} {1} {2} {3} {4} {5}", result.Total, result.Checked, result.Added, result.Renamed, result.Moved, result.NewSets.Count));
        Check(string.Join(",", result.Failed.OrderBy(f => f)) == "Pikachu 3 (2000),Skyfall (2000)", "failures are named: " + string.Join(",", result.Failed));
        Check(progress.SequenceEqual(progress.OrderBy(p => p)) && progress.All(p => p < 9), "progress " + string.Join(",", progress));
        File.SetAttributes(Nfo("Pikachu 3"), FileAttributes.Normal);
        File.Move(Path.Combine(folder, "Skyfall.away"), Path.Combine(folder, "Skyfall.mkv"));

        Check(SetsOf("Aliens") == "Alien Collection" && Text("SELECT CAST(Lock AS integer), CAST(HasSet AS integer), TMDBColID FROM movie WHERE idMovie=" + ids["Aliens"]) == "1:1:100", "a locked movie gets its set and stays locked");
        string nfo = File.ReadAllText(Nfo("Aliens"));
        Check(nfo.Contains("<set>Alien Collection</set>") && nfo.Contains("<shelf>Attic</shelf>") && nfo.Contains("Plot of Aliens") && nfo.Contains("tt0000002"), "its NFO: " + nfo);
        Check(Text("SELECT TMDBColID FROM sets WHERE Title='Alien Collection'") == "100" && Text("SELECT value FROM uniqueid u JOIN sets s ON s.idSet=u.media_id WHERE media_type='set' AND u.type='tmdb' AND s.Title='Alien Collection'") == "100", "the set knows its ID now");
        Check(SetsOf("Shrek") == "Shrek Collection" && SetsOf("Shrek 2") == "" && Text("SELECT TMDBColID, Language FROM sets WHERE idSet=" + result.NewSets.Single()) == "200:en-US", "a new set with ID and language");
        Check(Text("SELECT Title, TMDBColID FROM sets WHERE idSet=" + bond) == "James Bond & Co. Collection:300", "the set has the new name");
        Check(new[] { "Dr. No", "Goldfinger", "Never Say Never Again" }.All(m => SetsOf(m) == "James Bond & Co. Collection" && File.ReadAllText(Nfo(m)).Contains("<set>James Bond &amp; Co. Collection</set>")), "all its movies are in it, also in the NFO");
        string newPoster = Path.Combine(setFolder, "James Bond & Co. Collection", "poster.jpg");
        Check(File.Exists(newPoster) && !File.Exists(poster) && Text("SELECT url FROM art WHERE media_type='set' AND media_id=" + bond) == newPoster, "the image has the new name too");
        Check(SetsOf("Pikachu 3") == "Pokemon" && SetsOf("Pikachu 1") == "Pokemon" && SetsOf("Hulk") == "Green Man" && SetsOf("Lonely") == "" && SetsOf("Alone") == "Own Set", "what is not ticked stays");

        // the next run finds only what is left
        comparison = Compare();
        Check(comparison.Items.Count(i => i.IsRecommended) == 1 && Find(comparison, "Skyfall").IsRecommended && Find(comparison, "Skyfall").TargetTitle == "James Bond & Co. Collection", "the movie that failed is offered again");
        Check(Find(comparison, "Rocky III").TargetTitle == "Rocky Collection" && Find(comparison, "Shrek 2").TargetSet != null, "existing sets are used");

        // everything: the divided set, the second Rocky set, the own name and the lonely movie
        result = Master.DB.MovieCollections_Apply(comparison, comparison.Items, null, () => false);
        Check(result.Failed.Count == 0 && result.Moved == 5 && result.Renamed == 1 && result.Added == 4 && result.NewSets.Count == 3, string.Format("everything {0} {1} {2} {3} {4}", result.Failed.Count, result.Moved, result.Renamed, result.Added, result.NewSets.Count));
        Check(SetsOf("Pikachu 1") == "Pokemon Old" && SetsOf("Pikachu 3") == "Pokemon Old" && SetsOf("Detective") == "Pokemon New" && SetsOf("Rocky III") == "Rocky Collection" && SetsOf("Hulk") == "Hulk Collection", "moved movies are only in the new set: " + SetsOf("Pikachu 1"));
        Check(File.ReadAllText(Nfo("Detective")).Contains("<set>Pokemon New</set>") && !File.ReadAllText(Nfo("Detective")).Contains("<set>Pokemon</set>"), "NFO of a moved movie");
        Check(Compare().Items.Count == 0, "a last run has nothing to do: " + string.Join(",", Compare().Items.Select(Describe)));
    }

    // a movie of a divided set and a missing movie of the same collection go to the same new set
    static void Divided()
    {
        Add("Bat 1", 31, "Heroes", 800, "Bat Collection"); Add("Bat 2", 32, null, 800, "Bat Collection"); Add("Ant 1", 33, "Heroes", 801, "Ant Collection");
        var comparison = Compare();
        Check(Find(comparison, "Bat 2").TargetTitle == "Heroes" && Find(comparison, "Bat 2").IsLargerSet, "the set where the others are");
        Master.DB.MovieCollections_Apply(comparison, comparison.Items, null, () => false);
        Check(SetsOf("Bat 1") == "Bat Collection" && SetsOf("Bat 2") == "Bat Collection" && Text("SELECT COUNT(*) FROM sets WHERE Title='Bat Collection'") == "1", "both are in one new set: " + SetsOf("Bat 2"));
    }

    static void Window()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe")).GetTypes().Single(t => t.Name == "dlgMovieCollections");
        var comparison = new MovieCollections.Comparison { WithoutID = 3, Failed = 1 };
        var set = new MovieCollections.MovieSet { ID = 1, Title = "James Bond" };
        for (int i = 0; i < 12; i++)
            comparison.Items.Add(new MovieCollections.Item { Kind = (MovieCollections.Kind)(i % 4), Collection = new MovieCollections.Collection { ID = i, Name = "Collection " + i }, HasTwin = i == 4, IsRecommended = i % 4 < 2 && i != 4,
                Movie = i % 4 == 1 ? null : new MovieCollections.Movie { ID = i, Title = "Movie " + i, Year = "2001" }, CurrentSet = i % 4 == 1 || i % 4 == 2 ? set : null, TargetSet = i % 4 == 1 ? set : null, MovieCount = 5 });
        foreach (bool agree in new[] { true, false })
            using (var window = (Form)Activator.CreateInstance(type))
            {
                Func<string, object> field = name => type.GetFields(hidden).Single(f => f.Name.TrimStart('_') == name).GetValue(window);
                var shown = typeof(Form).GetField("EVENT_SHOWN", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                var events = (System.ComponentModel.EventHandlerList)typeof(System.ComponentModel.Component).GetProperty("Events", hidden).GetValue(window);
                events.RemoveHandler(shown, events[shown]);
                window.StartPosition = FormStartPosition.Manual; window.Location = new System.Drawing.Point(-5000, -5000);
                window.Show();
                type.GetMethod("Fill", hidden).Invoke(window, new object[] { comparison });
                Application.DoEvents();
                var list = (ListView)field("lvItems"); var button = (Button)field("btnUpdate");
                Check(list.Items.Count == 12 && list.CheckedItems.Count == 5 && button.Enabled, "the usual changes are ticked: " + list.CheckedItems.Count);
                Check(((Label)field("lblCount")).Text == "5 of 12 lines are ticked", ((Label)field("lblCount")).Text);
                if (agree) using (var image = new System.Drawing.Bitmap(window.Width, window.Height)) { window.DrawToBitmap(image, new System.Drawing.Rectangle(System.Drawing.Point.Empty, window.Size)); image.Save("collections.png"); }
                foreach (ListViewItem item in list.Items) item.Checked = item.Index == 0;
                Check(((Label)field("lblCount")).Text == "1 of 12 lines are ticked", "the count follows the boxes");
                if (agree) button.PerformClick(); else window.Close();
                var chosen = (List<MovieCollections.Item>)type.GetProperty("ChosenItems").GetValue(window);
                Check(agree ? chosen.Count == 1 : chosen == null, "only the ticked lines, and only if the user wants it");
            }
        using (var window = (Form)Activator.CreateInstance(type))
        {
            type.GetMethod("Fill", hidden).Invoke(window, new object[] { new MovieCollections.Comparison() });
            Check(!((Button)type.GetFields(hidden).Single(f => f.Name.TrimStart('_') == "btnUpdate").GetValue(window)).Enabled, "nothing to change");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        folder = Directory.CreateDirectory("films").FullName; setFolder = Directory.CreateDirectory("setimages").FullName;
        Master.eSettings = new Settings { MovieUseFrodo = true, MovieNFOFrodo = true, MovieSetUseMatrix = true, MovieSetPosterMatrix = true, MovieSetPathMatrix = setFolder };
        AdvancedSettings.Start();
        try
        {
            Check(Master.DB.Connect_MyVideos(), "new database");
            Library();
            Comparing();
            Applying();
            Divided();
            Window();
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("Passed {0} movie collection checks, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
