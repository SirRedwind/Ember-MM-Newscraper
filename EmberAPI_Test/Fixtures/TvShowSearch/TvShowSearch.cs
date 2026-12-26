using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmberAPI;
using EmberAPI.MediaContainers;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

// The TVDB search by show name: TMDb finds the shows, their TVDB IDs come with them. "--live" asks the real service.
static class TvShowSearch
{
    static int checks, failed;
    static Type search;
    static readonly List<string> requests = new List<string>();

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    sealed class Found
    {
        public List<TVShow> Matches;
        public TVShow Best;
        public bool Single;
        public string Ids { get { return string.Join(",", Matches.Select(m => m.UniqueIDs.TVDbId)); } }
    }

    static Found Read(object result)
    {
        var type = result.GetType();
        return new Found
        {
            Matches = ((IEnumerable)type.GetProperty("Matches").GetValue(result)).Cast<TVShow>().ToList(),
            Best = (TVShow)type.GetProperty("BestMatch").GetValue(result),
            Single = (bool)type.GetProperty("IsSingle").GetValue(result)
        };
    }

    static Found Find(string title, Func<string, string> answer, int milliseconds = 5000, Func<string, int> imdb = null)
    {
        requests.Clear();
        Func<string, CancellationToken, Task<byte[]>> request = async (query, token) =>
        {
            lock (requests) requests.Add(query);
            string text = answer(query);
            await Task.Delay(20); // real answers arrive together, on other threads
            if (text == null) throw new HttpRequestException("test");
            if (text == "wait") await Task.Delay(-1, token);
            return Encoding.UTF8.GetBytes(text);
        };
        Func<string, int> byImdb = imdb ?? (id => id == "tt0000005" ? 5005 : -1);
        var method = search.GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Single(m => m.Name == "Find" && m.GetParameters().Length == 5);
        return Read(method.Invoke(null, new object[] { title, "de", byImdb, TimeSpan.FromMilliseconds(milliseconds), request }));
    }

    static string Page(params string[] shows) { return "{\"page\":1,\"results\":[" + string.Join(",", shows) + "],\"total_pages\":1}"; }

    static string Show(int id, string name, string date) { return "{\"id\":" + id + ",\"name\":\"" + name + "\",\"original_name\":\"Original " + id + "\",\"first_air_date\":" + (date == null ? "null" : "\"" + date + "\"") + "}"; }

    static Func<string, string> Service(string page, Dictionary<int, string> ids)
    {
        return query => query.StartsWith("search/") ? page : ids[int.Parse(query.Split('/')[1])];
    }

