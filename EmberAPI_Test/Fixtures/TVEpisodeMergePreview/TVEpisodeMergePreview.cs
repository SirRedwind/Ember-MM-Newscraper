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
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;
using Result = EmberAPI.Interfaces.ModuleResult_Data_TVEpisode;

static class TVEpisodeMergePreview
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Day = "2019-12-20";
    static readonly Structures.ScrapeOptions Fields = new Structures.ScrapeOptions
        { bEpisodeTitle = true, bEpisodePlot = true, bEpisodeAired = true };
    static readonly NLog.Targets.MemoryTarget Trace = new NLog.Targets.MemoryTarget { Layout = "${message}" };
    static readonly string ShortPlot = "Uma jovem encontra uma carta antiga...";
    static readonly string FullPlot = "Uma jovem encontra uma carta antiga e procura sua familia.";
    static int checks;

    [STAThread]
    static void Main()
    {
        var root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Check(!Environment.Is64BitProcess && File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm")), "isolated x86 database");
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Fatal, Trace);
        NLog.LogManager.Configuration = config;
        Master.eSettings = new Settings { TVScraperEpisodeTitle = true, TVScraperEpisodePlot = true, TVScraperEpisodeAired = true };
        Master.DB.Connect_MyVideos();
        try
        {
            var item = Master.DB.Load_TVEpisode(633752, true);
            Check(item.ShowID == 1317 && item.TVEpisode.UniqueIDs.TMDbId > 0 && item.TVEpisode.Aired == Day, "confirmed production episode");
            Check(Path.GetFullPath(item.Filename) == Path.Combine(root, "media", "fixture.mkv"), "disposable episode path");
            item.IsOnline = true;
            item.Language = "pt-BR";
            VerifyOrders(item);
            VerifyProposals(item);
            VerifyWorker(item);
            Console.WriteLine("{0} episode diagnostics and feedback assertions passed.", checks);
        }
        finally
        {
            ModulesManager.Instance.externalScrapersModules_Data_TV.Clear();
            Master.DB.Close_MyVideos();
        }
    }

    static void VerifyOrders(Item original)
    {
        var item = Clone(original);
        var episode = Candidate(item, "Localizado", FullPlot, "returned:pt-BR", "returned:pt-BR");
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("confirmed;aired"), "aired order requires an exact pair");
        episode.Episode = 7;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("identity-conflict"), "aired numbers cannot drift even with an ID");
        episode.Episode = 2;

        item.Ordering = Enums.EpisodeOrdering.DVD;
        episode.SeasonDVD = 1;
        episode.EpisodeDVD = 2;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("confirmed;dvd"), "integer DVD verified in DVD namespace");
        episode.EpisodeDVD = 2.5;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("confirmed;dvd-fractional-id"), "fraction is verified by scoped IDs without rounding");
        episode.UniqueIDs.Items.Clear();
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("unconfirmed-provider-identity"), "fraction without an episode ID is unsafe");
        episode = Candidate(item, "Localizado", FullPlot, "returned:pt-BR", "returned:pt-BR");
        episode.SeasonDVD = 1;
        episode.EpisodeDVD = 3;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("identity-conflict"), "DVD integer mismatch detected independently of aired pair");

        item.Ordering = Enums.EpisodeOrdering.Absolute;
        episode.EpisodeAbsolute = 2;
        episode.Season = 4;
        episode.Episode = 14;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("confirmed;absolute"), "absolute order is independent of aired pair");
        episode.EpisodeAbsolute = 5;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("identity-conflict"), "different absolute number rejected");
        episode.EpisodeAbsolute = -1;
        episode.ConfirmedAirDateLookup = true;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("confirmed;air-date"), "unique air-date fallback can verify alternate orders");

        item.Ordering = Enums.EpisodeOrdering.DayOfYear;
        item.TVEpisode.Season = 2019;
        item.TVEpisode.Episode = 354;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("confirmed;air-date"), "calendar-year and day-of-year identity verified");
        item.TVEpisode.Season = 2018;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("identity-conflict"), "same day number in another year rejected");
        item.TVEpisode.Season = 2019;
        episode.ConfirmedAirDateLookup = false;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("unconfirmed-provider-identity"), "a returned date alone cannot verify uniqueness");
        episode.ConfirmedAirDateLookup = true;
        episode.ScrapedAirDate = "2019-12-21";
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("identity-conflict"), "returned calendar date mismatch rejected");

        item = Clone(original);
        item.TVEpisode.Season = 0;
        episode = Candidate(item, "Special", FullPlot, "requested:pt-BR", "requested:pt-BR");
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("confirmed;aired"), "verified aired specials stay supported");
        episode.ScrapedParentIds.TMDbId = 9;
        Check(Describe(item, new EpisodeDetails(), One(episode))[0].Contains("identity-conflict"), "wrong parent rejected even with the same stored child ID");
        item.TVShow.UniqueIDs.Items.Clear();
        Check(Describe(item, new EpisodeDetails(), One(episode)).Single().Contains("unconfirmed-library-identity"), "missing library parent rejected");
    }

    static void VerifyProposals(Item library)
    {
        var first = Candidate(library, "Different English title", ShortPlot, "returned:en", "returned:pt-BR");
        var second = Candidate(library, "Titulo brasileiro", FullPlot, "returned:pt-BR", "returned:pt-BR");
        var input = new List<(string, int, EpisodeDetails)> { ("First", 1, first), ("Second", 2, second) };
        var merged = Clone(library);
        NFO.MergeDataScraperResults_TVEpisode_Single(ref merged, new List<EpisodeDetails> { first, second }, Fields);
        var lines = Describe(library, merged.TVEpisode, input);
        Check(lines.SequenceEqual(Describe(library, merged.TVEpisode, input.AsEnumerable().Reverse().ToList())), "comparison stays deterministic with reversed input");
        Check(Field(lines, "Title").Contains("legacy=First@1; proposed=Second@2; reason=language; comparison=different"), "verified language improvement logged");
        Check(Field(lines, "Plot").Contains("reason=completeness; comparison=different"), "verified continuation logged");
        Check(merged.TVEpisode.Title == first.Title && merged.TVEpisode.Plot == ShortPlot, "legacy metadata is unchanged by decisions");
        Check(lines.All(line => !line.Contains(FullPlot) && !line.Contains(first.Title)), "no raw provider text in the output");
        Master.eSettings.TVLockEpisodePlot = true;
        Check(Field(Describe(library, merged.TVEpisode, input), "Plot").Contains("reason=locked; comparison=same"), "plot lock vetoes completion");
        Master.eSettings.TVLockEpisodePlot = false;
        second.ScrapedFieldLanguages["Title"] = "requested:pt-BR";
        Check(Field(Describe(library, merged.TVEpisode, input), "Title").Contains("comparison=same"), "requested locale is unverified");
    }

    static void VerifyWorker(Item library)
    {
        var formType = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe"))
            .GetType("Ember_Media_Manager.frmMain", true);
        var provider = new Probe();
        ModulesManager.Instance.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV
            { ProcessorModule = provider, ModuleOrder = 1 });
        using (var form = (Form)Activator.CreateInstance(formType))
        {
            provider.Value = new Result { Result = Candidate(library, "Worker candidate", FullPlot, "requested:en-US", "requested:en-US") };
            RunWorker(form, formType, library, Outcome.Success, "complete");
            Check(Trace.Logs.Any(line => line.Contains("[TV Episode Merge Preview] ordering=Standard decisions=3")), "worker logs three field decisions");
            provider.Value = new Result { Cancelled = true };
            RunWorker(form, formType, library, Outcome.Cancelled, "cancelled");
            provider.Value = new Result { RetrievalFailed = true };
            RunWorker(form, formType, library, Outcome.RetrievalFailed, "failed");
            provider.Value = default;
            RunWorker(form, formType, library, Outcome.NoResult, "no metadata found");
            provider.Value = new Result { Result = Candidate(library, "Wrong parent", FullPlot, "requested:en-US", "requested:en-US") };
            provider.Value.Result.ScrapedParentIds.TMDbId = 99;
            RunWorker(form, formType, library, Outcome.UnconfirmedIdentity, "identity could not be confirmed");
        }
        var reloaded = Master.DB.Load_TVEpisode(library.ID, true);
        Check(reloaded.TVEpisode.Plot == library.TVEpisode.Plot && reloaded.TVEpisode.Title == library.TVEpisode.Title, "worker never saves metadata");
        Check(Directory.GetFiles(library.ShowPath).Select(Path.GetFileName).SequenceEqual(new[] { "fixture.mkv" }), "worker creates no NFO or image");
    }

    static void RunWorker(Form form, Type type, Item library, Outcome expected, string message)
    {
        using (var completed = new ManualResetEventSlim())
        {
            var worker = (BackgroundWorker)type.GetProperty("bwTVEpisodeScraper", All).GetValue(form);
            worker.WorkerReportsProgress = true;
            worker.WorkerSupportsCancellation = true;
            var progress = (ProgressChangedEventHandler)Delegate.CreateDelegate(typeof(ProgressChangedEventHandler), form,
                type.GetMethod("Scraper_ProgressChanged_TVEpisode", All));
            worker.ProgressChanged -= progress;
            var row = new DataTable();
            row.Columns.Add("Title", typeof(string));
            row.Columns.Add("idEpisode", typeof(long));
            var itemType = type.GetNestedType("ScrapeItem", BindingFlags.Public | BindingFlags.NonPublic);
            var item = Activator.CreateInstance(itemType);
            itemType.GetField("DataRow", All).SetValue(item, row.Rows.Add(library.TVEpisode.Title, library.ID));
            itemType.GetField("ScrapeModifiers", All).SetValue(item,
                new Structures.ScrapeModifiers { EpisodeNFO = true, TVEpisodeMetadataPreview = true });
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType));
            list.Add(item);
            var argsType = type.GetNestedType("Arguments", BindingFlags.NonPublic);
            var args = Activator.CreateInstance(argsType);
            argsType.GetField("ScrapeList", All).SetValue(args, list);
            argsType.GetField("ScrapeType", All).SetValue(args, Enums.ScrapeType.SingleScrape);
            argsType.GetField("ScrapeOptions", All).SetValue(args, Fields);
            RunWorkerCompletedEventArgs result = null;
            RunWorkerCompletedEventHandler handler = (sender, e) => { result = e; completed.Set(); };
            worker.RunWorkerCompleted += handler;
            worker.RunWorkerAsync(args);
            var timeout = Stopwatch.StartNew();
            while (!completed.Wait(10) && timeout.Elapsed < TimeSpan.FromSeconds(10)) Application.DoEvents();
            worker.RunWorkerCompleted -= handler;
            worker.ProgressChanged += progress;
            Check(completed.IsSet && !result.Cancelled, "real preview worker returns an outcome");
            if (result.Error != null) throw result.Error;
            Check((Outcome)result.Result == expected, "expected worker outcome " + expected);
            var status = (string)type.GetMethod("GetStatus", All).Invoke(form, null);
            Check(status.Contains(message), "nonblocking completion status distinguishes " + expected);
        }
    }

    static Item Clone(Item item) => (Item)item.CloneDeep();
    static string Field(string[] lines, string field) => lines.Single(line => line.StartsWith("field=" + field + ";"));
    static List<(string, int, EpisodeDetails)> One(EpisodeDetails value) =>
        new List<(string, int, EpisodeDetails)> { ("Probe", 1, value) };
    static string[] Describe(Item item, EpisodeDetails actual, List<(string, int, EpisodeDetails)> sources)
    {
        var type = typeof(NFO).Assembly.GetType("EmberAPI.TVEpisodeMergePreview", true);
        return (string[])type.GetMethod("Describe", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { item, actual, Fields, Master.eSettings, sources });
    }

    static EpisodeDetails Candidate(Item item, string title, string plot, string titleLanguage, string plotLanguage)
    {
        var episode = new EpisodeDetails { Title = title, Plot = plot, Season = item.TVEpisode.Season, Episode = item.TVEpisode.Episode,
            Aired = Day, ScrapedAirDate = Day, ScrapedParentIds = new UniqueidContainer(Enums.ContentType.TVShow) { TMDbId = 71912 },
            ScrapedFieldLanguages = new Dictionary<string, string> { ["Title"] = titleLanguage, ["Plot"] = plotLanguage } };
        episode.UniqueIDs.AddRange(item.TVEpisode.UniqueIDs);
        return episode;
    }

    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }

    sealed class Probe : Interfaces.ScraperModule_Data_TV
    {
        public Result Value;
        public string ModuleName => "Probe";
        public string ModuleVersion => "1";
        public bool ScraperEnabled { get; set; } = true;
        public Result Scraper_TVEpisode(ref Item item, Structures.ScrapeOptions fields) => Value;
        public Interfaces.ModuleResult_Data_TVSeason Scraper_TVSeason(ref Item item, Structures.ScrapeOptions fields) => default;
        public Interfaces.ModuleResult_Data_TVShow Scraper_TVShow(ref Item item, ref Structures.ScrapeModifiers modifiers,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions fields) => default;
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
