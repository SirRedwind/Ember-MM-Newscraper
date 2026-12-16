using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;
using Item = EmberAPI.Database.DBElement;

static class TVChildIdentity
{
    static readonly Structures.ScrapeOptions EpisodeFields = new Structures.ScrapeOptions { bEpisodeTitle = true, bEpisodePlot = true };
    static int checks;

    [STAThread]
    static void Main(string[] args)
    {
        var root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Check(!Environment.Is64BitProcess && File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm")), "isolated x86 database");
        Check(File.Exists(Path.Combine(root, "media", "fixture.mkv")), "disposable media fixture");
        Master.eSettings = new Settings { TVUseFrodo = true, TVEpisodeNFOFrodo = true, TVScraperEpisodePlot = true, TVScraperSeasonPlot = true };
        var logs = new NLog.Targets.MemoryTarget();
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Fatal, logs);
        NLog.LogManager.Configuration = config;
        Master.DB.Connect_MyVideos();
        try
        {
            var mode = args.Single();
            VerifySeason(mode);
            VerifyEpisode(root);
            VerifyWholeShow();
            VerifyCountryPreview();
            Check(logs.Logs.Any(line => line.Contains("[TV Child Identity]") && line.Contains("dvd=1/2.5")), "fractional DVD evidence is logged without rounding");
            Check(logs.Logs.Any(line => line.Contains("[TV Child Identity]") && line.Contains("result=ambiguous-date")), "ambiguous date reported");
            Console.WriteLine("{0}: {1} focused x86 checks passed.", mode, checks);
        }
        finally
        {
            Master.DB.Close_MyVideos();
        }
    }

    static void VerifySeason(string mode)
    {
        var season = Master.DB.Load_TVSeason(1454, true, false);
        var id = season.ID;
        var identifiers = Ids(season.TVSeason.UniqueIDs);
        var stored = season.TVSeason.Plot;
        Check(season.ShowID == 1317 && season.TVSeason.Season == 3 && !string.IsNullOrEmpty(stored), "production season and parent loaded");
        Master.eSettings.TVLockSeasonPlot = mode == "locked";
        Master.eSettings.TVLockEpisodePlot = mode != "locked";
        Master.eSettings.TVScraperCleanFields = mode == "cleanup";
        Master.eSettings.TVScraperSeasonPlot = mode != "cleanup";
        Master.eSettings.TVScraperEpisodePlot = mode == "cleanup";

        var first = new SeasonDetails { Season = 3, Plot = "First provider season plot" };
        var second = new SeasonDetails { Season = 3, Plot = "Later provider season plot" };
        var expected = mode == "locked" ? stored : mode == "cleanup" ? "" : first.Plot;
        NFO.MergeDataScraperResults_TVSeason(ref season, new List<SeasonDetails> { first, second },
            new Structures.ScrapeOptions { bSeasonPlot = true });
        Check(season.TVSeason.Plot == expected, "only the season plot controls and provider order determine the result");
        Master.DB.Save_TVSeason(ref season, false, false, false);
        var saved = Master.DB.Load_TVSeason(id, true, false);
        Check(saved.TVSeason.Season == 3 && saved.ShowID == 1317 && Ids(saved.TVSeason.UniqueIDs) == identifiers,
            "season number, parent and provider IDs persist");
        Check((saved.TVSeason.Plot ?? "") == expected, "season plot persists");
        Master.eSettings.TVScraperCleanFields = false;
        Master.eSettings.TVScraperEpisodePlot = true;
        Master.eSettings.TVLockEpisodePlot = false;
    }