    static void Offline()
    {
        var ids = new Dictionary<int, string>
        {
            { 1, "{\"id\":1,\"tvdb_id\":1001,\"imdb_id\":\"tt0000001\"}" }, { 2, "{\"id\":2,\"tvdb_id\":null,\"imdb_id\":null}" },
            { 3, "{\"id\":3,\"tvdb_id\":1003}" }, { 4, null }, { 5, "{\"id\":5,\"tvdb_id\":null,\"imdb_id\":\"tt0000005\"}" }, { 6, "{\"id\":6,\"tvdb_id\":1001}" }
        };
        var found = Find("Größe & Co", Service(Page(Show(1, "One", "2011-04-17"), Show(3, "", null)), ids));
        Check(found.Ids == "1001,1003" && found.Best.UniqueIDs.TVDbId == 1001 && !found.Single, "both shows are found in order: " + found.Ids);
        Check(found.Matches[0].Title == "One" && found.Matches[0].Premiered == "2011", "title and year are shown");
        Check(found.Matches[1].Title == "Original 3" && found.Matches[1].Premiered == "", "a show without name and date");
        Check(requests[0] == "search/tv?language=de&query=Gr%C3%B6%C3%9Fe%20%26%20Co", "language and escaped name: " + requests[0]);

        found = Find("One", Service(Page(Show(1, "One", "2011-04-17")), ids));
        Check(found.Single && found.Best != null, "a single match is accepted without a question");
        found = Find("Two", Service(Page(Show(2, "Two", ""), Show(3, "Three", "")), ids));
        Check(found.Ids == "1003" && found.Best == null && !found.Single, "a lower match does not replace a first match without TVDB ID");
        found = Find("Two", Service(Page(Show(2, "Two", "")), ids));
        Check(found.Matches.Count == 0 && found.Best == null && !found.Single, "only a show without TVDB ID");
        found = Find("Mix", Service(Page(Show(4, "Fails", ""), Show(5, "By IMDb", ""), Show(1, "One", ""), Show(6, "Same", "")), ids));
        Check(found.Ids == "5005,1001", "one failed lookup, one by IMDb ID and one duplicate: " + found.Ids);

        // TheTVDB library can only do one lookup at a time
        int running = 0, atOnce = 0;
        Func<string, int> single = id =>
        {
            try
            {
                if (Interlocked.Increment(ref running) > 1) { Interlocked.Increment(ref atOnce); throw new NotSupportedException("test"); }
                Thread.Sleep(50);
                if (id == "tt12") throw new HttpRequestException("test");
                return 7000 + int.Parse(id.Substring(2));
            }
            finally { Interlocked.Decrement(ref running); }
        };
        var byId = new Dictionary<int, string> { { 1, ids[1] } };
        for (int i = 10; i < 15; i++) byId.Add(i, "{\"id\":" + i + ",\"tvdb_id\":null,\"imdb_id\":\"tt" + i + "\"}");
        found = Find("Imdb", Service(Page(new[] { 1, 10, 11, 12, 13, 14 }.Select(i => Show(i, "Show " + i, "")).ToArray()), byId), imdb: single);
        Check(atOnce == 0 && found.Ids == "1001,7010,7011,7013,7014", "lookups by IMDb ID run one after another: " + found.Ids);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        found = Find("Imdb", Service(Page(Show(1, "One", ""), Show(10, "Hangs", ""), Show(11, "Waits", "")), byId), 300, id => { Thread.Sleep(1500); return 1; });
        Check(found.Ids == "1001" && clock.ElapsedMilliseconds < 1200, "a lookup that hangs does not cost the other shows: " + found.Ids + " in " + clock.ElapsedMilliseconds + " ms");

        found = Find("One (2011)", query => query.StartsWith("tv/") ? ids[1] : query.EndsWith("&query=One&first_air_date_year=2011") ? Page(Show(1, "One", "2011-01-01")) : Page());
        Check(found.Single && requests.Count == 3, "a name with the year is searched again without it");
        Check(Find("Nothing", query => Page()).Matches.Count == 0 && requests.Count == 1, "no match");
        Check(Find("  ", query => Page()).Matches.Count == 0 && requests.Count == 0, "an empty name is not searched");
        Check(Find("Broken", query => null).Matches.Count == 0, "a failed request gives no results");
        Check(Find("Broken", query => "<html>").Matches.Count == 0, "an unreadable answer gives no results");
        Check(Find("Slow", query => "wait", 200).Matches.Count == 0, "the time limit ends the search");
        found = Find("Many", Service(Page(Enumerable.Range(0, 20).Select(i => Show(1, "Many", "")).ToArray()), ids));
        Check(requests.Count == 11, "ten shows at most are looked up: " + requests.Count);
    }

    static void Live()
    {
        Func<string, int> byImdb = id => -1;
        var method = search.GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Single(m => m.Name == "Find" && m.GetParameters().Length == 3);
        foreach (string title in new[] { "Game of Thrones", "The Last of Us", "Breaking Bad", "Battlestar Galactica (2004)", "House of the Dragon", "Megacities", "Dark Angel", "zzqqxx" })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var found = Read(method.Invoke(null, new object[] { title, "en", byImdb }));
            Console.WriteLine("{0}: {1} ms, single={2}, best={3}; {4}", title, watch.ElapsedMilliseconds, found.Single, found.Best == null ? "-" : found.Best.UniqueIDs.TVDbId.ToString(),
                string.Join(" | ", found.Matches.Take(4).Select(m => m.Title + " (" + m.Premiered + ") " + m.UniqueIDs.TVDbId)));
        }
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        AdvancedSettings.Start();
        string module = Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "scraper.Data.TVDB.dll", SearchOption.AllDirectories)[0];
        search = Assembly.LoadFrom(module).GetType("TVDBs.TvShowSearch", false) ?? Assembly.LoadFrom(module).GetTypes().Single(t => t.Name == "TvShowSearch");
        if (args.Contains("--live")) { Live(); return 0; }
        try { Offline(); }
        catch (Exception ex) { failed++; Console.WriteLine("FAILED " + ex); }
        Console.WriteLine("{0} TV show search assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
