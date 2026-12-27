using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;
using Item = EmberAPI.Database.DBElement;
using Result = EmberAPI.Interfaces.ModuleResult_Data_TVSeason;

static class TVSeasonMergePreview
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Short = "Uma jovem encontra uma carta antiga...";
    const string Full = "Uma jovem encontra uma carta antiga e procura sua familia.";
    static readonly Structures.ScrapeOptions Fields = new Structures.ScrapeOptions
        { bSeasonTitle = true, bSeasonPlot = true, bSeasonAired = true };
    static readonly NLog.Targets.MemoryTarget Log = new NLog.Targets.MemoryTarget { Layout = "${message}" };
    static int checks;

    [STAThread]
    static void Main()
    {
        var root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Check(File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm")), "isolated database");
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Fatal, Log);
        NLog.LogManager.Configuration = config;
        Master.eSettings = new Settings { TVScraperSeasonTitle = true, TVScraperSeasonPlot = true, TVScraperEpisodeAired = true };
        Master.DB.Connect_MyVideos();
        try
        {
            var library = Master.DB.Load_TVSeason(1454, true, false);
            Check(library.TVShow.UniqueIDs.TMDbId == 71912 && library.TVSeason.UniqueIDs.TMDbId == 338504 &&
                library.TVSeason.UniqueIDs.TVDbId == 2061593 && library.TVSeason.Season == 3, "confirmed production show and season IDs");
            Check(Path.GetFullPath(library.ShowPath).TrimEnd(Path.DirectorySeparatorChar) == Path.Combine(root, "media"), "show path is disposable");
            library.IsOnline = true;
            library.Language = "pt-BR";
            VerifyDecisions(library);
            VerifyCoordinator(library);
            VerifyWorker();
            Console.WriteLine("{0} season merge diagnostic assertions passed.", checks);
        }
        finally
        {
            ModulesManager.Instance.externalScrapersModules_Data_TV.Clear();
            Master.DB.Close_MyVideos();
        }
    }

    static void VerifyDecisions(Item library)
    {
        var first = Season("An English title", Short, "returned:en", "returned:pt-BR");
        var second = Season("A carta antiga", Full, "returned:pt-BR", "returned:pt-BR");
        var sources = new List<(string, int, SeasonDetails)> { ("First", 1, first), ("Second", 2, second) };
        var merged = Merge(library, first, second);
        var lines = Describe(library, merged, sources);
        Check(lines.SequenceEqual(Describe(library, merged, sources.AsEnumerable().Reverse().ToList())), "result order cannot change the diagnostics");
        Check(Field(lines, "Title").Contains("legacy=First@1; proposed=Second@2; reason=language; comparison=different"), "verified Brazilian Portuguese outranks English");
        Check(Field(lines, "Plot").Contains("proposed=Second@2; reason=completeness; comparison=different"), "verified continuation is proposed");
        Check(Field(lines, "Aired").Contains("comparison=same"), "legacy air date retained");
        Check(lines.All(line => !line.Contains(first.Title) && !line.Contains(Full)), "no raw provider text in diagnostics");
        Check(merged.Title == first.Title && merged.Plot == Short, "actual merge still follows provider order");

        Master.eSettings.TVLockSeasonPlot = true;
        var locked = Describe(library, Merge(library, first, second), sources);
        Check(Field(locked, "Plot").Contains("lock=True; legacy=library; proposed=library; reason=locked; comparison=same"), "season plot lock protects proposals and legacy");
        Master.eSettings.TVLockSeasonPlot = false;
        Master.eSettings.TVScraperSeasonTitle = false;
        Check(Field(Describe(library, Merge(library, first, second), sources), "Title").Contains("reason=disabled"), "disabled field has no proposal");
        Master.eSettings.TVScraperSeasonTitle = true;

        second.ScrapedFieldLanguages["Title"] = "requested:pt-BR";
        Check(Field(Describe(library, merged, sources), "Title").Contains("comparison=same"), "requested locale cannot verify returned language");
        second.ScrapedFieldLanguages["Title"] = "returned:pt-BR";
        second.Plot = "An unrelated plot that happens to contain more words than the first result.";
        Check(Field(Describe(library, merged, sources), "Plot").Contains("comparison=same"), "arbitrary length cannot replace a plot");
        second.Plot = Full;
        library.Language = "en-US";
        second.ScrapedFieldLanguages["Title"] = "returned:en-US";
        Check(Field(Describe(library, merged, sources), "Title").Contains("comparison=same"), "English region alone retains priority");
        library.Language = "es-ES";
        second.ScrapedFieldLanguages["Title"] = "returned:es-ES";
        Check(Field(Describe(library, merged, sources), "Title").Contains("reason=language"), "verified Spanish replacement is proposed");
        var shared = Season(second.Title, Full, "returned:pt-BR", "returned:pt-BR");
        sources.Add(("Shared", 3, shared));
        Check(Field(Describe(library, merged, sources), "Title").Contains("comparison=same"), "shared text cannot imply an exclusive language");
        sources.RemoveAt(2);
        library.Language = "pt-BR";
        second.ScrapedFieldLanguages["Title"] = "returned:pt-BR";

        second.UniqueIDs.TVDbId = 9;
        Check(Field(Describe(library, merged, sources), "Title").Contains("reason=identity-conflict"), "stored season ID conflict suppresses proposals");
        second.UniqueIDs.TVDbId = 2061593;
        second.ScrapedParentIds.TMDbId = 9;
        Check(Field(Describe(library, merged, sources), "Title").Contains("reason=identity-conflict"), "parent ID conflict suppresses proposals");
        second.ScrapedParentIds.TMDbId = 71912;
        second.Season = 2;
        Check(Field(Describe(library, merged, sources), "Title").Contains("reason=identity-conflict"), "season number conflict is visible");
        second.Season = 3;
        second.ScrapedParentIds = null;
        Check(Field(Describe(library, merged, sources), "Title").Contains("Second@2[unverified;returned:pt-BR") &&
            Field(Describe(library, merged, sources), "Title").Contains("comparison=same"), "provider without parent evidence is visible and ineligible");
        first.ScrapedParentIds = null;
        Check(Describe(library, merged, sources).Single().StartsWith("skipped=unconfirmed-provider-identity"), "all unverified candidates skip decisions");
    }

    static void VerifyCoordinator(Item library)
    {
        var manager = new ModulesManager();
        var unavailable = new Probe("Unavailable", null);
        var candidate = Season("Uma nova historia", Full, "returned:pt-BR", "returned:pt-BR");
        var fallback = new Probe("Fallback", candidate);
        Add(manager, fallback, 2);
        Add(manager, unavailable, 1);
        var item = Clone(library);
        Log.Logs.Clear();
        Check(!manager.ScrapeData_TVSeason(ref item, Fields, false, () => false, true, true), "preview completes through provider fallback");
        Check(unavailable.Calls == 1 && fallback.Calls == 1 && fallback.InteractiveCalls == 0, "fallback and noninteractive preview preserved");
        Check(item.TVSeason.Plot == library.TVSeason.Plot && item.TVSeason.Title == library.TVSeason.Title, "preview caller receives original metadata");
        Check(Log.Logs.Any(line => line.Contains("[TV Season Merge Preview]") && line.Contains("legacy=Fallback@2")), "trace identifies legacy provider");
        Check(!manager.ScrapeData_TVSeason(ref item, Fields, false, () => false, false), "ordinary season scrape completes");
        Check(item.TVSeason.Plot == Full, "ordinary season scrape still uses legacy merge");

        item = Clone(library);
        item.TVSeason.UniqueIDs.Items.Clear();
        Check(manager.ScrapeData_TVSeason(ref item, Fields, false, () => false, false, true) && fallback.Calls == 2,
            "missing stored season ID stops preview before providers");
        item = Clone(library);
        item.TVShow.UniqueIDs.Items.Clear();
        Check(manager.ScrapeData_TVSeason(ref item, Fields, false, () => false, false, true) && fallback.Calls == 2,
            "missing stored show ID stops preview before providers");
        item = Clone(library);
        Log.Logs.Clear();
        Check(manager.ScrapeData_TVSeason(ref item, Fields, false, () => true, false, true), "cancellation stops preview");
        Check(!Log.Logs.Any(line => line.Contains("decisions=")), "cancellation emits no comparison");
    }

    static void VerifyWorker()
    {
        var library = Master.DB.Load_TVSeason(1454, true, false);
        var candidate = Season("Worker candidate", Full, "requested:en-US", "english-fallback-request");
        Add(ModulesManager.Instance, new Probe("Worker", candidate), 1);
        var formType = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe"))
            .GetType("Ember_Media_Manager.frmMain", true);
        using (var form = (Form)Activator.CreateInstance(formType))
        using (var completed = new ManualResetEventSlim())
        {
            var worker = (BackgroundWorker)formType.GetProperty("bwTVSeasonScraper", All).GetValue(form);
            worker.WorkerReportsProgress = true;
            worker.WorkerSupportsCancellation = true;
            worker.ProgressChanged -= (ProgressChangedEventHandler)Delegate.CreateDelegate(
                typeof(ProgressChangedEventHandler), form, formType.GetMethod("Scraper_ProgressChanged_TVSeason", All));
            var rowTable = new DataTable();
            rowTable.Columns.Add("Title", typeof(string));
            rowTable.Columns.Add("idSeason", typeof(long));
            rowTable.Columns.Add("SeasonText", typeof(string)).DefaultValue = "Season 3";
            var itemType = formType.GetNestedType("ScrapeItem", BindingFlags.Public | BindingFlags.NonPublic);
            var item = Activator.CreateInstance(itemType);
            itemType.GetField("DataRow", All).SetValue(item, rowTable.Rows.Add(library.TVSeason.Title, library.ID));
            itemType.GetField("ScrapeModifiers", All).SetValue(item, new Structures.ScrapeModifiers { SeasonNFO = true, TVSeasonMetadataPreview = true });
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType));
            list.Add(item);
            var arguments = formType.GetNestedType("Arguments", BindingFlags.NonPublic);
            var args = Activator.CreateInstance(arguments);
            arguments.GetField("ScrapeList", All).SetValue(args, list);
            arguments.GetField("ScrapeType", All).SetValue(args, Enums.ScrapeType.SingleScrape);
            arguments.GetField("ScrapeOptions", All).SetValue(args, Fields);
            RunWorkerCompletedEventArgs result = null;
            worker.RunWorkerCompleted += (sender, e) => { result = e; completed.Set(); };
            var report = formType.GetField("_scrapeReport", All);
            report.SetValue(form, Activator.CreateInstance(report.FieldType, All, null,
                new object[] { Enums.ContentType.TVSeason, Enums.ScrapeType.SingleScrape }, null));
            worker.RunWorkerAsync(args);
            var elapsed = Stopwatch.StartNew();
            while (!completed.Wait(10) && elapsed.Elapsed < TimeSpan.FromSeconds(10)) Application.DoEvents();
            Check(completed.IsSet && !result.Cancelled, "real season preview worker completes without editor");
            if (result.Error != null) throw result.Error;
            Check((bool)result.Result.GetType().GetField("TVSeasonMetadataPreview", All).GetValue(result.Result), "worker retains diagnostic mode");
            var reloaded = Master.DB.Load_TVSeason(1454, true, false);
            Check(reloaded.TVSeason.Plot == library.TVSeason.Plot && reloaded.TVSeason.Title == library.TVSeason.Title, "worker leaves stored season untouched");
            Check(!Directory.EnumerateFileSystemEntries(library.ShowPath).Any(), "worker creates no NFO or artwork");
        }
    }

    static Item Clone(Item item) => (Item)item.CloneDeep();
    static SeasonDetails Merge(Item item, params SeasonDetails[] candidates)
    {
        var copy = Clone(item);
        return NFO.MergeDataScraperResults_TVSeason(ref copy, candidates.ToList(), Fields).TVSeason;
    }

    static string[] Describe(Item item, SeasonDetails actual, List<(string, int, SeasonDetails)> sources)
    {
        var type = typeof(NFO).Assembly.GetType("EmberAPI.TVSeasonMergePreview", true);
        return (string[])type.GetMethod("Describe", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { item, actual, Fields, Master.eSettings, sources });
    }

    static SeasonDetails Season(string title, string plot, string titleLanguage, string plotLanguage)
    {
        var season = new SeasonDetails { Title = title, Plot = plot, Season = 3, Aired = "2023-06-29",
            ScrapedParentIds = new UniqueidContainer(Enums.ContentType.TVShow) { TMDbId = 71912 },
            ScrapedFieldLanguages = new Dictionary<string, string> { ["Title"] = titleLanguage, ["Plot"] = plotLanguage } };
        season.UniqueIDs.TMDbId = 338504;
        season.UniqueIDs.TVDbId = 2061593;
        return season;
    }

    static string Field(string[] lines, string field) => lines.Single(line => line.StartsWith("field=" + field + ";"));
    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }

    static void Add(ModulesManager manager, Probe provider, int priority) =>
        manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV
            { ProcessorModule = provider, ModuleOrder = priority });

    sealed class Probe : Interfaces.ScraperModule_Data_TV, Interfaces.InteractiveTVSeasonMetadataProvider
    {
        readonly SeasonDetails result;
        public int Calls, InteractiveCalls;
        public Probe(string name, SeasonDetails result) { ModuleName = name; this.result = result; }
        public string ModuleName { get; }
        public string ModuleVersion => "1";
        public bool ScraperEnabled { get; set; } = true;
        public Result Scraper_TVSeason(ref Item item, Structures.ScrapeOptions fields) { Calls++; return new Result { Result = result }; }
        public Result ScrapeTVSeasonWithIdentification(ref Item item, Structures.ScrapeOptions options, Func<bool> cancellation)
        { InteractiveCalls++; return Scraper_TVSeason(ref item, options); }
        public Interfaces.ModuleResult_Data_TVShow Scraper_TVShow(ref Item item, ref Structures.ScrapeModifiers modifiers,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions fields) => default;
        public Interfaces.ModuleResult_Data_TVEpisode Scraper_TVEpisode(ref Item item, Structures.ScrapeOptions fields) => default;
        public event Interfaces.ScraperModule_Data_TV.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperEventEventHandler ScraperEvent { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperSetupChangedEventHandler ScraperSetupChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public void Init(string name) { }
        public void ScraperOrderChanged() { }
        public Containers.SettingsPanel InjectSetupScraper() => null;
        public void SaveSetupScraper(bool enabled) { }
    }
}