    static void VerifyEpisode(string root)
    {
        var stored = Master.DB.Load_TVEpisode(633752, true);
        var originalTitle = stored.TVEpisode.Title;
        var originalIds = Ids(stored.TVEpisode.UniqueIDs);
        var coordinates = (stored.TVEpisode.Season, stored.TVEpisode.Episode, stored.TVEpisode.SubEpisode);
        Check(stored.ShowID == 1317 && coordinates.Item1 == 1 && coordinates.Item2 == 2, "production episode identity loaded");
        Check(Path.GetFullPath(stored.Filename) == Path.Combine(root, "media", "fixture.mkv"), "episode points to disposable media");

        var incoming = Candidate(2, 2.5, 2, stored.TVEpisode.Aired);
        var item = (Item)stored.CloneDeep();
        item.Ordering = Enums.EpisodeOrdering.DVD;
        MergeSingle(item, incoming);
        Check(item.TVEpisode.Title == originalTitle && Ids(item.TVEpisode.UniqueIDs) == originalIds, "fractional DVD never rounds onto integer episode");
        var byId = Candidate(2, 2.5, 2, stored.TVEpisode.Aired);
        byId.UniqueIDs.AddRange(stored.TVEpisode.UniqueIDs);
        MergeSingle(item, byId);
        Check(item.TVEpisode.Title == byId.Title && item.TVEpisode.Episode == 2 && Ids(item.TVEpisode.UniqueIDs) == originalIds,
            "shared episode IDs verify a fractional result without changing saved coordinates");
        incoming.EpisodeDVD = 2;
        item.TVEpisode.Title = originalTitle;
        MergeSingle(item, incoming);
        Check(item.TVEpisode.Title == incoming.Title, "integer DVD match works");

        item = (Item)stored.CloneDeep();
        item.Ordering = Enums.EpisodeOrdering.Absolute;
        MergeSingle(item, Candidate(42, -1, 2, ""));
        Check(item.TVEpisode.Title == incoming.Title && item.TVEpisode.Episode == 2, "absolute is independent of aired number");
        item = (Item)stored.CloneDeep();
        item.Ordering = Enums.EpisodeOrdering.DVD;
        var byDate = Candidate(42, -1, -1, stored.TVEpisode.Aired);
        byDate.SeasonDVD = -1;
        byDate.ConfirmedAirDateLookup = true;
        MergeSingle(item, byDate);
        Check(item.TVEpisode.Title == incoming.Title && item.TVEpisode.Episode == 2, "verified date can supply metadata without remapping DVD numbering");

        item = (Item)stored.CloneDeep();
        item.Ordering = Enums.EpisodeOrdering.DayOfYear;
        MergeSingle(item, Candidate(42, -1, -1, stored.TVEpisode.Aired));
        Check(item.TVEpisode.Title == incoming.Title && item.TVEpisode.Episode == 2, "unique date leaves existing episode coordinate intact");
        item = (Item)stored.CloneDeep();
        item.Ordering = Enums.EpisodeOrdering.DayOfYear;
        MergeSingle(item, Candidate(41, -1, -1, stored.TVEpisode.Aired), Candidate(42, -1, -1, stored.TVEpisode.Aired));
        Check(item.TVEpisode.Title == originalTitle, "standalone competing aired identities with the same date stay untouched");

        var conflicting = Candidate(2, -1, -1, stored.TVEpisode.Aired);
        var type = stored.TVEpisode.UniqueIDs.Items.First(id => id.ValueSpecified).Type;
        conflicting.UniqueIDs.Items.Add(new Uniqueid { Type = type, Value = "999999999" });
        conflicting.Title = "Reject wrong identity";
        var valid = Candidate(2, -1, -1, stored.TVEpisode.Aired);
        MergeSingle(stored, conflicting, valid);
        Check(stored.TVEpisode.Title == valid.Title && Ids(stored.TVEpisode.UniqueIDs) == originalIds, "same-provider ID conflict leaves a valid fallback");
        Master.DB.Save_TVEpisode(stored, false, true, false, false, false);
        var saved = Master.DB.Load_TVEpisode(stored.ID, true);
        Check(saved.TVEpisode.Title == valid.Title && saved.TVEpisode.Plot == valid.Plot, "ordinary episode metadata persists");
        Check(saved.ShowID == stored.ShowID && Ids(saved.TVEpisode.UniqueIDs) == originalIds &&
            (saved.TVEpisode.Season, saved.TVEpisode.Episode, saved.TVEpisode.SubEpisode) == coordinates,
            "episode IDs, parent, coordinates and subepisode persist");
        var nfo = Path.Combine(root, "media", "fixture.nfo");
        Check(File.Exists(nfo), "episode NFO was written to disposable media");
        var xml = XDocument.Load(nfo);
        Check(xml.Descendants("title").Any(node => node.Value == valid.Title) &&
            !xml.Descendants(nameof(EpisodeDetails.ConfirmedAirDateLookup)).Any(), "NFO persists metadata without identity diagnostics");
    }

    static void VerifyWholeShow()
    {
        const string date = "2020-01-02";
        var local = LocalEpisode(-1, date, "Local episode");
        var show = Show(Enums.EpisodeOrdering.Standard, local);
        MergeShow(show, Candidate(1, -1, -1, date), Candidate(2, -1, -1, date));
        Check(local.TVEpisode.Episode == -1 && local.TVEpisode.Title == "Local episode", "same-date provider episodes cannot claim the same file");

        local = LocalEpisode(-1, date, "Local episode");
        var second = LocalEpisode(-1, date, "Second local file");
        show = Show(Enums.EpisodeOrdering.Standard, local, second);
        MergeShow(show, Candidate(1, -1, -1, date));
        Check(local.TVEpisode.Episode == -1 && second.TVEpisode.Episode == -1, "one date cannot resolve two unnumbered file identities");

        local = LocalEpisode(-1, date, "Local episode");
        show = Show(Enums.EpisodeOrdering.Standard, local);
        MergeShow(show, Candidate(1, -1, -1, date));
        Check(local.TVEpisode.Episode == 1 && local.TVEpisode.Title == "Provider episode", "unique date resolves an unnumbered file");

        local = LocalEpisode(2, date, "Local episode");
        show = Show(Enums.EpisodeOrdering.DVD, local);
        MergeShow(show, Candidate(4, 2.5, -1, date));
        Check(local.TVEpisode.Title == "Local episode" && show.Episodes.Count == 1, "fractional DVD cannot update a neighbor or create a rounded placeholder");

        local = LocalEpisode(2, date, "Local episode");
        second = LocalEpisode(2, date, "Alternate file");
        show = Show(Enums.EpisodeOrdering.Absolute, local, second);
        MergeShow(show, Candidate(4, -1, 2, date));
        Check(local.TVEpisode.Title == "Provider episode" && second.TVEpisode.Title == "Provider episode", "verified numbered identity still updates both files");
        local.TVEpisode.Title = "Conflicting absolute number";
        MergeShow(show, Candidate(4, -1, 2, date), Candidate(5, -1, 2, date));
        Check(local.TVEpisode.Title == "Conflicting absolute number", "two aired identities cannot claim the same absolute number");
    }

