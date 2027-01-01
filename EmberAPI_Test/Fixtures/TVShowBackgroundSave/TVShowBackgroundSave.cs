using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;

static class TVShowBackgroundSave
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static int checks;

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        checks++;
    }

    static void PumpUntil(Func<bool> condition, string description)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition() && stopwatch.ElapsedMilliseconds < 15000)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        Check(condition(), description);
    }

    static void Subscribe(object operation, string name, Delegate handler)
    {
        operation.GetType().GetEvent(name, Members).GetAddMethod(true).Invoke(operation, new object[] { handler });
    }

    static object Control(Form owner, string name)
    {
        return owner.GetType().GetProperty(name, Members).GetValue(owner, null);
    }

    static void MainSave(Type mainType, Database.DBElement show, bool closeAfterSave)
    {
        using (var owner = (Form)Activator.CreateInstance(mainType))
        {
            // Create a handle for asynchronous completion without loading the full production UI.
            var handle = owner.Handle;
            ((DataTable)mainType.GetField("dtTVShows", Members).GetValue(owner)).Columns.Add("idShow", typeof(long));
            int openForms = Application.OpenForms.Count;
            var field = mainType.GetField("_tvShowSaveOperation", Members);
            var saveLock = typeof(Database).GetField("TVSaveLock", Members).GetValue(Master.DB);
            var progress = new List<Tuple<int, int>>();
            RunWorkerCompletedEventArgs result = null;
            lock (saveLock)
            {
                mainType.GetMethod("SaveEditedTVShow", Members).Invoke(owner, new object[] { show });
                var operation = field.GetValue(owner);
                Check(operation != null, "main save entry point returns before the background transaction completes");
                Subscribe(operation, "ProgressChanged", new ProgressChangedEventHandler((sender, args) => progress.Add((Tuple<int, int>)args.UserState)));
                Subscribe(operation, "Completed", new RunWorkerCompletedEventHandler((sender, args) => result = args));
                PumpUntil(() => progress.Count > 0, "main UI processes worker progress while SQLite persistence is blocked");
                Check(Application.OpenForms.Count == openForms, "no separate form or modal window opened");
                Check(owner.Enabled && !((Control)Control(owner, "scMain")).Enabled, "main window remains responsive while library operations are suspended");
                Check(((ToolStripStatusLabel)Control(owner, "tslLoading")).Text.Contains("Saving"), "main status strip reports ongoing save");
                if (closeAfterSave)
                {
                    owner.Close();
                    Check(!owner.IsDisposed && (bool)mainType.GetField("_tvShowExitRequested", Members).GetValue(owner), "main close is deferred while save is active");
                    Check(Master.DB.MyVideosDBConn != null, "database stays open until the save finishes");
                }
            }
            PumpUntil(() => result != null, "save completes asynchronously");
            Check(result.Error == null && ReferenceEquals(result.Result, show), "save returns the original item successfully");
            Check(progress.Count == 5 && progress.Select(step => step.Item1).SequenceEqual(Enumerable.Range(0, 5)) && progress.All(step => step.Item2 == 4), "show, season, episode and final completion progress is monotonic");
            if (closeAfterSave)
            {
                PumpUntil(() => owner.IsDisposed, "main form closes automatically once the save completes");
                Check(Master.DB.MyVideosDBConn == null, "normal shutdown closes the database after commit");
                Master.DB.Connect_MyVideos();
                Check(Master.DB.MyVideosDBConn != null && Master.DB.MyVideosDBConn.State == ConnectionState.Open, "reopen isolated database after shutdown");
            }
            else
            {
                Check(((Control)Control(owner, "scMain")).Enabled && field.GetValue(owner) == null, "library controls restored automatically on completion");
            }
        }
        var stored = Master.DB.Load_TVShow(show.ID, true, true, true);
        Check(stored.TVShow.Title == show.TVShow.Title && stored.Seasons.Any(s => s.TVSeason.Season == 1) && stored.Episodes.Any(e => e.TVEpisode.Episode == 1), "show, season and missing episode committed");
        Check(File.Exists(show.NfoPath), "show NFO saved before successful completion");
    }

    static void Failure(Type operationType, Database.DBElement show)
    {
        string title = show.TVShow.Title;
        show.TVShow.Title = "Uncommitted change";
        int uiThread = Thread.CurrentThread.ManagedThreadId;
        int workerThread = uiThread;
        bool ready = false;
        bool started = false;
        RunWorkerCompletedEventArgs outcome = null;
        Func<Action<int, int>, Database.DBElement> save = report =>
        {
            workerThread = Thread.CurrentThread.ManagedThreadId;
            started = true;
            return Master.DB.Save_TVShow(ref show, false, false, false, false, (done, total) =>
            {
                report(done, total);
                if (done == 1) throw new InvalidOperationException("Injected failure before commit");
            });
        };
        using (var operation = (IDisposable)Activator.CreateInstance(operationType, Members, null, new object[] { save, (Func<bool>)(() => ready) }, null))
        {
            Subscribe(operation, "Completed", new RunWorkerCompletedEventHandler((sender, args) => outcome = args));
            operationType.GetMethod("Start", Members).Invoke(operation, null);
            var delay = Stopwatch.StartNew();
            while (delay.ElapsedMilliseconds < 250) { Application.DoEvents(); Thread.Sleep(10); }
            Check(!started, "save waits for conflicting library operations");
            ready = true;
            PumpUntil(() => outcome != null, "waiting save starts when library becomes idle");
            Check(workerThread != uiThread, "SQLite save ran on background thread");
            Check(outcome.Error is InvalidOperationException, "worker error returned to caller");
        }
        Check(Master.DB.Load_TVShow(show.ID, false, false, false).TVShow.Title == title, "failed SQLite transaction rolled back");
    }

    [STAThread]
    static void Main(string[] args)
    {
        Application.ThreadException += (sender, args) =>
        {
            Console.Error.WriteLine(args.Exception);
            Environment.Exit(1);
        };
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        string media = Directory.CreateDirectory(Path.Combine(root, "media")).FullName;
        Master.eSettings = new Settings { TVUseFrodo = true, TVShowNFOFrodo = true };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            var app = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe"));
            Type operationType = app.GetType("Ember_Media_Manager.TVShowSaveOperation", true);
            Type mainType = app.GetType("Ember_Media_Manager.frmMain", true);
            var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = media, TVShow = new TVShow { Title = "Fixture show" } };
            Master.DB.Save_TVShow(ref show, false, false, false, false);
            show.Seasons.Add(new Database.DBElement(Enums.ContentType.TVSeason) { ShowID = show.ID, ShowPath = media, TVSeason = new SeasonDetails { Season = 1, Title = "Season 1" } });
            show.Episodes.Add(new Database.DBElement(Enums.ContentType.TVEpisode) { ShowID = show.ID, ShowPath = media, TVEpisode = new EpisodeDetails { Season = 1, Episode = 1, Title = "Episode 1" } });
            MainSave(mainType, show, false);
            MainSave(mainType, show, true);
            Failure(operationType, show);
            using (var command = new SQLiteCommand("PRAGMA quick_check", Master.DB.MyVideosDBConn))
                Check((string)command.ExecuteScalar() == "ok", "database integrity preserved");
            Console.WriteLine("Passed {0} non-modal background TV show save assertions.", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
