using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

// NFO content for Kodi 22: tags Ember does not use, original language, one NFO per episode and set.nfo.
static class KodiNfo
{
    static int checks, failed;
    static readonly string Root = Directory.CreateDirectory("media").FullName;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string Folder(params string[] parts) { return Directory.CreateDirectory(Path.Combine(new[] { Root }.Concat(parts).ToArray())).FullName; }
    static string Names(string folder) { return string.Join(" ", Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)); }
    static string Value(string file, string tag) { return (string)XElement.Load(file).Element(tag); }

    static void Execute(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn)) command.ExecuteNonQuery();
    }

    static Database.DBElement MovieElement(string file, string imdb)
    {
        var movie = new Movie { Title = "Saved" };
        movie.UniqueIDs.IMDbId = imdb;
        return new Database.DBElement(Enums.ContentType.Movie) { Filename = file, IsSingle = true, Movie = movie };
    }

    static void Movies()
    {
        string folder = Folder("Film"), video = Path.Combine(folder, "Film.mkv"), nfo = Path.Combine(folder, "Film.nfo");
        File.WriteAllText(video, "video");
        const string own = "<movie override=\"true\"><title>Old</title><plot>Old plot</plot><uniqueid type=\"imdb\" default=\"true\">tt0000001</uniqueid><originallanguage>fr</originallanguage>"
            + "<shelf>Attic &amp; box</shelf>\r\n  <art>\r\n    <poster>p.jpg</poster>\r\n  </art><shelf>Two</shelf></movie>\r\nhttps://www.themoviedb.org/movie/1";
        File.WriteAllText(nfo, own);
        var element = MovieElement(video, "tt0000001");
        NFO.SaveToNFO_Movie(ref element, false);
        var saved = XElement.Load(nfo);
        Check((string)saved.Element("title") == "Saved" && saved.Element("plot") == null, "Ember's own tags are replaced, not kept");
        Check(string.Join("|", saved.Elements("shelf").Select(e => e.Value)) == "Attic & box|Two", "unknown tags are kept");
        Check((string)saved.Element("art")?.Element("poster") == "p.jpg", "nested unknown tags are kept");
        Check((string)saved.Element("originallanguage") == "fr", "original language is kept if Ember has none");
        Check((string)saved.Attribute("override") == "true", "root attributes are kept");
        byte[] first = File.ReadAllBytes(nfo);
        Check(first[0] == '<' && System.Text.Encoding.UTF8.GetString(first).StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<movie"), "header and encoding are unchanged");
        NFO.SaveToNFO_Movie(ref element, false);
        Check(File.ReadAllBytes(nfo).SequenceEqual(first), "saving again gives the same file");
        var past = new DateTime(2020, 1, 2, 3, 4, 5); File.SetLastWriteTime(nfo, past);
        NFO.SaveToNFO_Movie(ref element, false);
        Check(File.GetLastWriteTime(nfo) == past, "a file with the same content is not written again");
        element.Movie.Title = "Other"; NFO.SaveToNFO_Movie(ref element, false);
        Check(File.GetLastWriteTime(nfo) != past && Value(nfo, "title") == "Other", "a change is written");
        element.Movie.Title = "Saved"; NFO.SaveToNFO_Movie(ref element, false);
        NFO.SaveToNFO_Movie(ref element, true);
        Check(File.ReadAllBytes(nfo).SequenceEqual(first), "tags are kept when old files are cleaned up first");
        Check(NFO.LoadFromNFO_Movie(nfo, true).Title == "Saved", "the file can be read by Ember");

        element.Movie.OriginalLanguage = "en";
        NFO.SaveToNFO_Movie(ref element, false);
        Check(XElement.Load(nfo).Elements("originallanguage").Select(e => e.Value).SequenceEqual(new[] { "en" }), "a scraped original language replaces the old one");

        element = MovieElement(video, "tt0000002");
        NFO.SaveToNFO_Movie(ref element, false);
        Check(!File.ReadAllText(nfo).Contains("shelf") && Value(nfo, "originallanguage") == null, "tags of another movie are not taken over");

        File.WriteAllText(nfo, "<movie><title>Broken</title><shelf>&nbsp;</shelf></movie>");
        NFO.SaveToNFO_Movie(ref element, false);
        Check(Value(nfo, "title") == "Saved", "an unreadable NFO does not stop saving");
    }

    static void Shows()
    {
        string folder = Folder("Show"), nfo = Path.Combine(folder, "tvshow.nfo");
        File.WriteAllText(nfo, "<tvshow><title>Old</title><namedseason number=\"1\">First</namedseason><originallanguage>de</originallanguage></tvshow>");
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = "Show" } };
        NFO.SaveToNFO_TVShow(ref show);
        var saved = XElement.Load(nfo);
        Check((string)saved.Element("title") == "Show" && (string)saved.Element("namedseason")?.Attribute("number") == "1" && (string)saved.Element("originallanguage") == "de", "tvshow.nfo keeps unknown tags");
    }

    static void Episodes()
    {
        string folder = Folder("Series"), video = Path.Combine(folder, "Series S01E01E02.mkv"), nfo = Path.Combine(folder, "Series S01E01E02.nfo");
        File.WriteAllText(video, "video");
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = "Series" } };
        show = Master.DB.Save_TVShow(ref show, false, false, false, false);
        Func<int, Database.DBElement> create = number => new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = video, ShowID = show.ID, ShowPath = folder, TVEpisode = new EpisodeDetails { Season = 1, Episode = number, Title = "Title" + number } };
        var one = Master.DB.Save_TVEpisode(create(1), false, true, false, false, false, false);
        Check(Names(folder) == "Series S01E01E02.mkv Series S01E01E02.nfo", "one episode has one NFO: " + Names(folder));
        var two = Master.DB.Save_TVEpisode(create(2), false, true, false, false, false, false);
        string first = Path.Combine(folder, "Series S01E01E02-S01E01.nfo"), second = Path.Combine(folder, "Series S01E01E02-S01E02.nfo");
        Check(Names(folder) == "Series S01E01E02-S01E01.nfo Series S01E01E02-S01E02.nfo Series S01E01E02.mkv Series S01E01E02.nfo", "two episodes have one NFO each: " + Names(folder));
        Check(Value(first, "title") == "Title1" && Value(second, "title") == "Title2", "each NFO holds its own episode");
        Check(File.ReadAllText(nfo).Contains("Title1") && File.ReadAllText(nfo).Contains("Title2"), "the common NFO still holds both");
        Check(two.NfoPath == nfo, "the common NFO stays the one Ember uses");

        File.WriteAllText(nfo, File.ReadAllText(nfo).Replace("<title>Title2</title>", "<title>Title2</title><mine>B</mine>"));
        File.WriteAllText(first, File.ReadAllText(first).Replace("<title>", "<mine>A</mine><title>"));
        two.TVEpisode.Title = "Changed2";
        Master.DB.Save_TVEpisode(two, false, true, false, false, false, false);
        Check(Value(second, "title") == "Changed2" && Value(first, "mine") == "A" && Value(second, "mine") == null, "a change reaches the NFO of that episode, unknown tags stay in their file");
        string common = File.ReadAllText(nfo);
        Check(common.IndexOf("<mine>B</mine>") > common.IndexOf("Changed2") && common.Split(new[] { "<mine>" }, StringSplitOptions.None).Length == 2, "unknown tags stay with their episode in the common NFO");
        var times = Directory.GetFiles(folder, "*.nfo").Select(f => { File.SetLastWriteTimeUtc(f, new DateTime(2020, 1, 1)); return f; }).ToList();
        Master.DB.Save_TVEpisode(two, false, true, false, false, false, false);
        Check(times.All(f => File.GetLastWriteTimeUtc(f) == new DateTime(2020, 1, 1)), "unchanged NFOs are not written again");
        Check(EmberAPI.FileUtils.Common.GetAllItemsOfDBElement(two).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(Names(folder).Replace(".mkv ", ".mkv|").Replace(".nfo ", ".nfo|").Split('|')), "all of them are deleted with the video");

        Execute("DELETE FROM episode WHERE idEpisode=" + two.ID);
        one.TVEpisode.Title = "Alone";
        Master.DB.Save_TVEpisode(one, false, true, false, false, false, false);
        Check(Value(first, "title") == "Alone" && Value(nfo, "title") == "Alone", "an NFO that remains is updated for a single episode");
    }

    static void Missing()
    {
        string folder = Folder("Missing"), name = Path.Combine(folder, "Old S01E01E02"), lost = Path.Combine(folder, "Lost S01E05E06.mkv");
        File.WriteAllText(name + ".mkv", "video");
        File.WriteAllText(lost, "video");
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = "Missing" } };
        show = Master.DB.Save_TVShow(ref show, false, false, false, false);
        Action<string, int> add = (video, number) => Master.DB.Save_TVEpisode(new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = video, ShowID = show.ID, ShowPath = folder, TVEpisode = new EpisodeDetails { Season = 1, Episode = number, Title = "Title" + number, Plot = "Plot" + number } }, false, true, false, false, false, false);
        foreach (int number in new[] { 1, 2 }) add(name + ".mkv", number);
        foreach (int number in new[] { 5, 6 }) add(lost, number);
        string single = Path.Combine(folder, "Single S01E03.mkv");
        File.WriteAllText(single, "video");
        add(single, 3);

        string first = name + "-S01E01.nfo", second = name + "-S01E02.nfo", expected = File.ReadAllText(second);
        File.WriteAllText(first, "<episodedetails><title>Mine</title></episodedetails>");
        File.Delete(second);
        File.Delete(lost);
        foreach (string file in Directory.GetFiles(folder, "Lost*-S*.nfo")) File.Delete(file);
        string common = File.ReadAllText(name + ".nfo"), names = Names(folder);
        Func<string> rows = () => { using (var command = new SQLiteCommand("SELECT group_concat(idEpisode || Title || ifnull(NfoPath,'') || ifnull(DateAdded,'')) FROM episode", Master.DB.MyVideosDBConn)) return command.ExecuteScalar().ToString(); };
        string before = rows();

        var files = NFO.GetFilesWithSeveralEpisodes().Where(f => f.Value.StartsWith(folder)).ToList();
        Check(NFO.UsesEpisodeNfos && files.Count == 2, "only videos with several episodes are listed: " + files.Count);
        Check(NFO.AddMissingEpisodeNfos(files.Single(f => f.Value.Contains("Old")).Key) == 1, "one missing NFO is created");
        Check(File.ReadAllText(second) == expected, "it equals the NFO of a normal save");
        Check(Value(first, "title") == "Mine" && File.ReadAllText(name + ".nfo") == common, "existing NFOs are not changed");
        Check(NFO.AddMissingEpisodeNfos(files.Single(f => f.Value.Contains("Old")).Key) == 0, "the second run creates nothing");
        Check(NFO.AddMissingEpisodeNfos(files.Single(f => f.Value.Contains("Lost")).Key) == -1 && Names(folder).Split(' ').Length == names.Split(' ').Length + 2, "a video that is not available gets no NFO");
        Check(rows() == before, "the database is not changed");
    }

    static void Scan()
    {
        string folder = Folder("Kodi"), name = Path.Combine(folder, "Kodi S02E03E04");
        File.WriteAllText(name + ".mkv", "video");
        File.WriteAllText(name + "-S02E03.nfo", "<episodedetails><title>Three</title><season>2</season><episode>3</episode></episodedetails>");
        File.WriteAllText(name + "-S02E04.nfo", "<episodedetails><title>Four</title><season>2</season><episode>4</episode></episodedetails>");
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = "Kodi" } };
        show = Master.DB.Save_TVShow(ref show, false, false, false, false);
        var element = new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = name + ".mkv", ShowID = show.ID, ShowPath = folder, TVShow = show.TVShow, TVEpisode = new EpisodeDetails() };
        new Scanner().Load_TVEpisode(element, true, false, false);
        using (var command = new SQLiteCommand("SELECT group_concat(Title) FROM (SELECT Title FROM episode WHERE idShow=" + show.ID + " ORDER BY Episode)", Master.DB.MyVideosDBConn))
            Check(command.ExecuteScalar().ToString() == "Three,Four", "episodes are read from their own NFOs: " + command.ExecuteScalar());
    }

    static void Sets()
    {
        string sets = Folder("Sets"), nfo = Path.Combine(sets, "Alien_ All", "set.nfo");
        Master.eSettings.MovieSetUseMatrix = true;
        Master.eSettings.MovieSetPathMatrix = sets;
        var element = new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new Movieset { Title = "Alien: All", OldTitle = "Alien: All" } };
        NFO.SaveToNFO_MovieSet(ref element);
        Check(!Directory.Exists(Path.GetDirectoryName(nfo)), "a set without plot gets no folder");
        element.MovieSet.Plot = "One\r\nTwo & <three>";
        NFO.SaveToNFO_MovieSet(ref element);
        Check(File.Exists(nfo) && XElement.Load(nfo).Name == "set" && Value(nfo, "title") == "Alien: All" && Value(nfo, "overview") == "One\nTwo & <three>", "set.nfo holds title and plot");
        File.WriteAllText(nfo, "<set><title>My name</title><overview>Old</overview><art><poster>x</poster></art></set>");
        NFO.SaveToNFO_MovieSet(ref element);
        Check(Value(nfo, "title") == "My name" && Value(nfo, "overview").StartsWith("One") && XElement.Load(nfo).Element("art") != null, "a title and art changed for Kodi are kept");
        byte[] bytes = File.ReadAllBytes(nfo);
        NFO.SaveToNFO_MovieSet(ref element);
        Check(File.ReadAllBytes(nfo).SequenceEqual(bytes), "saving set.nfo again gives the same file");
        File.WriteAllText(nfo, "not xml");
        NFO.SaveToNFO_MovieSet(ref element);
        Check(File.ReadAllText(nfo) == "not xml", "an unreadable set.nfo is left alone");
        element.MovieSet.Title = "Alien Saga";
        NFO.SaveToNFO_MovieSet(ref element);
        Check(!File.Exists(nfo) && File.Exists(Path.Combine(sets, "Alien Saga", "set.nfo")), "a renamed set moves its set.nfo");
        Master.eSettings.MovieSetPathMatrix = Path.Combine(Root, "Offline");
        NFO.SaveToNFO_MovieSet(ref element);
        Check(!Directory.Exists(Path.Combine(Root, "Offline")), "an unavailable movie set folder is not created");
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { GeneralOverwriteNfo = true, MovieUseFrodo = true, MovieNFOFrodo = true, TVUseFrodo = true, TVEpisodeNFOFrodo = true, TVShowNFOFrodo = true, TVScraperMetaDataScan = false };
        Master.eSettings.SetDefaultsForLists(Enums.DefaultType.All, true);
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try { Movies(); Shows(); Episodes(); Missing(); Scan(); Sets(); }
        catch (Exception ex) { failed++; Console.WriteLine("FAILED " + ex); }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} Kodi NFO assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
