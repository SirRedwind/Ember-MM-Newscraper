using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

// Reading an NFO never changes the file, empty tags are accepted, and saving over an unreadable NFO keeps the old one.
static class NfoReading
{
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string root;

    static string Write(string name, string text)
    {
        string path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
        return path;
    }

    static void Untouched(string path, string text, string message)
    {
        Check(File.Exists(path) && File.ReadAllText(path) == text, message + " is left unchanged");
        Check(!Directory.GetFiles(Path.GetDirectoryName(path), "*.info").Any(), message + " leaves no .info file");
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        root = Directory.CreateDirectory("nfo").FullName;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { GeneralOverwriteNfo = false, MovieUseFrodo = false, MovieUseExpert = true, MovieNFOExpertSingle = "movie.nfo", TVUseFrodo = false, TVUseExpert = true, TVShowNFOExpert = "tvshow.nfo" };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            Movies();
            Shows();
            Episodes();
            MovieSets();
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} NFO reading assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }

    static void Movies()
    {
        string text = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<movie>\r\n<title>Caf\u00e9 &amp; Co</title><top250>\r\n</top250><plot>Two\r\nlines</plot><fileinfo><streamdetails><video><height/></video></streamdetails></fileinfo></movie>";
        string path = Write(@"empty\movie.nfo", text);
        var movie = NFO.LoadFromNFO_Movie(path, true);
        Check(movie.Title == "Caf\u00e9 & Co", "movie with empty numeric tags is read");
        Check((movie.Plot ?? "").Contains("Two"), "movie plot is read next to empty tags");
        Check(NFO.IsConformingNFO_Movie(path), "movie with empty tags counts as readable");
        Untouched(path, text, "movie with empty tags");

        text = "<movie><title>Broken</title><top250>many</top250><id>tt0107290</id></movie>";
        path = Write(@"invalid\movie.nfo", text);
        movie = NFO.LoadFromNFO_Movie(path, true);
        Check(!movie.TitleSpecified && movie.UniqueIDs.IMDbId == "tt0107290", "unreadable movie still gives its IMDb ID");
        Check(!NFO.IsConformingNFO_Movie(path), "unreadable movie is not reported as readable");
        Untouched(path, text, "unreadable movie");

        text = "<movie><title>Combined</title></movie>\r\nhttps://www.imdb.com/title/tt0107290/";
        path = Write(@"combined\movie.nfo", text);
        movie = NFO.LoadFromNFO_Movie(path, true);
        Check(movie.Title == "Combined" && movie.UniqueIDs.IMDbId == "tt0107290", "movie followed by a link is read");
        Untouched(path, text, "movie followed by a link");

        text = "<movie><title>Upper</title></movie>";
        path = Write(@"upper\movie.NFO", text);
        Check(NFO.LoadFromNFO_Movie(path, true).Title == "Upper" && NFO.IsConformingNFO_Movie(path), "upper-case extension is readable");

        // The video itself was renamed when the text files next to it could not be opened.
        string video = Write(@"locked\film.mkv", "video");
        string neighbour = Write(@"locked\film.nfo", "<movie/>");
        using (new FileStream(neighbour, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try { NFO.LoadFromNFO_Movie(video, true); } catch (IOException) { }
            Check(File.Exists(video), "video is never renamed because its NFO is in use");
        }

        // Saving replaces an unreadable file but keeps it, also when a kept file already exists.
        path = Path.Combine(root, @"invalid\movie.nfo");
        var element = new Database.DBElement(Enums.ContentType.Movie) { Filename = Write(@"invalid\film.mkv", "video"), IsSingle = true, Movie = new Movie { Title = "Saved" } };
        for (int i = 0; i < 3; i++)
        {
            File.WriteAllText(path, "unreadable " + i);
            NFO.SaveToNFO_Movie(ref element, false);
            Check(NFO.LoadFromNFO_Movie(path, true).Title == "Saved", "new movie data is saved, round " + i);
            string kept = Path.Combine(root, @"invalid\movie" + (i == 0 ? "" : "(" + i + ")") + ".info");
            Check(File.Exists(kept) && File.ReadAllText(kept) == "unreadable " + i, "unreadable movie is kept when saving, round " + i);
        }
        element.Filename = Write(@"empty\film.mkv", "video");
        NFO.SaveToNFO_Movie(ref element, false);
        Check(File.ReadAllText(Path.Combine(root, @"empty\movie.nfo")).Contains("Saved"), "movie with empty tags is updated by a save");
        Check(!File.Exists(Path.Combine(root, @"empty\movie.info")), "a readable movie is not set aside when saving");

        // The database does not have the IDs of actors, so they come from the existing file.
        const string cast = "<actor><name>Ann</name><role>A</role><tmdbid>11</tmdbid><imdbid>nm1</imdbid></actor><actor><name>Ben</name><role>B</role><tmdbid>22</tmdbid></actor>" +
            "<actor><name>Tom</name><role>Father</role><tmdbid>31</tmdbid></actor><actor><name>Tom</name><role>Son</role><tmdbid>32</tmdbid></actor>";
        Func<string, string, string, Person> person = (name, role, id) => new Person { Name = name, Role = role, TMDbId = id };
        Func<List<Person>> people = () => new List<Person> { person("Ben", "B", "99"), person("ann", "A", ""), person("Tom", "Son", ""), person("Tom", "Uncle", ""), person("New", "", "") };
        const string expected = "99,11,32,,";
        Func<IEnumerable<Person>, string> ids = list => string.Join(",", list.Select(p => p.TMDbId));
        path = Write(@"cast\movie.nfo", "<movie><title>Cast</title>" + cast + "</movie>");
        element = new Database.DBElement(Enums.ContentType.Movie) { Filename = Write(@"cast\film.mkv", "video"), IsSingle = true, Movie = new Movie { Title = "Cast", Actors = people() } };
        NFO.SaveToNFO_Movie(ref element, false);
        var saved = NFO.LoadFromNFO_Movie(path, true).Actors;
        Check(ids(saved) == expected && saved[1].IMDbId == "nm1", "the actor IDs of a movie stay in its file: " + ids(saved));
        Check(ids(element.Movie.Actors) == "99,,,,", "the movie in memory is not changed");
        path = Write(@"castshow\tvshow.nfo", "<tvshow><title>Cast</title>" + cast + "</tvshow>");
        element = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = Path.GetDirectoryName(path), TVShow = new TVShow { Title = "Cast", Actors = people() } };
        NFO.SaveToNFO_TVShow(ref element);
        Check(ids(NFO.LoadFromNFO_TVShow(path).Actors) == expected, "the actor IDs of a show stay in its file: " + ids(NFO.LoadFromNFO_TVShow(path).Actors));
    }

    static void Shows()
    {
        string text = "<tvshow><title>Show</title><runtime/><displayseason>\r\n</displayseason><fileinfo> </fileinfo><userrating></userrating></tvshow>";
        string path = Write(@"show\tvshow.nfo", text);
        Check(NFO.LoadFromNFO_TVShow(path).Title == "Show", "show with empty numeric tags is read");
        Untouched(path, text, "show with empty tags");

        text = "https://thetvdb.com/?tab=series&id=71663";
        path = Write(@"link\tvshow.nfo", text);
        Check(!NFO.LoadFromNFO_TVShow(path).TitleSpecified, "show with only a link gives no details");
        Untouched(path, text, "show with only a link");
    }

    static void Episodes()
    {
        const string empty = "<episodedetails><title>First</title><season>1</season><episode>1</episode><aired>2001-01-01</aired><displayseason>\r\n</displayseason><displayepisode/></episodedetails>";
        const string second = "<episodedetails><title>Second</title><season>1</season><episode>2</episode><aired>2001-01-08</aired></episodedetails>";
        string path = Write(@"episode\one.nfo", empty);
        var episode = NFO.LoadFromNFO_TVEpisode(path, 1, 1);
        Check(episode.Title == "First" && episode.DisplaySeason == -1, "episode with empty numeric tags is read");
        Check(NFO.LoadFromNFO_TVEpisode(path, 1, "2001-01-01").Title == "First", "episode by air date with empty tags is read");
        Untouched(path, empty, "episode with empty tags");

        path = Write(@"double\two.nfo", empty + "\r\n" + second);
        Check(NFO.LoadFromNFO_TVEpisode(path, 1, 2).Title == "Second", "second episode in a shared file is read");
        Check(NFO.LoadFromNFO_TVEpisode(path, 1, "2001-01-08").Title == "Second", "second episode by air date is read");
        Untouched(path, empty + "\r\n" + second, "shared episode file");

        const string invalid = "<episodedetails><title>Bad</title><season>one</season></episodedetails>";
        path = Write(@"badepisode\one.nfo", invalid);
        Check(!NFO.LoadFromNFO_TVEpisode(path, 1, 1).TitleSpecified, "unreadable episode gives no details");
        Check(!NFO.LoadFromNFO_TVEpisode(path, 1, "2001-01-01").TitleSpecified, "unreadable episode by air date gives no details");
        Untouched(path, invalid, "unreadable episode");
    }

    static void MovieSets()
    {
        const string text = "<movieset><title>Set</title><plot/></movieset>";
        string path = Write(@"set\set.nfo", text);
        Check(NFO.LoadFromNFO_MovieSet(path).Title == "Set", "movie set is read");
        Untouched(path, text, "movie set");
    }
}