    static void VerifyCountryPreview()
    {
        var mappingPath = Path.Combine(Master.SettingsPath, "Core.Mapping.Countries.xml");
        APIXML.CountryMapping = new clsXMLSimpleMapping(mappingPath);
        APIXML.CountryMapping.Mappings.Add(new SimpleMapping { Input = "US Alias", MappedTo = "United States" });
        var incoming = new TVShow();
        incoming.Countries.AddRange(new[] { "US Alias", "Poland", "US Alias", "Excluded by count limit" });
        Master.eSettings.TVScraperShowCountryLimit = 3;
        Master.eSettings.TVShowScraperApplyVerifiedMerge = true;
        var show = Show(Enums.EpisodeOrdering.Standard);
        var fields = new Structures.ScrapeOptions { bMainCountries = true };
        var type = typeof(NFO).Assembly.GetType("EmberAPI.TVShowMergePreview", true);
        var preview = type.GetMethod("TryCapture", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { show.TVShow, "en-US", fields, new List<(string, int, TVShow)> { ("TMDB", 1, incoming) } });
        Check(!File.Exists(mappingPath) && APIXML.CountryMapping.Mappings.Count == 1 && incoming.Countries.Count == 4,
            "preview capture neither changes provider data nor registers new country mappings");
        NFO.MergeDataScraperResults_TV(show, new List<TVShow> { incoming }, Enums.ScrapeType.SingleField, fields, false);
        var describe = type.GetMethod("Describe", BindingFlags.Instance | BindingFlags.NonPublic);
        var rows = (string[])describe.Invoke(preview, new object[] { show.TVShow });
        Check(rows.Any(row => row.Contains("field=Countries;") && row.Contains("legacy=TMDB@1;") && row.Contains("comparison=normalized")), "country limit, mapping and order normalize the diagnostic comparison");
        show.TVShow.Countries.Add("Unexpected");
        rows = (string[])describe.Invoke(preview, new object[] { show.TVShow });
        Check(rows.Any(row => row.Contains("field=Countries;") && row.Contains("comparison=different")), "genuine country differences remain visible");
    }

    static Item Show(Enums.EpisodeOrdering ordering, params Item[] episodes)
    {
        var show = new Item(Enums.ContentType.TVShow) { Ordering = ordering, TVShow = new TVShow() };
        show.Seasons.Add(new Item(Enums.ContentType.TVSeason) { TVSeason = new SeasonDetails { Season = -1 } });
        show.Episodes.AddRange(episodes);
        return show;
    }

    static Item LocalEpisode(int number, string date, string title) => new Item(Enums.ContentType.TVEpisode)
    {
        Filename = "fixture.mkv", TVEpisode = new EpisodeDetails { Season = 1, Episode = number, Aired = date, Title = title }
    };

    static EpisodeDetails Candidate(int aired, double dvd, int absolute, string date) => new EpisodeDetails
    {
        Season = 1, Episode = aired, SeasonDVD = 1, EpisodeDVD = dvd, EpisodeAbsolute = absolute, Aired = date,
        Title = "Provider episode", Plot = "Provider episode plot", Scrapersource = "Controlled"
    };

    static void MergeSingle(Item item, params EpisodeDetails[] candidates) =>
        NFO.MergeDataScraperResults_TVEpisode_Single(ref item, candidates.ToList(), EpisodeFields);

    static void MergeShow(Item show, params EpisodeDetails[] candidates)
    {
        var provider = new TVShow();
        provider.KnownEpisodes.AddRange(candidates);
        NFO.MergeDataScraperResults_TV(show, new List<TVShow> { provider }, Enums.ScrapeType.SingleScrape, EpisodeFields, true);
    }

    static string Ids(UniqueidContainer ids) =>
        string.Join(",", ids.Items.Select(id => id.Type + "=" + id.Value + "/" + id.IsDefault).OrderBy(id => id, StringComparer.Ordinal));

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        checks++;
    }
}
