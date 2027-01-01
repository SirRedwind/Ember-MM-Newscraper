using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading;
using EmberAPI;
using EmberAPI.MediaContainers;

// Changes that mean nothing outside Ember must not be sent to Kodi or Trakt, and names without text must not be kept.
static class EmberOnlyChanges
{
    static readonly DateTime Old = new DateTime(2001, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    // Stands for the Kodi interface: it notes everything it is told to send.
    class Recorder : Interfaces.GenericModule
    {
        public readonly List<string> Sent = new List<string>();
        public event Interfaces.GenericModule.GenericEventEventHandler GenericEvent { add { } remove { } }
        public event Interfaces.GenericModule.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.GenericModule.ModuleSetupChangedEventHandler ModuleSetupChanged { add { } remove { } }
        public event Interfaces.GenericModule.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public bool Enabled { get => true; set { } }
        public bool IsBusy => false;
        public string ModuleName => "Recorder";
        public string ModuleVersion => "1";
        public List<Enums.ModuleEventType> ModuleType { get; } = Enum.GetValues(typeof(Enums.ModuleEventType)).Cast<Enums.ModuleEventType>().Where(t => t.ToString().StartsWith("Sync_")).ToList();
        public void Init(string assembly, string executable) { }
        public Containers.SettingsPanel InjectSetup() => null;
        public Interfaces.ModuleResult RunGeneric(Enums.ModuleEventType type, ref List<object> parameters, ref object single, ref Database.DBElement element) { lock (Sent) Sent.Add(type.ToString()); return new Interfaces.ModuleResult(); }
        public void SaveSetup(bool dispose) { }
        public string Take() { lock (Sent) { string all = string.Join(",", Sent); Sent.Clear(); return all; } }
    }

    static SQLiteConnection Db => Master.DB.MyVideosDBConn;
    static long Add(string sql, params object[] values)
    {
        using (var command = new SQLiteCommand(sql, Db))
        {
            for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("@p" + i, values[i]);
            command.ExecuteNonQuery();
        }
        return Db.LastInsertRowId;
    }
    static string Text(string sql) { using (var command = new SQLiteCommand(sql, Db)) return Convert.ToString(command.ExecuteScalar()); }

    static void RunTask(Enums.TaskManagerType type, Enums.ContentType content, long id, bool value)
    {
        var manager = new TaskManager();
        manager.AddTask(new TaskManager.TaskItem { TaskType = type, ContentType = content, ListOfID = new List<long> { id }, CommonBooleanValue = value, CommonStringValue = APIXML.ScraperLanguages.Languages.Last().Description });
        for (int i = 0; i < 2000 && manager.IsBusy; i++) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
        Check(!manager.IsBusy, type + " ended");
    }

    static void Shows(Recorder kodi, string media)
    {
        string folder = Directory.CreateDirectory(Path.Combine(media, "Show")).FullName;
        long source = Add("INSERT INTO tvshowsource(strName,strPath) VALUES('Shows',@p0)", media);
        long show = Add("INSERT INTO tvshow(idSource,TVShowPath,Title,SortTitle,Language,EpisodeSorting,Ordering,Status) VALUES(@p0,@p1,'Show','Show','en-US',0,0,'')", source, folder);
        string poster = Path.Combine(folder, "season01-poster.jpg");
        using (var bitmap = new System.Drawing.Bitmap(40, 60)) bitmap.Save(poster, System.Drawing.Imaging.ImageFormat.Jpeg);
        File.SetLastWriteTimeUtc(poster, Old);
        foreach (int number in new[] { -1, 1 })
        {
            long season = Add("INSERT INTO seasons(idShow,Season,Title,strPlot) VALUES(@p0,@p1,'','')", show, number);
            if (number == 1) Add("INSERT INTO art(media_id,media_type,type,url) VALUES(@p0,'season','poster',@p1)", season, poster);
        }
        for (int i = 1; i <= 3; i++)
        {
            string path = Path.Combine(folder, "Show S01E0" + i + ".mkv"); File.WriteAllText(path, "x");
            long file = Add("INSERT INTO files(strFilename) VALUES(@p0)", path);
            Add("INSERT INTO episode(idShow,idFile,idSource,Season,Episode,SubEpisode,Title,Plot,Aired,DateAdded) VALUES(@p0,@p1,@p2,1,@p3,-1,@p4,'','2020-01-01',1577836800)", show, file, source, i, "Episode " + i);
        }

        // the first save also creates tvshow.nfo; a show without it sent each season on its own
        foreach (bool locked in new[] { true, false, true })
        {
            RunTask(Enums.TaskManagerType.SetLockedState, Enums.ContentType.TVShow, show, locked);
            string sent = kodi.Take();
            Check(sent == "", (locked ? "locking" : "unlocking") + " a show is not sent: " + sent);
            string expected = locked ? "1" : "0";
            Check(Text("SELECT COUNT(*) FROM (SELECT Lock FROM tvshow UNION ALL SELECT Lock FROM seasons UNION ALL SELECT Lock FROM episode) WHERE CAST(Lock AS INTEGER)<>" + expected) == "0", "the show, its seasons and episodes are " + (locked ? "locked" : "unlocked"));
            Check(File.ReadAllText(Path.Combine(folder, "tvshow.nfo")).Contains("<locked>true</locked>") == locked, "tvshow.nfo knows the lock state " + locked);
        }
        Check(Text("SELECT url FROM art WHERE media_type='season' AND type='poster'") == poster, "the season poster is still known");
        Check(File.GetLastWriteTimeUtc(poster) == Old, "the season poster is not written again");

        RunTask(Enums.TaskManagerType.SetLanguage, Enums.ContentType.TVShow, show, false);
        Check(kodi.Take() == "", "the scraper language of a show is not sent");
        Check(Text("SELECT Language FROM tvshow") == "de-DE", "the scraper language is saved");
        foreach (var content in new[] { Enums.ContentType.TVSeason, Enums.ContentType.TVEpisode })
        {
            long id = long.Parse(Text(content == Enums.ContentType.TVSeason ? "SELECT idSeason FROM seasons WHERE Season=1" : "SELECT MIN(idEpisode) FROM episode"));
            RunTask(Enums.TaskManagerType.SetLockedState, content, id, false);
            RunTask(Enums.TaskManagerType.SetMarkedState, content, id, true);
            Check(kodi.Take() == "", content + ": lock and mark are not sent");
        }
        RunTask(Enums.TaskManagerType.SetMarkedState, Enums.ContentType.TVShow, show, true);
        Check(kodi.Take() == "", "the mark of a show is not sent");

        var item = Master.DB.Load_TVShow(show, true, true);
        Master.DB.Save_TVShow(ref item, false, true, false, false);
        Check(kodi.Take() == "Sync_TVShow", "a change of the show itself is still sent, once");
        RunTask(Enums.TaskManagerType.SetWatchedState, Enums.ContentType.TVEpisode, long.Parse(Text("SELECT MIN(idEpisode) FROM episode")), true);
        Check(kodi.Take() == "Sync_TVEpisode", "a watched mark is still sent");

        // as TVDB and older NFO files have it
        long episode = long.Parse(Text("SELECT MIN(idEpisode) FROM episode")), nobody = Add("INSERT INTO actors(strActor) VALUES('')");
        Add("INSERT INTO directorlinkepisode(idEpisode,idDirector) VALUES(@p0,@p1)", episode, nobody);
        Add("INSERT INTO writerlinkepisode(idEpisode,idWriter) VALUES(@p0,@p1)", episode, nobody);
        var loaded = Master.DB.Load_TVEpisode(episode, true);
        Check(loaded.TVEpisode.Directors.Count == 0 && loaded.TVEpisode.Credits.Count == 0, "stored empty names are not loaded");
        loaded.TVEpisode.Directors = new List<string> { "", "Real Director", " " };
        loaded.TVEpisode.Credits = new List<string> { "", "Real Writer" };
        Master.DB.Save_TVEpisode(loaded, false, true, false, false, false);
        string nfo = File.ReadAllText(loaded.NfoPath);
        Check(!nfo.Contains("<director />") && !nfo.Contains("<director></director>") && nfo.Contains("<director>Real Director</director>") && nfo.Contains("<credits>Real Writer</credits>"), "the NFO has only real names");
        Check(Text("SELECT COUNT(*) FROM directorlinkepisode") == "1" && Text("SELECT COUNT(*) FROM writerlinkepisode") == "1", "the database has only real names");
        File.WriteAllText(loaded.NfoPath, nfo.Replace("<director>Real Director</director>", "<director />\r\n  <director>Real Director</director>"));
        var read = NFO.LoadFromNFO_TVEpisode(loaded.NfoPath, 1, 1);
        Check(read.Directors.SequenceEqual(new[] { "Real Director" }), "an NFO with an empty director is read without it: " + string.Join("|", read.Directors));
    }

    static void Movies(Recorder kodi, string media)
    {
        string folder = Directory.CreateDirectory(Path.Combine(media, "Film")).FullName, path = Path.Combine(folder, "Film.mkv"); File.WriteAllText(path, "x");
        long source = Add("INSERT INTO moviesource(strName,strPath) VALUES('Movies',@p0)", media);
        var movie = new Database.DBElement(Enums.ContentType.Movie) { Filename = path, Source = new Database.DBSource { ID = source, Path = media, Name = "Movies" }, Movie = new Movie { Title = "Film", Directors = new List<string> { "", "Real Director" }, Credits = new List<string> { " " } }, Language = "en-US" };
        movie = Master.DB.Save_Movie(movie, false, true, false, true, false);
        Check(kodi.Take() == "Sync_Movie", "a saved movie is sent");
        Check(!File.ReadAllText(movie.NfoPath).Contains("<director />") && Master.DB.Load_Movie(movie.ID).Movie.Directors.SequenceEqual(new[] { "Real Director" }), "a movie keeps only real names");
        RunTask(Enums.TaskManagerType.SetLockedState, Enums.ContentType.Movie, movie.ID, true);
        RunTask(Enums.TaskManagerType.SetMarkedState, Enums.ContentType.Movie, movie.ID, true);
        RunTask(Enums.TaskManagerType.SetLanguage, Enums.ContentType.Movie, movie.ID, false);
        Check(kodi.Take() == "", "lock, mark and language of a movie are not sent");
    }

    static int Main()
    {
        string root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        Master.eSettings = new Settings { TVUseFrodo = true, TVShowNFOFrodo = true, TVEpisodeNFOFrodo = true, TVSeasonPosterFrodo = true, MovieUseFrodo = true, MovieNFOFrodo = true };
        APIXML.ScraperLanguages.Languages.Add(new clsXMLScraperLanguages.LanguageProperty { Name = "Test", Abbreviation = "de-DE" });
        Master.DB.Connect_MyVideos();
        try
        {
            var kodi = new Recorder();
            ModulesManager.Instance.externalGenericModules.Add(new ModulesManager._externalGenericModuleClass { ProcessorModule = kodi });
            string media = Directory.CreateDirectory(Path.Combine(root, "media")).FullName;
            Shows(kodi, media);
            Movies(kodi, media);
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine(failed == 0 ? "Passed {0} assertions for changes that only concern Ember." : "FAILED {1} of {0} assertions.", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
