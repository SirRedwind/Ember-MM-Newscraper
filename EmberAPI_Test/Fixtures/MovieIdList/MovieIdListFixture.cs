using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EmberAPI;

// IDs of a text file are added to movies without an ID only, and a movie source can keep the original titles.
static class MovieIdListFixture
{
    static int checks, failed;
    static string profile;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
        catch (Exception ex) { Console.WriteLine("FAILED unexpected " + ex.GetType().Name + ": " + ex.Message); return false; }
    }

    static void Execute(string sql, params object[] values)
    {
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = sql;
            foreach (object value in values) command.Parameters.AddWithValue(null, value);
            command.ExecuteNonQuery();
        }
    }

    static string Text(string sql)
    {
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = sql;
            var rows = new List<string>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) rows.Add(string.Join(":", Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader[i]))));
            return string.Join(" ", rows);
        }
    }

    const string AllIds = "SELECT media_id, type, value, CAST(isDefault AS integer) FROM uniqueid WHERE media_type='movie' ORDER BY media_id, type;";

    static List<MovieIdList.Item> Read(params string[] lines)
    {
        File.WriteAllLines("list.txt", new[] { MovieIdList.Header }.Concat(lines), new System.Text.UTF8Encoding(true));
        return MovieIdList.Read("list.txt");
    }

    static void Reading()
    {
        var items = Read("a\\\u00e7.avi\t12\ttt0000034", "", " b.avi \t\t34 ", "c.avi\t56", "d.avi\t78\t");
        Check(items.Count == 4 && items[0].Path == "a\\\u00e7.avi" && items[0].TMDbId == 12 && items[0].IMDbId == "tt0000034", "a complete line is read");
        Check(items[1].Path == "b.avi" && items[1].TMDbId == -1 && items[1].IMDbId == "tt0000034", "an IMDb ID alone is enough");
        Check(items[2].TMDbId == 56 && items[2].IMDbId == "" && items[3].TMDbId == 78, "a TMDB ID alone is enough");
        foreach (var bad in new[] { "a.avi", "a.avi\t\t", "a.avi\t0", "a.avi\t-5", "a.avi\tx", "a.avi\t99999999999", "a.avi\t1\tnm1", "\t1", "a.avi\t1\ttt1\tmore" })
            Check(Throws<InvalidDataException>(() => Read("ok.avi\t1", bad)), "a wrong line is refused: " + bad.Replace('\t', '|'));
        Check(Throws<InvalidDataException>(() => Read("a.avi\t1", "A.AVI\t2")), "a movie that is listed twice is refused");
        Check(Throws<InvalidDataException>(() => Read()), "an empty list is refused");
        File.WriteAllText("other.txt", "a.avi\t1");
        Check(Throws<InvalidDataException>(() => MovieIdList.Read("other.txt")), "another text file is refused");
    }

    static void AddMovie(int id, string tmdb, string imdb)
    {
        Execute("INSERT INTO movie (idMovie, idSource, MoviePath, Type, Title, Lock) VALUES (?,1,?,0,?,1);", id, "gone\\M" + id + ".avi", "M" + id);
        if (imdb != null) Execute("INSERT INTO uniqueid (media_id, media_type, value, type, isDefault) VALUES (?,'movie',?,'imdb',1);", id, imdb);
        if (tmdb != null) Execute("INSERT INTO uniqueid (media_id, media_type, value, type, isDefault) VALUES (?,'movie',?,'tmdb',0);", id, tmdb);
    }

    static List<MovieIdList.Item> Library()
    {
        AddMovie(1, null, null); AddMovie(2, null, null); AddMovie(3, "33", "tt0000003"); AddMovie(4, "44", null); AddMovie(5, null, "tt0000005"); AddMovie(6, "66", "tt0000006"); AddMovie(7, null, null); AddMovie(8, "88", null);
        Execute("INSERT INTO uniqueid (media_id, media_type, value, type, isDefault) VALUES (1,'tvshow','999','tmdb',1);");
        var items = Read("GONE\\m1.avi\t11\ttt0000001", "gone\\M2.avi\t22", "gone\\M3.avi\t33\ttt0000003", "gone\\M4.avi\t45", "gone\\M5.avi\t55\ttt0000005", "gone\\M6.avi\t66\ttt0000099", "gone\\M8.avi\t\ttt0000008", "gone\\M9.avi\t99");
        string before = Text(AllIds);
        Master.DB.MovieIdList_Compare(items);
        Check(string.Join(",", items.Select(i => i.State)) == "New,New,Same,Different,Same,Different,Different,Unknown", "states: " + string.Join(",", items.Select(i => i.State)));
        Check(string.Join(",", items.Select(i => i.ID)) == "1,2,3,4,5,6,8,-1", "the movies are found");
        Check(Text(AllIds) == before, "comparing changes nothing");
        return items;
    }

    static void Storing(List<MovieIdList.Item> items)
    {
        string before = Text(AllIds);
        Execute("CREATE TRIGGER stop BEFORE INSERT ON uniqueid WHEN NEW.value='22' BEGIN SELECT RAISE(ABORT,'no'); END;");
        Check(Throws<System.Data.SQLite.SQLiteException>(() => Master.DB.MovieIdList_Apply(items)) && Text(AllIds) == before, "after an error nothing is stored");
        Execute("DROP TRIGGER stop;");
        Master.DB.MovieIdList_Apply(items);
        Check(Text(AllIds) == "1:imdb:tt0000001:1 1:tmdb:11:0 2:tmdb:22:1 " + before, "only movies without an ID get one: " + Text(AllIds));
        Check(Text("SELECT Imdb, CAST(Lock AS integer) FROM movie WHERE idMovie=1;") == "tt0000001:1", "the movie stays locked");
        Check(Directory.GetFiles(profile, "*_BeforeIds.emm", SearchOption.AllDirectories).Length >= 1, "a backup is made first");
        Master.DB.MovieIdList_Compare(items);
        Check(items.Count(i => i.State == MovieIdList.State.New) == 0 && items.Count(i => i.State == MovieIdList.State.Same) == 4, "a second run has nothing to add");
    }

    static string Merge(bool source, bool all, bool locked, string original, string title = "I'm Still Here")
    {
        Master.eSettings.MovieScraperOriginalTitleAsTitle = all; Master.eSettings.MovieLockTitle = locked;
        var movie = new Database.DBElement(Enums.ContentType.Movie) { Movie = new EmberAPI.MediaContainers.Movie { Title = "Old" }, Source = new Database.DBSource { UseOriginalTitle = source }, Filename = "x.avi", Language = "en-US" };
        var scraped = new List<EmberAPI.MediaContainers.Movie> { new EmberAPI.MediaContainers.Movie { Title = title, OriginalTitle = original, Scrapersource = "TMDB" } };
        var options = new Structures.ScrapeOptions { bMainTitle = true, bMainOriginalTitle = true };
        return NFO.MergeDataScraperResults_Movie(movie, scraped, Enums.ScrapeType.SelectedSkip, options).Movie.Title;
    }

    static void OriginalTitles()
    {
        Check(Merge(true, false, false, "Ainda Estou Aqui") == "Ainda Estou Aqui", "a source keeps the original title");
        Check(Merge(false, false, false, "Ainda Estou Aqui") == "I'm Still Here", "other sources do not");
        Check(Merge(false, true, false, "Ainda Estou Aqui") == "Ainda Estou Aqui", "the setting for all movies still works");
        Check(Merge(true, false, true, "Ainda Estou Aqui") == "Old", "a locked title stays");
        Check(Merge(true, false, false, null) == "I'm Still Here", "without an original title the title is used");
        Master.eSettings.MovieLockTitle = false; Master.eSettings.MovieScraperOriginalTitleAsTitle = false;
    }

    static string Plot(string known, string first, string second, bool asked = true)
    {
        var movie = new Database.DBElement(Enums.ContentType.Movie) { Movie = new EmberAPI.MediaContainers.Movie { Plot = known }, Source = new Database.DBSource(), Filename = "x.avi", Language = "en-US" };
        // the scraper with the second language goes first
        var scraped = new List<EmberAPI.MediaContainers.Movie> { new EmberAPI.MediaContainers.Movie { PlotInSecondLanguage = second }, new EmberAPI.MediaContainers.Movie { Plot = first } };
        return NFO.MergeDataScraperResults_Movie(movie, scraped, Enums.ScrapeType.SelectedSkip, new Structures.ScrapeOptions { bMainPlot = asked, bMainTitle = true }).Movie.Plot;
    }

    static void SecondLanguage()
    {
        Check(Plot("", "", "Segunda") == "Segunda", "an empty plot gets the second language");
        Check(Plot("", "First", "Segunda") == "First", "the plot of any scraper in the first language wins");
        Check(Plot("Mine", "", "Segunda") == "Mine", "an existing plot stays");
        Check(Plot("", "", "Segunda", false) == "", "nothing happens if the plot is not scraped");
        Check(Plot("", "", "") == "", "no second language, no plot");
    }

    static void Source()
    {
        Check(!Master.DB.LoadAll_Sources_Movie().Single().UseOriginalTitle && !Master.DB.Load_Source_Movie(1).UseOriginalTitle, "it is off by default");
        Execute("UPDATE moviesource SET bOriginalTitle=1;");
        Check(Master.DB.LoadAll_Sources_Movie().Single().UseOriginalTitle && Master.DB.Load_Source_Movie(1).UseOriginalTitle, "it is loaded");
        var saved = Master.DB.Save_Movie(new Database.DBElement(Enums.ContentType.Movie) { Movie = new EmberAPI.MediaContainers.Movie { Title = "T" }, Source = Master.DB.Load_Source_Movie(1), Filename = "t.avi", Language = "en-US" }, false, false, false, false, false);
        Check(Master.DB.Load_Movie(saved.ID).Source.UseOriginalTitle, "a movie knows it");
        Master.DB.Close_MyVideos();
        Master.DB.Connect_MyVideos();
        Check(Master.DB.Load_Source_Movie(1).UseOriginalTitle, "it survives a restart");
        // a library of an older version does not have the column
        Execute("CREATE TABLE old AS SELECT idSource, strName, strPath, bRecursive, bFoldername, bSingle, strLastScan, bExclude, bGetYear, strLanguage FROM moviesource; PRAGMA writable_schema=ON; UPDATE sqlite_master SET sql=REPLACE(sql, ', bOriginalTitle BOOL NOT NULL DEFAULT 0','') WHERE name='moviesource'; PRAGMA writable_schema=OFF; DELETE FROM moviesource;");
        Master.DB.Close_MyVideos();
        Master.DB.Connect_MyVideos();
        Execute("INSERT INTO moviesource (idSource, strName, strPath, bRecursive, bFoldername, bSingle, strLastScan, bExclude, bGetYear, strLanguage) SELECT * FROM old;");
        Check(Text("SELECT COUNT(*) FROM pragma_table_info('moviesource') WHERE name='bOriginalTitle';") == "1", "an older library gets the option once");
        Check(!Master.DB.Load_Source_Movie(1).UseOriginalTitle && Master.DB.Load_Source_Movie(1).Name == "m", "its sources stay as they were");
    }

    static void Windows(List<MovieIdList.Item> items)
    {
        var types = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe")).GetTypes();
        using (var window = (Form)Activator.CreateInstance(types.Single(t => t.Name == "dlgMovieIdList"), items)) Check(window.Controls.Count == 1, "the window opens");
        using (var window = (Form)Activator.CreateInstance(types.Single(t => t.Name == "dlgSourceMovie"))) Check(window.Controls.Find("chkOriginalTitle", true).Length == 1, "the source window has the option");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        profile = Directory.CreateDirectory("profile").FullName;
        Master.SettingsPath = profile;
        Master.eSettings = new Settings();
        AdvancedSettings.Start();
        try
        {
            Reading();
            Check(Master.DB.Connect_MyVideos(), "new database");
            Execute("INSERT INTO moviesource (idSource, strName, strPath, bRecursive, bFoldername, bSingle, strLastScan, strLanguage) VALUES (1,'m','gone',1,0,0,'','en-US');");
            var items = Library();
            Storing(items);
            OriginalTitles(); SecondLanguage();
            Windows(items);
            Source();
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("Passed {0} movie ID list checks, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
