using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using EmberAPI;
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;
using ScrapeType = EmberAPI.Enums.ScrapeType;

static class MetadataOutcomes
{
    static int checks;

    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected))
            throw new Exception(label + ": expected " + expected + ", got " + actual);
        checks++;
    }

    static void Main(string[] args)
    {
        Check("x86 process", Environment.Is64BitProcess, false);
        var failure = new MovieProvider(new Interfaces.ModuleResult_Data_Movie { RetrievalFailed = true });
        var noResult = new MovieProvider(new Interfaces.ModuleResult_Data_Movie());
        var unavailable = new MovieProvider(new Interfaces.ModuleResult_Data_Movie())
        {
            Failure = new InvalidOperationException("Call GetConfig() or SetConfig() first")
        };
        var success = new MovieProvider(new Interfaces.ModuleResult_Data_Movie
        {
            Result = new EmberAPI.MediaContainers.Movie { Plot = "New plot" }
        });
        var cancel = new MovieProvider(new Interfaces.ModuleResult_Data_Movie { Cancelled = true });

        Master.eSettings.MovieScraperPlot = true;
        Master.eSettings.MovieLockPlot = false;
        CheckChain(Outcome.RetrievalFailed, "Existing plot", failure);
        CheckChain(Outcome.NoResult, "Existing plot", noResult);
        CheckChain(Outcome.RetrievalFailed, "Existing plot", failure, noResult);
        CheckChain(Outcome.Success, "New plot", failure, success);
        CheckChain(Outcome.RetrievalFailed, "Existing plot", unavailable);
        CheckChain(Outcome.Success, "New plot", unavailable, success);
        CheckChain(Outcome.Cancelled, "Existing plot", unavailable, cancel, success);
        CheckChain(Outcome.Cancelled, "Existing plot", failure, cancel, success);
        CheckChain(Outcome.Cancelled, "Existing plot", success, cancel);

        var form = Assembly.LoadFrom(args[0]).GetType("Ember_Media_Manager.frmMain", true);
        var finish = form.GetMethod("FinishSingleMetadataScrape", BindingFlags.NonPublic | BindingFlags.Static);
        // the main window says what went wrong, with the text of the scrape report
        var reportType = form.Assembly.GetType("Ember_Media_Manager.ScrapeReport", true);

        foreach (var test in new[] { Outcome.RetrievalFailed, Outcome.NoResult, Outcome.Success, Outcome.Cancelled })
        {
            var work = new DoWorkEventArgs(null);
            Check("single scrape finishes early on non-success",
                finish.Invoke(null, new object[] { ScrapeType.SingleScrape, test, false, work }), test != Outcome.Success);
            Check("only cancellation marks the worker cancelled", work.Cancel, test == Outcome.Cancelled);
            var report = Activator.CreateInstance(reportType, EmberAPI.Enums.ContentType.Movie, ScrapeType.SingleScrape);
            reportType.GetMethod("BeginItem").Invoke(report, new object[] { "Movie" });
            if (work.Result != null) reportType.GetMethod("Fail", new[] { typeof(Outcome) }).Invoke(report, new[] { work.Result });
            var text = (string)reportType.GetMethod("GetProblemText").Invoke(report, null);
            if (test == Outcome.RetrievalFailed || test == Outcome.NoResult)
                Check("one distinct message", text.StartsWith(test == Outcome.RetrievalFailed ? "A website did not answer" : "No enabled scraper found it"), true);
            else
                Check("success or cancellation stays quiet", text, "");
        }

        var pending = new DoWorkEventArgs(null);
        Check("pending user cancellation stops the single scrape",
            finish.Invoke(null, new object[] { ScrapeType.SingleScrape, Outcome.RetrievalFailed, true, pending }), true);
        Check("pending cancellation wins over failure", pending.Cancel, true);
        Check("pending cancellation sends no notification outcome", pending.Result, null);

        var batch = new DoWorkEventArgs(null);
        Check("batch can continue after a failed item",
            finish.Invoke(null, new object[] { ScrapeType.AllAuto, Outcome.RetrievalFailed, false, batch }), false);
        Check("batch has no single-item notification outcome", batch.Result, null);
        Check("batch worker is not cancelled", batch.Cancel, false);
        Console.WriteLine("Passed " + checks + " metadata outcome assertions.");
    }

    static void CheckChain(Outcome expected, string plot, params MovieProvider[] providers)
    {
        var manager = new ModulesManager();
        var movie = new Database.DBElement(Enums.ContentType.Movie)
        {
            IsOnline = true,
            Movie = new EmberAPI.MediaContainers.Movie { Plot = "Existing plot" }
        };
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var options = new Structures.ScrapeOptions { bMainPlot = true };
        bool cancelled = false;
        for (int i = 0; i < providers.Length; i++)
        {
            providers[i].Calls = 0;
            manager.externalScrapersModules_Data_Movie.Add(new ModulesManager._externalScraperModuleClass_Data_Movie
            {
                ProcessorModule = providers[i],
                ModuleOrder = i
            });
        }
        Check("terminal provider outcome", manager.ScrapeData_MovieWithOutcome(ref movie, ref modifiers,
            ScrapeType.SingleScrape, options, false, true), expected);
        Check("existing or updated plot", movie.Movie.Plot, plot);
        foreach (var provider in providers)
        {
            Check("provider calls respect continuation and cancellation", provider.Calls, cancelled ? 0 : 1);
            cancelled |= provider.Reply.Cancelled;
        }
    }

    sealed class MovieProvider : Interfaces.ScraperModule_Data_Movie
    {
        public readonly Interfaces.ModuleResult_Data_Movie Reply;
        public Exception Failure;
        public int Calls;
        public MovieProvider(Interfaces.ModuleResult_Data_Movie reply) { Reply = reply; }
        public Interfaces.ModuleResult_Data_Movie Scraper_Movie(ref Database.DBElement movie,
            ref Structures.ScrapeModifiers modifiers, ref ScrapeType type, ref Structures.ScrapeOptions options)
        {
            Calls++;
            if (Failure != null) throw Failure;
            return Reply;
        }

        public string ModuleName { get { return "Fixture Movie Provider"; } }
        public string ModuleVersion { get { return "1"; } }
        public bool ScraperEnabled { get; set; } = true;
        public event Interfaces.ScraperModule_Data_Movie.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_Movie.ScraperEventEventHandler ScraperEvent { add { } remove { } }
        public event Interfaces.ScraperModule_Data_Movie.ScraperSetupChangedEventHandler ScraperSetupChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_Movie.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public void ScraperOrderChanged() { }
        public Interfaces.ModuleResult GetMovieStudio(ref Database.DBElement movie, ref List<string> studios) { return default(Interfaces.ModuleResult); }
        public Interfaces.ModuleResult GetTMDbIdByIMDbId(string imdbId, ref int tmdbId) { return default(Interfaces.ModuleResult); }
        public void Init(string assemblyName) { }
        public Containers.SettingsPanel InjectSetupScraper() { return null; }
        public void SaveSetupScraper(bool dispose) { }
    }
}
