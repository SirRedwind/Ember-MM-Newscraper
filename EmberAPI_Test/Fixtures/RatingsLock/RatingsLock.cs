using System;
using System.Collections.Generic;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;
using Item = EmberAPI.Database.DBElement;

static class RatingsLock
{
    static int checks;
    static int failures;

    static int Main()
    {
        Check("x86 runtime", !Environment.Is64BitProcess);
        Verify("movie", MergeMovie);
        Verify("TV show", MergeShow);
        Verify("standalone episode", (ratings, options) => MergeEpisode(ratings, options, false));
        Verify("episode during show scrape", (ratings, options) => MergeEpisode(ratings, options, true));
        Console.WriteLine("{0} assertions, {1} failures.", checks, failures);
        return failures == 0 ? 0 : 1;
    }

    static void Verify(string path, Action<List<RatingDetails>, Structures.ScrapeOptions> merge)
    {
        var fields = new Structures.ScrapeOptions { bMainRating = true, bEpisodeRating = true };
        Configure(locked: true, enabled: true);
        var ratings = Existing();
        var original = ratings.ToArray();
        merge(ratings, fields);
        Check(path + " preserves all locked entries and their order", ratings.SequenceEqual(original));
        Check(path + " preserves locked value, votes, scale and default", ratings.Any(r =>
            r.Type == "imdb" && r.Value == 5 && r.Votes == 42 && r.Max == 20 && r.IsDefault));

        Configure(locked: false, enabled: true);
        ratings = Existing();
        merge(ratings, fields);
        VerifyUpdated(path + " unlocked", ratings, expectedCount: 3);
        Check(path + " unlocked preserves an unrelated source", ratings.Any(r => r.Type == "local" && r.Value == 6));

        Configure(locked: true, enabled: true);
        ratings = new List<RatingDetails>();
        merge(ratings, fields);
        VerifyUpdated(path + " locked and initially empty", ratings, expectedCount: 2);

        Configure(locked: false, enabled: true);
        ratings = Existing();
        original = ratings.ToArray();
        merge(ratings, new Structures.ScrapeOptions());
        Check(path + " retains entries when ratings are not requested", ratings.Count == original.Length && original.All(ratings.Contains));

        Configure(locked: true, enabled: false);
        ratings = Existing();
        original = ratings.ToArray();
        merge(ratings, fields);
        Check(path + " cleanup preserves locked ratings", ratings.SequenceEqual(original));

        Configure(locked: false, enabled: false);
        ratings = Existing();
        merge(ratings, fields);
        Check(path + " cleanup clears unlocked disabled ratings", ratings.Count == 0);
    }

    static void Configure(bool locked, bool enabled)
    {
        Master.eSettings = new Settings
        {
            MovieLockRating = locked, TVLockShowRating = locked, TVLockEpisodeRating = locked,
            MovieScraperRating = enabled, TVScraperShowRating = enabled, TVScraperEpisodeRating = enabled,
            MovieScraperCleanFields = true, TVScraperCleanFields = true,
            MovieScraperRatingDefaultType = "imdb", TVScraperRatingDefaultType = "imdb"
        };
    }

    static void MergeMovie(List<RatingDetails> ratings, Structures.ScrapeOptions options)
    {
        var item = new Item(Enums.ContentType.Movie) { Movie = new Movie { Title = "Movie" } };
        item.Movie.Ratings.Items = ratings;
        var first = new Movie();
        var second = new Movie();
        AddProviderRatings(first.Ratings, second.Ratings);
        NFO.MergeDataScraperResults_Movie(item, new List<Movie> { first, second }, Enums.ScrapeType.SingleScrape, options);
    }

    static void MergeShow(List<RatingDetails> ratings, Structures.ScrapeOptions options)
    {
        var item = new Item(Enums.ContentType.TVShow) { TVShow = new TVShow { Title = "Show" } };
        item.TVShow.Ratings.Items = ratings;
        var first = new TVShow();
        var second = new TVShow();
        AddProviderRatings(first.Ratings, second.Ratings);
        NFO.MergeDataScraperResults_TV(item, new List<TVShow> { first, second }, Enums.ScrapeType.SingleScrape, options, false);
    }

    static void MergeEpisode(List<RatingDetails> ratings, Structures.ScrapeOptions options, bool wholeShow)
    {
        var item = new Item(Enums.ContentType.TVEpisode)
        {
            Filename = "episode.mkv", TVShow = new TVShow { Title = "Show" }, TVEpisode = Episode()
        };
        item.TVEpisode.Ratings.Items = ratings;
        var first = Episode();
        var second = Episode();
        AddProviderRatings(first.Ratings, second.Ratings);
        if (wholeShow)
        {
            var show = new Item(Enums.ContentType.TVShow) { TVShow = item.TVShow };
            show.Episodes.Add(item);
            var firstShow = new TVShow();
            firstShow.KnownEpisodes.Add(first);
            var secondShow = new TVShow();
            secondShow.KnownEpisodes.Add(second);
            NFO.MergeDataScraperResults_TV(show, new List<TVShow> { firstShow, secondShow }, Enums.ScrapeType.SingleScrape, options, true);
        }
        else
        {
            NFO.MergeDataScraperResults_TVEpisode_Single(ref item, new List<EpisodeDetails> { first, second }, options);
        }
    }

    static EpisodeDetails Episode() => new EpisodeDetails { Season = 1, Episode = 2, Title = "Episode" };

    static List<RatingDetails> Existing() => new List<RatingDetails>
    {
        Rating("local", 6, 11, 10), Rating("default", 7, 22, 10), Rating("imdb", 5, 42, 20, true)
    };

    static void AddProviderRatings(RatingContainer first, RatingContainer second)
    {
        first.Add(Rating("imdb", 8, 900, 10));
        second.Add(Rating("imdb", 9, 1200, 10));
        second.Add(Rating("metacritic", 75, 50, 100));
    }

    static RatingDetails Rating(string type, double value, int votes, int max, bool isDefault = false) =>
        new RatingDetails { Type = type, Value = value, Votes = votes, Max = max, IsDefault = isDefault };

    static void VerifyUpdated(string label, List<RatingDetails> ratings, int expectedCount)
    {
        Check(label + " accepts the later value, votes, scale and configured default", ratings.Any(r =>
            r.Type == "imdb" && r.Value == 9 && r.Votes == 1200 && r.Max == 10 && r.IsDefault));
        Check(label + " adds new sources and drops the legacy default", ratings.Count == expectedCount &&
            ratings.Any(r => r.Type == "metacritic" && r.Value == 75) && !ratings.Any(r => r.Type == "default"));
    }

    static void Check(string label, bool condition)
    {
        checks++;
        if (condition) return;
        failures++;
        Console.Error.WriteLine("Failed: " + label);
    }
}
