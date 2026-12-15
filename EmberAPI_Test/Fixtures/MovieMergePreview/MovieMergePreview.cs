using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Serialization;
using EmberAPI;
using EmberAPI.MediaContainers;
using NLog;
using NLog.Config;
using NLog.Targets;

static class MovieMergePreviewFixture
{
    static readonly Structures.ScrapeOptions Options = new Structures.ScrapeOptions
    {
        bMainTitle = true, bMainPlot = true, bMainOutline = true, bMainRating = true, bMainGenres = true
    };
    static readonly Type Preview = typeof(NFO).Assembly.GetType("EmberAPI.MovieMergePreview", true);
    static int checks;

    static void Main()
    {
        Directory.CreateDirectory(Master.SettingsPath);
        var trace = new MemoryTarget { Layout = "$" + "{message}" };
        var logging = new LoggingConfiguration();
        logging.AddRuleForAllLevels(trace);
        LogManager.Configuration = logging;
        Check(!Environment.Is64BitProcess, "x86");
        Check(!new Settings().MovieScraperMergePreview, "diagnostics opt-in");
        var first = Compare(false, false);
        var reversed = Compare(true, false);
        Check(first.SequenceEqual(reversed), "configured priority fixes the preview order");
        Has(first, "field=Title;", "reason=locked", "legacy=library", "proposed=library", "comparison=same");
        Has(first, "field=Plot;", "reason=language", "legacy=TMDB_Data@1", "proposed=OFDB_Data@2",
            "fallback:en-US", "de;size=", "comparison=different");
        Has(first, "field=Outline;", "reason=completeness", "legacy=TMDB_Data@1", "proposed=OFDB_Data@2", ";partial]");
        Has(first, "field=Genres;", "reason=provider-priority", "proposed=TMDB_Data@1", "size=2");
        Has(first, "field=Tagline;", "reason=not-requested", "comparison=skipped");
        Has(first, "field=id.imdb;", "reason=retain-existing-on-id-conflict", "distinct=3", "legacy=OFDB_Data@2", "proposed=library");
        Has(first, "field=id.tmdb;", "reason=defer-id-conflict", "distinct=2", "proposed=empty");
        Has(first, "field=rating.imdb;", "reason=provider-priority", "legacy=OFDB_Data@2", "proposed=TMDB_Data@1", "comparison=different");
        Has(first, "field=rating.trakt;", "legacy=OFDB_Data@2", "proposed=OFDB_Data@2", "comparison=same");
        var lockedRatings = Compare(false, true);
        Has(lockedRatings, "field=rating.imdb;", "reason=locked", "proposed=library", "comparison=same");
        Has(lockedRatings, "field=rating.trakt;", "reason=locked", "proposed=empty", "comparison=same");
        Check(!first.Concat(trace.Logs).Any(line => line.Contains("secret") || line.Contains("tt1111111")), "redacted diagnostic values");
        LogManager.Shutdown();
        Console.WriteLine("Passed {0} movie merge preview assertions.", checks);
    }

    static List<string> Compare(bool reverseDelivery, bool lockRatings)
    {
        Master.eSettings = new Settings
        {
            MovieLockTitle = true, MovieLockRating = lockRatings, MovieScraperTitle = true, MovieScraperPlot = true,
            MovieScraperOutline = true, MovieScraperGenre = true, MovieScraperRating = true,
            MovieScraperPlotForOutline = false, MovieScraperCleanPlotOutline = false
        };
        var item = Item();
        var sources = Candidates();
        if (reverseDelivery) sources.Reverse();
        var capture = Preview.GetMethod("TryCapture", BindingFlags.Static | BindingFlags.NonPublic);
        var preview = capture.Invoke(null, new object[] { item.Movie, item.Language, Options, sources });
        Check(preview != null, "preview captured");
        var baseline = Merge(Item(), Candidates());
        var actual = Merge(item, sources.OrderBy(s => s.Item2).ToList());
        var actualXml = Xml(actual);
        Check(actualXml == Xml(baseline), "preview does not alter serialized metadata");
        Check(!actualXml.Contains("ScrapedFieldLanguages") && !actualXml.Contains("fallback:en-US"), "transient provenance excluded from XML");
        var result = (List<string>)Preview.GetMethod("Describe", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(preview, new object[] { actual });
        Preview.GetMethod("LogComparison", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(preview, new object[] { actual });
        Check(actualXml == Xml(actual), "comparison does not mutate result");
        return result;
    }

    static Database.DBElement Item()
    {
        var item = new Database.DBElement(Enums.ContentType.Movie) { Language = "de-DE", Movie = new Movie { Title = "secret stored title" } };
        item.Movie.UniqueIDs.IMDbId = "tt1111111";
        item.Movie.Ratings.Add(Rating("imdb", 3, 10));
        return item;
    }

    static List<(string, int, Movie)> Candidates()
    {
        var a = new Movie { Title = "First title", Plot = "secret English fallback", Outline = "First outline...", Tagline = "Skip me" };
        a.ScrapedFieldLanguages = new Dictionary<string, string> { { "Plot", "fallback:en-US" } };
        a.Genres.Add("Drama");
        a.UniqueIDs.IMDbId = "tt2222222";
        a.UniqueIDs.TMDbId = 42;
        a.Ratings.Add(Rating("imdb", 7, 200));
        var b = new Movie { Title = "Second title", Plot = "secret German plot", Outline = "Complete second outline" };
        b.Genres.AddRange(new[] { "Drama", "Thriller" });
        b.UniqueIDs.IMDbId = "tt3333333";
        b.UniqueIDs.TMDbId = 43;
        b.Ratings.Add(Rating("imdb", 8, 300));
        b.Ratings.Add(Rating("trakt", 6, 100));
        return new List<(string, int, Movie)> { ("TMDB_Data", 1, a), ("OFDB_Data", 2, b) };
    }

    static RatingDetails Rating(string type, double value, int votes) =>
        new RatingDetails { Type = type, Value = value, Max = 10, Votes = votes };

    static Movie Merge(Database.DBElement item, List<(string, int, Movie)> sources) =>
        NFO.MergeDataScraperResults_Movie(item, sources.Select(s => s.Item3).ToList(), Enums.ScrapeType.SingleScrape, Options).Movie;

    static string Xml(Movie movie)
    {
        using (var output = new StringWriter())
        {
            new XmlSerializer(typeof(Movie)).Serialize(output, movie);
            return output.ToString();
        }
    }

    static void Has(IEnumerable<string> lines, string prefix, params string[] fragments)
    {
        var line = lines.Single(value => value.StartsWith(prefix, StringComparison.Ordinal));
        Check(fragments.All(line.Contains), line);
    }

    static void Check(bool test, string failure)
    {
        if (!test) throw new InvalidOperationException(failure);
        checks++;
    }
}
