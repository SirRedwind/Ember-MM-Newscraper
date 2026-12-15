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
        bMainTitle = true, bMainPlot = true, bMainOutline = true, bMainRating = true, bMainGenres = true,
        bMainStudios = true, bMainTrailer = true
    };
    static readonly Type Preview = typeof(NFO).Assembly.GetType("EmberAPI.MovieMergePreview", true);
    static int checks;

    static void Main()
    {
        Directory.CreateDirectory(Master.SettingsPath);
        APIXML.StudioMapping.Mappings.Add(new SimpleMapping { Input = "Studio Alias", MappedTo = "Studio" });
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
            "returned:en-US", "returned:de-DE;size=", "comparison=different");
        Has(first, "field=Outline;", "reason=completeness", "legacy=TMDB_Data@1", "proposed=OFDB_Data@2", ";partial]");
        Has(first, "field=Genres;", "reason=provider-priority", "proposed=TMDB_Data@1", "size=2");
        Has(first, "field=Tagline;", "reason=not-requested", "comparison=skipped");
        Has(first, "field=id.imdb;", "reason=retain-existing-on-id-conflict", "distinct=3", "legacy=OFDB_Data@2", "proposed=library");
        Has(first, "field=id.tmdb;", "reason=defer-id-conflict", "distinct=2", "proposed=empty");
        Has(first, "field=rating.imdb;", "reason=provider-priority", "legacy=OFDB_Data@2", "proposed=TMDB_Data@1", "comparison=different");
        Has(first, "field=rating.trakt;", "legacy=OFDB_Data@2", "proposed=OFDB_Data@2", "comparison=same");
        Has(first, "field=Studios;", "reason=studio-mapping-filter-order-limit", "comparison=normalized");
        Has(first, "field=Trailer;", "reason=configured-trailer-format", "comparison=normalized");
        Has(first, "field=rating.default;", "reason=legacy-unattributed-rating-replaced", "comparison=artifact");
        Has(first, "field=rating-designation;", "legacy=imdb", "proposed=imdb", "comparison=same");
        var lockedRatings = Compare(false, true);
        Has(lockedRatings, "field=rating.imdb;", "reason=locked", "proposed=library", "comparison=same");
        Has(lockedRatings, "field=rating.trakt;", "reason=locked", "proposed=empty", "comparison=same");
        var spanish = Compare(false, false, "es-ES", "returned:es-ES");
        Has(spanish, "field=Plot;", "reason=language", "proposed=OFDB_Data@2");
        var brazilian = Compare(false, false, "pt-BR", "returned:pt-BR", "returned:pt-PT");
        Has(brazilian, "field=Plot;", "reason=language", "proposed=OFDB_Data@2");
        var unknown = Compare(false, false, "es-ES", null, null);
        Has(unknown, "field=Plot;", "reason=provider-priority", "proposed=TMDB_Data@1", "unknown");
        var distinctTrailer = Compare(false, false, differentTrailer: true);
        Has(distinctTrailer, "field=Trailer;", "comparison=different", "legacy=derived-or-normalized");
        var differentDefault = Compare(false, false, differentDefault: true);
        Has(differentDefault, "field=rating.trakt;", "comparison=same");
        Has(differentDefault, "field=rating-designation;", "legacy=trakt", "proposed=imdb", "comparison=different");
        Check(!first.Concat(trace.Logs).Any(line => line.Contains("secret") || line.Contains("tt1111111")), "redacted diagnostic values");
        LogManager.Shutdown();
        Console.WriteLine("Passed {0} movie merge preview assertions.", checks);
    }

    static List<string> Compare(bool reverseDelivery, bool lockRatings, string language = "de-DE",
        string secondPlotLanguage = "returned:de-DE", string firstPlotLanguage = "returned:en-US",
        bool differentTrailer = false, bool differentDefault = false)
    {
        Master.eSettings = new Settings
        {
            MovieLockTitle = true, MovieLockRating = lockRatings, MovieScraperTitle = true, MovieScraperPlot = true,
            MovieScraperOutline = true, MovieScraperGenre = true, MovieScraperRating = true,
            MovieScraperPlotForOutline = false, MovieScraperCleanPlotOutline = false,
            MovieScraperStudio = true, MovieScraperStudioLimit = 1, MovieScraperTrailer = true,
            MovieScraperXBMCTrailerFormat = true, MovieScraperRatingDefaultType = "imdb"
        };
        var item = Item();
        item.Language = language;
        var sources = Candidates();
        sources[0].Item3.ScrapedFieldLanguages["Plot"] = firstPlotLanguage ?? "unknown";
        sources[1].Item3.ScrapedFieldLanguages["Plot"] = secondPlotLanguage ?? "unknown";
        if (reverseDelivery) sources.Reverse();
        var capture = Preview.GetMethod("TryCapture", BindingFlags.Static | BindingFlags.NonPublic);
        var preview = capture.Invoke(null, new object[] { item.Movie, item.Language, Options, sources });
        Check(preview != null, "preview captured");
        var baseline = Merge(Item(), Candidates());
        var actual = Merge(item, sources.OrderBy(s => s.Item2).ToList());
        var actualXml = Xml(actual);
        Check(actualXml == Xml(baseline), "preview does not alter serialized metadata");
        Check(!actualXml.Contains("ScrapedFieldLanguages") && !actualXml.Contains("returned:"), "transient provenance excluded from XML");
        if (differentTrailer)
        {
            actual.Trailer = "https://www.youtube.com/watch?v=abcdefghijk";
            actualXml = Xml(actual);
        }
        if (differentDefault)
        {
            foreach (var rating in actual.Ratings.Items) rating.IsDefault = rating.Type == "trakt";
            actualXml = Xml(actual);
        }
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
        item.Movie.Ratings.Add(Rating("default", 3, 10));
        return item;
    }

    static List<(string, int, Movie)> Candidates()
    {
        var a = new Movie { Title = "First title", Plot = "secret English fallback", Outline = "First outline...", Tagline = "Skip me" };
        a.ScrapedFieldLanguages = new Dictionary<string, string>();
        a.Studios.AddRange(new[] { "Z Studio", "Studio Alias", "Studio Alias" });
        a.Trailer = "https://www.youtube.com/watch?v=0123456789A";
        a.Genres.Add("Drama");
        a.UniqueIDs.IMDbId = "tt2222222";
        a.UniqueIDs.TMDbId = 42;
        a.Ratings.Add(Rating("imdb", 7, 200));
        var b = new Movie { Title = "Second title", Plot = "secret German plot", Outline = "Complete second outline" };
        b.ScrapedFieldLanguages = new Dictionary<string, string>();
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
