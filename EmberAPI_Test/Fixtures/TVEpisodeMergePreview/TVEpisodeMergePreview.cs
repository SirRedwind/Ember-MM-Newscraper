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
using System.Xml.Linq;
using System.Xml.Serialization;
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
    static void Main(string[] args)
    {
        var root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Check(File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm")), "isolated database");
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
            if (args.Contains("--child-parallel"))
            {
                VerifyChildParallel(item);
                Console.WriteLine("{0} targeted child parallel assertions passed.", checks);
                return;
            }
            if (args.Contains("--apply-whole-show") || args.Contains("--whole-catalog-parallel"))
            {
                VerifyWholeShowApplication(item, args.Contains("--whole-catalog-parallel"));
                Console.WriteLine("{0} targeted whole-show application assertions passed.", checks);
                return;
            }
            if (args.Contains("--provider-failure"))
            {
                VerifyProviderFailure(item);
                Console.WriteLine("{0} targeted provider failure assertions passed.", checks);
                return;
            }
            if (args.Contains("--diagnostics"))
            {
                VerifyEvaluationLogging(item);
                VerifyWholeShowDiagnostics(item);
                Console.WriteLine("{0} targeted merge diagnostic assertions passed.", checks);
                return;
            }
            if (args.Contains("--apply"))
            {
                VerifyApplication(item);
                Console.WriteLine("{0} targeted verified child merge checks passed.", checks);
                return;
            }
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

    static void VerifyChildParallel(Item episode)
    {
        var season = Master.DB.Load_TVSeason(1454, true, false);
        season.IsOnline = true;
        season.Language = "pt-BR";
        var seasonFields = new Structures.ScrapeOptions { bSeasonTitle = true, bSeasonPlot = true };
        var completed = new System.Collections.Concurrent.ConcurrentQueue<int>();
        int active=0, peak=0;
        var first = new Probe { ParallelChild = true, Value = new Result {
            Result = Candidate(episode, "Earlier episode title", ShortPlot, "returned:en", "returned:pt-BR") },
            Season = SeasonCandidate(season, "Earlier season title", ShortPlot, "returned:en") };
        var second = new Probe { ParallelChild = true, Value = new Result {
            Result = Candidate(episode, "Titulo brasileiro", FullPlot, "returned:pt-BR", "returned:pt-BR") },
            Season = SeasonCandidate(season, "Temporada brasileira", FullPlot, "returned:pt-BR") };
        Func<int, Func<bool>, bool> delay = (order, stop) =>
        {
            var running = Interlocked.Increment(ref active);
            lock (completed) peak = Math.Max(peak, running);
            try
            {
                int duration = order == 1 ? 180 : 100;
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < duration)
                {
                    if (stop != null && stop()) return false;
                    Thread.Sleep(5);
                }
                completed.Enqueue(order);
                return true;
            }
            finally { Interlocked.Decrement(ref active); }
        };
        first.ChildDelay = stop => delay(1, stop);
        second.ChildDelay = stop => delay(2, stop);
        var manager = new ModulesManager();
        manager.externalScrapersModules_Data_TV.AddRange(new[]
        {
            new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = second, ModuleOrder = 2 },
            new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = first, ModuleOrder = 1 }
        });
        Master.eSettings.TVChildScraperApplyVerifiedMerge = true;

        (Item Item,long Time,int Peak,int[] Order, Outcome Outcome) Run(Item original, bool isSeason, bool parallel, Func<bool> stop = null)
        {
            Master.eSettings.TVScraperParallel = parallel;
            int count;
            while (completed.TryDequeue(out count)) {}
            peak=0;
            var copy = Clone(original);
            stop = stop ?? (() => false);
            var timer = Stopwatch.StartNew();
            var result = isSeason
                ? manager.ScrapeData_TVSeasonWithOutcome(ref copy, seasonFields, false, stop, false, false)
                : manager.ScrapeData_TVEpisodeWithOutcome(ref copy, Fields, false, stop);
            return (copy,timer.ElapsedMilliseconds,peak,completed.ToArray(),result);
        }

        foreach (bool isSeason in new[] { false, true })
        {
            var original = isSeason ? season : episode;
            var serial = Run(original,isSeason,false);
            var parallel = Run(original,isSeason,true);
            Check(serial.Outcome == Outcome.Success && parallel.Outcome == Outcome.Success, "child retrieval succeeds in both modes");
            Check(serial.Peak == 1 && parallel.Peak == 2 && parallel.Order.SequenceEqual(new[] {2,1}), "two operations overlap and complete in reverse priority");
            string Snapshot(Item value) => isSeason
                ? string.Join("|",value.TVSeason.Title,value.TVSeason.Plot,value.TVSeason.Season,value.TVSeason.UniqueIDs.TMDbId)
                : string.Join("|",value.TVEpisode.Title,value.TVEpisode.Plot,value.TVEpisode.Season,value.TVEpisode.Episode,
                    value.TVEpisode.UniqueIDs.TMDbId,value.TVEpisode.UniqueIDs.TVDbId);
            Check(Snapshot(serial.Item) == Snapshot(parallel.Item), "serial and parallel identity and intelligent text equivalence");
            Check((isSeason ? parallel.Item.TVSeason.Plot : parallel.Item.TVEpisode.Plot) == FullPlot, "verified merge still follows priority and completeness");
            Check(parallel.Time < serial.Time, "parallel retrieval reduces controlled latency");
            Console.WriteLine("{0}: serial {1} ms, parallel {2} ms.",isSeason?"Season":"Episode",serial.Time,parallel.Time);

            Master.eSettings.TVLockEpisodePlot = Master.eSettings.TVLockSeasonPlot = true;
            var locked = Run(original,isSeason,true);
            Check((isSeason ? locked.Item.TVSeason.Plot : locked.Item.TVEpisode.Plot) ==
                (isSeason ? original.TVSeason.Plot : original.TVEpisode.Plot), "plot lock survives parallel merge");
            Master.eSettings.TVLockEpisodePlot = Master.eSettings.TVLockSeasonPlot = false;

            int cancellationRequested = 0;
            var cancelled = Run(original,isSeason,true,() =>
            {
                if (Volatile.Read(ref active)==2) Interlocked.Exchange(ref cancellationRequested,1);
                return Volatile.Read(ref cancellationRequested)!=0;
            });
            Check(cancelled.Outcome==Outcome.Cancelled && active==0 && Snapshot(cancelled.Item)==Snapshot(original),
                "cancellation drains both and leaves original metadata");
        }
        var alternate=Clone(episode);
        alternate.Ordering=Enums.EpisodeOrdering.DVD;
        Run(alternate,false,true);
        Check(peak==1,"alternate ordering falls back to serial");
        var unidentified=Clone(season);
        unidentified.TVSeason.UniqueIDs.Items.Clear();
        Run(unidentified,true,true);
        Check(peak==1,"unconfirmed season stays serial");
        Check(first.ParallelCalls==second.ParallelCalls,"each prepared pair executed exactly once per provider");
    }

    static void VerifyWholeShowApplication(Item original, bool parallelCatalog = false)
    {
        const string earlier = "English title";
        const string preferred = "Titulo brasileiro";
        var library = Master.DB.Load_TVShow_Full(original.ShowID);
        library.IsOnline = true;
        library.Language = "pt-BR";
        var missing = library.Episodes.Single(e => e.ID == 633753);
        Check(!missing.FilenameSpecified && !missing.FilenameIDSpecified, "isolated missing episode");
        var root = Path.GetFullPath(library.ShowPath);
        Check(library.Episodes.Where(e => e.FilenameSpecified).All(e => Path.GetDirectoryName(Path.GetFullPath(e.Filename)) == root.TrimEnd(Path.DirectorySeparatorChar)),
            "all file-backed episodes are disposable");

        var first = new Probe();
        var second = new Probe();
        int active = 0, peak = 0;
        var completed = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var reserveDenied = false;
        Func<int, Func<bool>, Func<IDisposable>, bool> delay = (order, stop, reserve) =>
        {
            var running = Interlocked.Increment(ref active);
            lock (completed) peak = Math.Max(peak, running);
            try
            {
                var watch = Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < (order == 1 ? 230 : 140))
                {
                    if (stop != null && stop()) return false;
                    if (order == 2 && Volatile.Read(ref active) == 2 && reserve != null)
                    {
                        using (var lease = reserve())
                            reserveDenied |= lease == null;
                    }
                    Thread.Sleep(5);
                }
                completed.Enqueue(order);
                return true;
            }
            finally { Interlocked.Decrement(ref active); }
        };
        if (parallelCatalog)
        {
            first.CatalogEnabled = second.CatalogEnabled = true;
            first.CatalogLead = true;
            first.CatalogDelay = (stop, reserve) => delay(1, stop, reserve);
            second.CatalogDelay = (stop, reserve) => delay(2, stop, reserve);
        }
        var manager = new ModulesManager();
        manager.externalScrapersModules_Data_TV.AddRange(new[]
        {
            new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = second, ModuleOrder = 2 },
            new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = first, ModuleOrder = 1 }
        });
        Master.eSettings.TVLockEpisodeRating = true;

        TVShow Source(string title, string plot, string language, bool uncertain, bool wrongParent)
        {
            var source = new TVShow { Scrapersource = language };
            source.UniqueIDs.AddRange(library.TVShow.UniqueIDs);
            var fileEpisode = Candidate(original, title, plot, uncertain ? "requested:pt-BR" : "returned:" + language,
                uncertain ? "requested:pt-BR" : "returned:pt-BR");
            fileEpisode.ScrapedParentIds = wrongParent ? new UniqueidContainer(Enums.ContentType.TVShow) { TMDbId = 99 } : null;
            var absentEpisode = Candidate(missing, title, plot, "returned:" + language, "returned:pt-BR");
            absentEpisode.Aired = missing.TVEpisode.Aired;
            absentEpisode.ScrapedParentIds = null;
            source.KnownEpisodes.AddRange(new[] { fileEpisode, absentEpisode });
            return source;
        }

        Item Merge(bool apply, bool locked = false, bool uncertain = false, bool wrongParent = false, bool cancel = false,
            bool useParallel = false, Enums.EpisodeOrdering ordering = Enums.EpisodeOrdering.Standard,
            bool unidentified = false, bool reversePriority = false)
        {
            Master.eSettings.TVChildScraperApplyVerifiedMerge = apply;
            Master.eSettings.TVScraperParallel = useParallel;
            Master.eSettings.TVLockEpisodePlot = locked;
            Master.eSettings.TVLockEpisodeTitle = locked;
            first.ShowValue = Source(earlier, ShortPlot, "en", false, false);
            second.ShowValue = Source(preferred, FullPlot, "pt-BR", uncertain, wrongParent);
            var show = Clone(library);
            show.Ordering = ordering;
            if (unidentified) show.TVShow.UniqueIDs.TVDbId = -1;
            manager.externalScrapersModules_Data_TV.Single(m => m.ProcessorModule == first).ModuleOrder = reversePriority ? 2 : 1;
            manager.externalScrapersModules_Data_TV.Single(m => m.ProcessorModule == second).ModuleOrder = reversePriority ? 1 : 2;
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true, EpisodeNFO = true, withEpisodes = true };
            var firstBefore = first.ShowCalls;
            var secondBefore = second.ShowCalls;
            var fields = Fields;
            Trace.Logs.Clear();
            int ignored;
            while (completed.TryDequeue(out ignored)) {}
            peak = 0;
            int cancellationRequested = 0;
            var outcome = manager.ScrapeData_TVShowWithOutcome(ref show, ref modifiers, Enums.ScrapeType.SingleScrape, fields, false,
                () =>
                {
                    if (cancel && (useParallel ? Volatile.Read(ref active) == 2 : second.ShowCalls > secondBefore))
                        Interlocked.Exchange(ref cancellationRequested, 1);
                    return Volatile.Read(ref cancellationRequested) != 0;
                });
            Check(outcome == (cancel ? Outcome.Cancelled : Outcome.Success), "whole-show outcome");
            Check(first.ShowCalls == firstBefore + 1 && second.ShowCalls == secondBefore + 1 &&
                first.EpisodeCalls == 0 && second.EpisodeCalls == 0, "only the configured whole-show requests run");
            return show;
        }

        EpisodeDetails FileEpisode(Item show) => show.Episodes.Single(e => e.ID == original.ID).TVEpisode;
        var baseline = Merge(false);
        Check(FileEpisode(baseline).Title == earlier && FileEpisode(baseline).Plot == ShortPlot, "opt-out follows legacy");
        var serialClock = Stopwatch.StartNew();
        var serial = Merge(true);
        serialClock.Stop();
        var parallelClock = Stopwatch.StartNew();
        var accepted = parallelCatalog ? Merge(true, useParallel: true) : serial;
        parallelClock.Stop();
        if (parallelCatalog)
        {
            string Snapshot(Item item) => string.Join("\n", item.Episodes.Select(e => string.Join("|",
                e.ID, e.FilenameSpecified, e.TVEpisode.Season, e.TVEpisode.Episode, e.TVEpisode.UniqueIDs.TMDbId,
                e.TVEpisode.UniqueIDs.TVDbId, e.TVEpisode.Title, e.TVEpisode.Plot, e.TVEpisode.Aired,
                string.Join(",", e.TVEpisode.Ratings.Items.Select(r => $"{r.Type}:{r.Value}:{r.Max}:{r.Votes}:{r.IsDefault}")))));
            Check(Snapshot(serial) == Snapshot(accepted), "whole-show serial and parallel episode metadata equivalent");
            Check(peak == 2 && completed.SequenceEqual(new[] { 2, 1 }) && reserveDenied, "providers overlap without an additional slot and complete in reverse priority");
            Check(parallelClock.ElapsedMilliseconds < serialClock.ElapsedMilliseconds, "parallel catalog retrieval reduces controlled latency");
            Console.WriteLine("Whole-show catalog serial {0} ms, parallel {1} ms.", serialClock.ElapsedMilliseconds, parallelClock.ElapsedMilliseconds);
        }
        Check(FileEpisode(accepted).Title == preferred && FileEpisode(accepted).Plot == FullPlot, "verified language and completeness apply in whole-show mode");
        Check(Trace.Logs.Any(line => line.StartsWith("[TV Whole-Show Episode Merge Evaluation]") && line.Contains("proposals=2; replacements=2")), "one aggregate reports applied text");
        var legacyMissing = baseline.Episodes.Single(e => e.ID == missing.ID);
        var savedMissing = accepted.Episodes.Single(e => e.ID == missing.ID);
        Check(!savedMissing.FilenameSpecified && savedMissing.TVEpisode.Title == legacyMissing.TVEpisode.Title &&
            savedMissing.TVEpisode.Plot == legacyMissing.TVEpisode.Plot, "missing row follows legacy");
        var lockedEpisode = FileEpisode(Merge(true, locked: true, useParallel: parallelCatalog));
        Check(lockedEpisode.Title == original.TVEpisode.Title && lockedEpisode.Plot == original.TVEpisode.Plot, "both text locks preserve stored values");
        foreach (var episode in new[] { FileEpisode(Merge(true, uncertain: true, useParallel: parallelCatalog)), FileEpisode(Merge(true, wrongParent: true, useParallel: parallelCatalog)) })
            Check(episode.Title == earlier && episode.Plot == ShortPlot, "uncertain language or conflicting parent retains legacy text");
        var cancelled = FileEpisode(Merge(true, cancel: true, useParallel: parallelCatalog));
        Check(cancelled.Title == original.TVEpisode.Title && cancelled.Plot == original.TVEpisode.Plot, "cancelled whole-show operation keeps stored text");
        if (parallelCatalog)
        {
            Check(active == 0 && peak == 2, "cancellation drains both catalog operations");
            foreach (var ordering in new[] { Enums.EpisodeOrdering.DVD, Enums.EpisodeOrdering.Absolute, Enums.EpisodeOrdering.DayOfYear })
            {
                Merge(true, useParallel: true, ordering: ordering);
                Check(peak == 1 && !Trace.Logs.Any(line => line.Contains("Fetching episode catalogs concurrently")), "alternate ordering stays serial");
            }
            Merge(true, useParallel: true, unidentified: true);
            Check(peak == 1, "unconfirmed parent stays serial");
            Merge(true, useParallel: true, reversePriority: true);
            Check(peak == 1 && completed.SequenceEqual(new[] { 2, 1 }), "dependent reverse provider order stays serial");
        }

        Master.eSettings.TVUseFrodo = true;
        Master.eSettings.TVShowNFOFrodo = true;
        Master.eSettings.TVEpisodeNFOFrodo = true;
        Master.DB.Save_TVShow(ref accepted, false, true, false, true);
        var reloaded = Master.DB.Load_TVEpisode(original.ID, true);
        var reloadedMissing = Master.DB.Load_TVEpisode(missing.ID, true);
        Check(reloaded.TVEpisode.Title == preferred && reloaded.TVEpisode.Plot == FullPlot &&
            reloaded.TVEpisode.UniqueIDs.TMDbId == original.TVEpisode.UniqueIDs.TMDbId &&
            reloaded.TVEpisode.UniqueIDs.TVDbId == original.TVEpisode.UniqueIDs.TVDbId &&
            reloaded.TVEpisode.Season == original.TVEpisode.Season && reloaded.TVEpisode.Episode == original.TVEpisode.Episode,
            "serial show save persists text and retains the file-backed identity");
        Check(!reloadedMissing.FilenameSpecified && !reloadedMissing.FilenameIDSpecified &&
            reloadedMissing.TVEpisode.Title == legacyMissing.TVEpisode.Title && reloadedMissing.TVEpisode.Plot == legacyMissing.TVEpisode.Plot,
            "serial show save retains the missing row and legacy text");
        string Ratings(EpisodeDetails episode) => string.Join("|", episode.Ratings.Items.Select(r => $"{r.Type}:{r.Value}:{r.Max}:{r.Votes}:{r.IsDefault}"));
        Check(Ratings(reloaded.TVEpisode) == Ratings(original.TVEpisode), "episode ratings survive serial persistence");
        var nfo = XDocument.Load(Path.ChangeExtension(original.Filename, ".nfo"));
        Check(nfo.Descendants("title").Any(x => x.Value == preferred) && nfo.Descendants("plot").Any(x => x.Value == FullPlot),
            "serial show save updates the disposable episode NFO");
    }

    static void VerifyProviderFailure(Item original)
    {
        const string legacyTitle = "Provider episode title";
        const string preferredTitle = "Titulo brasileiro";
        var primary = new Probe { Value = new Result { Result = Candidate(original, legacyTitle, ShortPlot, "returned:en", "returned:pt-BR") } };
        var secondary = new Probe { Value = new Result { Result = Candidate(original, preferredTitle, FullPlot, "returned:pt-BR", "returned:pt-BR") } };
        var unavailable = new Probe { Value = new Result { RetrievalFailed = true } };
        var manager = new ModulesManager();
        manager.externalScrapersModules_Data_TV.AddRange(new[]
        {
            new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = primary, ModuleOrder = 1 },
            new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = secondary, ModuleOrder = 2 },
            new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = unavailable, ModuleOrder = 3 }
        });
        Master.eSettings.TVChildScraperApplyVerifiedMerge = true;

        Item Scrape(Outcome expected, string status, int replacements)
        {
            Trace.Logs.Clear();
            var item = Clone(original);
            Check(manager.ScrapeData_TVEpisodeWithOutcome(ref item, Fields, false) == expected, "episode outcome " + expected);
            var log = Trace.Logs.Single(line => line.StartsWith("[TV Episode Merge Evaluation]"));
            Check(log.Contains("result=" + status) && log.Contains("replacements=" + replacements), "evaluation status " + status);
            return item;
        }

        var accepted = Scrape(Outcome.Success, "evaluated", 2);
        Check(Trace.Logs.Any(line => line.Contains("unavailable-providers=1")), "empty failure is visible");
        Check(accepted.TVEpisode.Title == preferredTitle && accepted.TVEpisode.Plot == FullPlot, "two confirmed providers still contribute verified text");

        Master.eSettings.TVLockEpisodeTitle = true;
        Master.eSettings.TVLockEpisodePlot = true;
        var locked = Scrape(Outcome.Success, "evaluated", 0);
        Check(locked.TVEpisode.Title == original.TVEpisode.Title && locked.TVEpisode.Plot == original.TVEpisode.Plot, "both text locks remain effective");
        Master.eSettings.TVLockEpisodeTitle = false;
        Master.eSettings.TVLockEpisodePlot = false;

        secondary.Value.Result.ScrapedFieldLanguages["Title"] = "requested:pt-BR";
        secondary.Value.Result.ScrapedFieldLanguages["Plot"] = "requested:pt-BR";
        var uncertain = Scrape(Outcome.Success, "evaluated", 0);
        Check(uncertain.TVEpisode.Title == legacyTitle && uncertain.TVEpisode.Plot == ShortPlot, "request locale cannot establish a verified replacement");
        secondary.Value.Result.ScrapedFieldLanguages["Title"] = "returned:pt-BR";
        secondary.Value.Result.ScrapedFieldLanguages["Plot"] = "returned:pt-BR";

        secondary.Value.Result.ScrapedParentIds.TMDbId = 999;
        var conflict = Scrape(Outcome.Success, "evaluated", 0);
        Check(conflict.TVEpisode.Title == legacyTitle && conflict.TVEpisode.Plot == ShortPlot, "provider parent conflict preserves legacy output");
        secondary.Value.Result.ScrapedParentIds.TMDbId = 71912;

        unavailable.Value.Result = Candidate(original, "Partial response", FullPlot, "returned:pt-BR", "returned:pt-BR");
        var partial = Scrape(Outcome.Success, "skipped-provider-failure", 0);
        Check(partial.TVEpisode.Title == legacyTitle && partial.TVEpisode.Plot == ShortPlot, "failed partial metadata cannot participate in verified merging");

        unavailable.Value = new Result { RetrievalFailed = true, breakChain = true };
        Scrape(Outcome.Success, "skipped-provider-failure", 0);

        unavailable.Value = new Result { RetrievalFailed = true, Cancelled = true };
        var cancelled = Scrape(Outcome.Cancelled, "skipped-cancelled", 0);
        Check(cancelled.TVEpisode.Title == original.TVEpisode.Title && cancelled.TVEpisode.Plot == original.TVEpisode.Plot, "cancellation prevents merge");

        primary.Value = secondary.Value = unavailable.Value = new Result { RetrievalFailed = true };
        Scrape(Outcome.RetrievalFailed, "skipped-insufficient-candidates", 0);
    }

    static void VerifyEvaluationLogging(Item original)
    {
        var season = Master.DB.Load_TVSeason(1454, true, false);
        season.IsOnline = true;
        season.Language = "pt-BR";
        var first = new Probe
        {
            Value = new Result { Result = Candidate(original, "Provider episode title", ShortPlot, "requested:en", "requested:pt-BR") },
            Season = SeasonCandidate(season, "Provider season title", ShortPlot, "requested:en")
        };
        first.Season.ScrapedFieldLanguages["Plot"] = "requested:pt-BR";
        var second = new Probe
        {
            Value = new Result { Result = Candidate(original, "Localized title", FullPlot, "requested:pt-BR", "requested:pt-BR") },
            Season = SeasonCandidate(season, "Localized season title", FullPlot, "requested:pt-BR")
        };
        second.Season.ScrapedFieldLanguages["Plot"] = "requested:pt-BR";
        var manager = new ModulesManager();
        manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = first, ModuleOrder = 1 });
        Master.eSettings.TVChildScraperApplyVerifiedMerge = true;
        var seasonFields = new Structures.ScrapeOptions { bSeasonTitle = true, bSeasonPlot = true };
        (Item Episode, Item Season) Scrape(string expected)
        {
            Trace.Logs.Clear();
            var e = Clone(original);
            var s = Clone(season);
            Check(manager.ScrapeData_TVEpisodeWithOutcome(ref e, Fields, false) == Outcome.Success, "standalone episode legacy result");
            Check(manager.ScrapeData_TVSeasonWithOutcome(ref s, seasonFields, false, null, false, false) == Outcome.Success, "standalone season legacy result");
            foreach (var type in new[] { "Episode", "Season" })
            {
                var line = Trace.Logs.Single(row => row.StartsWith("[TV " + type + " Merge Evaluation]"));
                Check(line.Contains("result=" + expected) && line.Contains("replacements=0"), "explicit " + type + " evaluation outcome");
            }
            return (e, s);
        }
        Scrape("skipped-insufficient-candidates");
        manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = second, ModuleOrder = 2 });
        var unlocked = Scrape("evaluated");
        Check(unlocked.Episode.TVEpisode.Plot == ShortPlot && unlocked.Season.TVSeason.Plot == ShortPlot &&
            Trace.Logs.Any(line => line.Contains("uncertain-language:2")), "request-only evidence logs zero and keeps provider priority");
        Master.eSettings.TVLockSeasonPlot = true;
        Master.eSettings.TVLockEpisodePlot = true;
        var locked = Scrape("evaluated");
        Check(locked.Episode.TVEpisode.Plot == original.TVEpisode.Plot && locked.Season.TVSeason.Plot == season.TVSeason.Plot &&
            Trace.Logs.Count(line => line.Contains("locked:1")) == 2, "locked fields remain unchanged and counted");
        Master.eSettings.TVLockSeasonPlot = false;
        Master.eSettings.TVLockEpisodePlot = false;
    }

    static void VerifyWholeShowDiagnostics(Item original)
    {
        (Item Show, string Summary) Merge(bool diagnostics, bool locked = false, bool conflict = false)
        {
            Master.eSettings.TVShowScraperMergePreview = diagnostics;
            Master.eSettings.TVLockEpisodePlot = locked;
            var library = new TVShow { Title = original.TVShow.Title };
            library.UniqueIDs.AddRange(original.TVShow.UniqueIDs);
            var show = new Item(Enums.ContentType.TVShow) { TVShow = library, Language = "pt-BR", Ordering = Enums.EpisodeOrdering.Standard };
            show.Seasons.Add(new Item(Enums.ContentType.TVSeason) { TVSeason = new SeasonDetails { Season = -1 } });
            var confirmed = Clone(original);
            var unknown = Clone(original);
            unknown.TVEpisode.Episode = 3;
            unknown.TVEpisode.UniqueIDs.Items.Clear();
            show.Episodes.AddRange(new[] { confirmed, unknown });

            TVShow Source(string name, string title, string plot, string language, bool wrongChild)
            {
                var candidate = new TVShow { Scrapersource = name };
                candidate.UniqueIDs.AddRange(library.UniqueIDs);
                var known = Candidate(original, title, plot, language, "returned:pt-BR");
                known.ScrapedParentIds = null;
                if (wrongChild) known.UniqueIDs.TMDbId = 99;
                var unmatched = Candidate(original, "Unknown", plot, language, language);
                unmatched.Episode = 3;
                var missing = Candidate(original, "Missing", plot, language, language);
                missing.Episode = 4;
                candidate.KnownEpisodes.AddRange(new[] { known, unmatched, missing });
                return candidate;
            }
            Trace.Logs.Clear();
            NFO.MergeDataScraperResults_TV(show,
                new List<TVShow> { Source("First", "English title", ShortPlot, "returned:en", false),
                                   Source("Second", "Titulo brasileiro", FullPlot, "returned:pt-BR", conflict) },
                Enums.ScrapeType.SingleScrape, Fields, true);
            var summary = Trace.Logs.SingleOrDefault(line => line.StartsWith("[TV Whole-Show Episode Merge Preview]"));
            return (show, summary);
        }
        var baseline = Merge(false);
        var compared = Merge(true);
        string Snapshot(Item show) => string.Join("|", show.Episodes.Select(item =>
            item.TVEpisode.Episode + ":" + item.TVEpisode.Title + ":" + item.TVEpisode.Plot + ":" + item.TVEpisode.UniqueIDs.TMDbId));
        Check(baseline.Summary == null && Snapshot(baseline.Show) == Snapshot(compared.Show), "diagnostics leave matched and missing output unchanged");
        Check(compared.Summary.Contains("evaluated=1; skipped=1; proposals=2; replacements=0"), "only confirmed file-backed match contributes proposals");
        var locked = Merge(true, locked: true);
        Check(locked.Summary.Contains("proposals=1; replacements=0") && locked.Summary.Contains("locked:1") &&
            locked.Show.Episodes[0].TVEpisode.Plot == original.TVEpisode.Plot, "bulk diagnostics respect plot lock and never apply proposals");
        var conflict = Merge(true, conflict: true);
        Check(conflict.Summary.Contains("proposals=0; replacements=0") && conflict.Summary.Contains("identity-conflict"), "conflicting scoped ID suppresses bulk proposals");
    }

    static void VerifyApplication(Item original)
    {
        var serializer = new XmlSerializer(typeof(Settings));
        using (var old = new StringReader("<Settings />"))
            Check(!((Settings)serializer.Deserialize(old)).TVChildScraperApplyVerifiedMerge, "existing profiles default off");
        using (var options = new StringReader("<Settings><TVChildScraperApplyVerifiedMerge>true</TVChildScraperApplyVerifiedMerge></Settings>"))
        {
            var saved = (Settings)serializer.Deserialize(options);
            Check(saved.TVChildScraperApplyVerifiedMerge && !saved.TVShowScraperApplyVerifiedMerge, "independent opt-in persists");
        }
        var season = Master.DB.Load_TVSeason(1454, true, false);
        season.IsOnline = true;
        season.Language = "pt-BR";
        const string earlier = "English title";
        const string later = "Titulo brasileiro";
        var primary = new Probe { Value = new Result { Result = Candidate(original, earlier, ShortPlot, "returned:en", "returned:pt-BR") },
            Season = SeasonCandidate(season, earlier, ShortPlot, "returned:en") };
        var secondary = new Probe { Value = new Result { Result = Candidate(original, later, FullPlot, "returned:pt-BR", "returned:pt-BR") },
            Season = SeasonCandidate(season, later, FullPlot, "returned:pt-BR") };
        var manager = new ModulesManager();
        manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV
            { ProcessorModule = secondary, ModuleOrder = 2 });
        manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV
            { ProcessorModule = primary, ModuleOrder = 1 });
        var seasonFields = new Structures.ScrapeOptions { bSeasonTitle = true, bSeasonPlot = true };

        (Item Episode, Item Season) Merge(bool preview = false)
        {
            var e = Clone(original);
            var s = Clone(season);
            Check(manager.ScrapeData_TVEpisodeWithOutcome(ref e, Fields, false, () => false, preview) == Outcome.Success, "episode coordinator succeeded");
            Check(manager.ScrapeData_TVSeasonWithOutcome(ref s, seasonFields, false, () => false, false, preview) == Outcome.Success, "season coordinator succeeded");
            return (e, s);
        }
        void VerifyText((Item Episode, Item Season) result, string title, string plot)
        {
            Check(result.Episode.TVEpisode.Title == title && result.Episode.TVEpisode.Plot == plot, "episode text followed policy");
            Check(result.Season.TVSeason.Title == title && result.Season.TVSeason.Plot == plot, "season text followed policy");
        }

        VerifyText(Merge(), earlier, ShortPlot);
        Master.eSettings.TVChildScraperApplyVerifiedMerge = true;
        var preview = Merge(true);
        Check(preview.Episode.TVEpisode.Plot == original.TVEpisode.Plot && preview.Season.TVSeason.Plot == season.TVSeason.Plot,
            "preview commands cannot apply even when opt-in is enabled");
        Master.eSettings.TVLockEpisodePlot = true;
        Master.eSettings.TVLockSeasonPlot = true;
        var locked = Merge();
        Check(locked.Episode.TVEpisode.Plot == original.TVEpisode.Plot && locked.Season.TVSeason.Plot == season.TVSeason.Plot, "both plot locks preserved");
        Master.eSettings.TVLockEpisodePlot = false;
        Master.eSettings.TVLockSeasonPlot = false;
        secondary.Value.Result.ScrapedFieldLanguages["Title"] = "requested:pt-BR";
        secondary.Season.ScrapedFieldLanguages["Title"] = "requested:pt-BR";
        secondary.Value.Result.Plot = "A different plot that cannot complete the original excerpt.";
        secondary.Season.Plot = secondary.Value.Result.Plot;
        VerifyText(Merge(), earlier, ShortPlot);
        secondary.Value.Result.ScrapedFieldLanguages["Title"] = "returned:pt-BR";
        secondary.Season.ScrapedFieldLanguages["Title"] = "returned:pt-BR";
        secondary.Value.Result.Plot = FullPlot;
        secondary.Season.Plot = FullPlot;
        secondary.Value.Result.ScrapedParentIds.TMDbId = 100;
        secondary.Season.ScrapedParentIds.TMDbId = 100;
        VerifyText(Merge(), earlier, ShortPlot);
        secondary.Value.Result.ScrapedParentIds.TMDbId = 71912;
        secondary.Season.ScrapedParentIds.TMDbId = 71912;
        var positive = Merge();
        VerifyText(positive, later, FullPlot);

        Master.eSettings.TVUseFrodo = true;
        Master.eSettings.TVEpisodeNFOFrodo = true;
        var episodeToSave = positive.Episode;
        var seasonToSave = positive.Season;
        Master.DB.Save_TVEpisode(episodeToSave, false, true, false, false, false);
        Master.DB.Save_TVSeason(ref seasonToSave, false, false, false);
        var reloaded = (Episode: Master.DB.Load_TVEpisode(original.ID, true), Season: Master.DB.Load_TVSeason(season.ID, true, false));
        VerifyText(reloaded, later, FullPlot);
        Check(reloaded.Episode.TVEpisode.UniqueIDs.TMDbId == original.TVEpisode.UniqueIDs.TMDbId &&
            reloaded.Episode.TVEpisode.Episode == original.TVEpisode.Episode &&
            reloaded.Season.TVSeason.UniqueIDs.TMDbId == season.TVSeason.UniqueIDs.TMDbId &&
            reloaded.Season.TVSeason.Season == season.TVSeason.Season, "episode and season IDs and coordinates persist");
        var nfo = XDocument.Load(Path.ChangeExtension(original.Filename, ".nfo"));
        Check(nfo.Descendants("title").Any(tag => tag.Value == later) && nfo.Descendants("plot").Any(tag => tag.Value == FullPlot),
            "episode text persisted through the normal NFO writer");
    }

    static SeasonDetails SeasonCandidate(Item item, string title, string plot, string evidence)
    {
        var result = new SeasonDetails { Title = title, Plot = plot, Season = item.TVSeason.Season,
            ScrapedParentIds = new UniqueidContainer(Enums.ContentType.TVShow) { TMDbId = 71912 },
            ScrapedFieldLanguages = new Dictionary<string, string> { ["Title"] = evidence, ["Plot"] = "returned:pt-BR" } };
        result.UniqueIDs.AddRange(item.TVSeason.UniqueIDs);
        return result;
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
            row.Columns.Add("Season", typeof(int)).DefaultValue = 1;
            row.Columns.Add("Episode", typeof(int)).DefaultValue = 2;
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
            var report = type.GetField("_scrapeReport", All);
            report.SetValue(form, Activator.CreateInstance(report.FieldType, All, null,
                new object[] { Enums.ContentType.TVEpisode, Enums.ScrapeType.SingleScrape }, null));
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

    sealed class Probe : Interfaces.ScraperModule_Data_TV, Interfaces.TVEpisodeMetadataByConfirmedId, Interfaces.TVSeasonMetadataByConfirmedId,
        Interfaces.TVShowEpisodeCatalogByConfirmedId
    {
        public Result Value;
        public SeasonDetails Season;
        public TVShow ShowValue;
        public int ShowCalls;
        public int EpisodeCalls;
        public bool ParallelChild;
        public int ParallelCalls;
        public Func<Func<bool>, bool> ChildDelay;
        public bool CatalogEnabled, CatalogLead;
        public Func<Func<bool>, Func<IDisposable>, bool> CatalogDelay;
        public bool CanLeadEpisodeCatalogBatch => CatalogLead;
        public string ModuleName => "Probe";
        public string ModuleVersion => "1";
        public bool ScraperEnabled { get; set; } = true;
        public Result Scraper_TVEpisode(ref Item item, Structures.ScrapeOptions fields) { EpisodeCalls++; ChildDelay?.Invoke(null); return Value; }
        public Interfaces.ModuleResult_Data_TVSeason Scraper_TVSeason(ref Item item, Structures.ScrapeOptions fields)
        {
            ChildDelay?.Invoke(null);
            return new Interfaces.ModuleResult_Data_TVSeason { Result = Season };
        }
        public Func<Result> PrepareConfirmedEpisodeFetch(Item item, Structures.ScrapeOptions options, Func<bool> cancellationPending)
        {
            if (!ParallelChild || item.Ordering != Enums.EpisodeOrdering.Standard || item.TVEpisode.UniqueIDs.TMDbId<=0) return null;
            return () => { Interlocked.Increment(ref ParallelCalls); return ChildDelay(cancellationPending) ? Value : new Result { Cancelled=true }; };
        }
        public Func<Interfaces.ModuleResult_Data_TVSeason> PrepareConfirmedSeasonFetch(Item item, Structures.ScrapeOptions options, Func<bool> cancellationPending)
        {
            if (!ParallelChild || item.TVSeason.UniqueIDs.TMDbId<=0) return null;
            return () => { Interlocked.Increment(ref ParallelCalls); return ChildDelay(cancellationPending)
                ? new Interfaces.ModuleResult_Data_TVSeason { Result=Season } : new Interfaces.ModuleResult_Data_TVSeason { Cancelled=true }; };
        }
        public Interfaces.ModuleResult_Data_TVShow Scraper_TVShow(ref Item item, ref Structures.ScrapeModifiers modifiers,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions fields)
        {
            Interlocked.Increment(ref ShowCalls);
            CatalogDelay?.Invoke(null, null);
            return new Interfaces.ModuleResult_Data_TVShow { Result = ShowValue };
        }
        public Func<Interfaces.ModuleResult_Data_TVShow> PrepareConfirmedEpisodeCatalogFetch(UniqueidContainer ids, string language,
            Structures.ScrapeModifiers modifiers, Structures.ScrapeOptions options, Func<bool> cancellationPending, Func<IDisposable> tryReserveSecondRequest)
        {
            if (!CatalogEnabled) return null;
            return () =>
            {
                Interlocked.Increment(ref ShowCalls);
                return CatalogDelay(cancellationPending, tryReserveSecondRequest)
                    ? new Interfaces.ModuleResult_Data_TVShow { Result = ShowValue }
                    : new Interfaces.ModuleResult_Data_TVShow { Cancelled = true };
            };
        }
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
