using System;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EmberAPI;

// The rows of the media lists as the database fills them, with the main window that uses them. No column is invented here:
// a scrape of a season closed Ember, because the window read a column that only a fixture had (1.14.7 to 1.19.0).
static class ListRows
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks;

    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }

    static void Execute(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn)) command.ExecuteNonQuery();
    }

    [STAThread]
    static void Main()
    {
        Master.SettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "Profiles", "Default");
        Check(File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm")), "isolated database");
        Master.eSettings = new Settings();
        AdvancedSettings.Start();
        Master.DB.Connect_MyVideos();
        try
        {
            if (Convert.ToInt32(new SQLiteCommand("SELECT COUNT(*) FROM sets", Master.DB.MyVideosDBConn).ExecuteScalar()) == 0)
                Execute("INSERT INTO sets(Title, Plot) VALUES('Invented set', '')");
            var type = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe")).GetType("Ember_Media_Manager.frmMain", true);
            using (var form = (Form)Activator.CreateInstance(type))
            {
                Names(type);
                WatchedMarks(type, form);
            }
            Console.WriteLine("{0} list row assertions passed.", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }

    // Every item that can be scraped has a name for the progress box and the report.
    static void Names(Type type)
    {
        DataTable movies = null, sets = null, shows = null, seasons = null, episodes = null;
        Master.DB.FillDataTable_Movie(ref movies, "SELECT * FROM movielist");
        Master.DB.FillDataTable_Movieset(ref sets, "SELECT * FROM setslist");
        Master.DB.FillDataTable_TVShow(ref shows, "SELECT * FROM tvshowlist");
        Master.DB.FillDataTable_TVSeason(ref seasons, "SELECT * FROM seasonslist");
        Master.DB.FillDataTable_TVEpisode(ref episodes, "SELECT * FROM episodelist");
        var name = type.GetMethod("Scraper_GetName", All);
        var lists = new[] { (movies, Enums.ContentType.Movie), (sets, Enums.ContentType.MovieSet), (shows, Enums.ContentType.TVShow), (seasons, Enums.ContentType.TVSeason), (episodes, Enums.ContentType.TVEpisode) };
        foreach (var (table, content) in lists)
        {
            Check(table.Rows.Count > 0, "the library has a " + content);
            foreach (DataRow row in table.Rows)
                Check(!string.IsNullOrWhiteSpace((string)name.Invoke(null, new object[] { row, content })), content + " without a name");
        }
        Check((string)name.Invoke(null, new object[] { seasons.Select("idSeason = 1454")[0], Enums.ContentType.TVSeason }) == "Season 3", "name of a season");
    }

    // The watched marks of a show and its seasons follow the episodes when a module says that the show was changed.
    static void WatchedMarks(Type type, Form form)
    {
        Execute("UPDATE episode SET Playcount = NULL WHERE idShow = 1317");
        DataTable shows = null, seasons = null;
        Master.DB.FillDataTable_TVShow(ref shows, "SELECT * FROM tvshowlist");
        Master.DB.FillDataTable_TVSeason(ref seasons, "SELECT * FROM seasonslist WHERE idShow = 1317");
        type.GetField("dtTVShows", All).SetValue(form, shows);
        type.GetField("dtTVSeasons", All).SetValue(form, seasons);
        Func<bool> show = () => Convert.ToBoolean(shows.Select("idShow = 1317")[0]["HasWatched"]), season = () => Convert.ToBoolean(seasons.Select("idSeason = 1452")[0]["HasWatched"]);
        Check(!show() && !season(), "nothing is watched yet");
        Execute("UPDATE episode SET Playcount = 1 WHERE idEpisode = 633752");
        type.GetMethod("GenericRunCallBack", All).Invoke(form, new object[] { Enums.ModuleEventType.AfterEdit_TVShow, new System.Collections.Generic.List<object> { 1317L } });
        Check(show(), "the show is watched, the episode without a file does not count");
        Check(season(), "the season is watched");
        Check(seasons.Rows.Cast<DataRow>().Count(r => r["HasWatched"] is long && Convert.ToBoolean(r["HasWatched"])) == 1, "the other seasons are not");
    }
}
