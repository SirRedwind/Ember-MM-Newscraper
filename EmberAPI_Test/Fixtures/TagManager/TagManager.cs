using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using EmberAPI;
using EmberAPI.MediaContainers;

// The Tag Manager window opens and saves exactly the changes that were made in it.
static class TagManager
{
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string Links(string type)
    {
        string table = type == "movie" ? "movie m ON m.idMovie" : "tvshow m ON m.idShow";
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = "SELECT m.Title||':'||t.strTag FROM taglinks l JOIN tag t USING(idTag) JOIN " + table + "=l.idMedia WHERE l.media_type='" + type + "' ORDER BY 1";
            using (var reader = command.ExecuteReader())
            {
                var rows = new List<string>();
                while (reader.Read()) rows.Add(reader[0].ToString());
                return string.Join(" ", rows);
            }
        }
    }

    // Opens the window, makes the changes and saves them the same way as the OK button.
    static void Edit(Action<Func<string, object>> change)
    {
        var type = Assembly.Load("Ember Media Manager").GetTypes().First(t => t.Name == "dlgTagManager");
        using (var window = (System.Windows.Forms.Form)Activator.CreateInstance(type))
        {
            type.GetMethod("Dialog_Load", Any).Invoke(window, new object[] { null, EventArgs.Empty });
            var field = type.GetField("_tagList", Any);
            var tags = ((IEnumerable)field.GetValue(window)).Cast<object>().ToList();
            change(name => tags.First(t => (string)Get(t, "Name") == name));
            ((BackgroundWorker)type.GetProperty("bwProcessTags", Any).GetValue(window)).WorkerReportsProgress = true;
            type.GetMethod("Process_Tags", Any).Invoke(window, null);
            type.GetMethod("SaveToDatabase", Any).Invoke(window, null);
        }
    }

    static object Get(object tag, string name) { return tag.GetType().GetProperty(name).GetValue(tag); }
    static void Set(object tag, string name, object value) { tag.GetType().GetProperty(name).SetValue(tag, value); }
    static void State(object tag, string table, string title, string state)
    {
        ((DataTable)Get(tag, table)).Rows.Cast<DataRow>().First(r => (string)r["Title"] == title)["State"] = state;
    }

    static int Run()
    {
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            var ids = new Dictionary<string, long>();
            foreach (string title in new[] { "M1", "M2", "M3" })
            {
                string file = Path.Combine(Directory.CreateDirectory(title).FullName, title + ".mkv");
                File.WriteAllBytes(file, new byte[0]);
                var movie = new Database.DBElement(Enums.ContentType.Movie) { Filename = file, IsSingle = true, Movie = new Movie { Title = title } };
                if (title != "M3") movie.Movie.Tags.AddRange(new[] { "Blue", "Green", "Red" });
                Master.DB.Save_Movie(movie, false, false, false, false, false);
                ids[title] = movie.ID;
            }
            foreach (string title in new[] { "S1", "S2" })
            {
                var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = Directory.CreateDirectory(title).FullName, TVShow = new TVShow { Title = title } };
                show.TVShow.Tags.AddRange(new[] { "Blue", "Green" });
                Master.DB.Save_TVShow(ref show, false, false, false, false);
                ids[title] = show.ID;
            }
            Check(Links("movie") == "M1:Blue M1:Green M1:Red M2:Blue M2:Green M2:Red" && Links("tvshow") == "S1:Blue S1:Green S2:Blue S2:Green", "initial tags");

            Edit(tag => { });
            Check(Links("movie") == "M1:Blue M1:Green M1:Red M2:Blue M2:Green M2:Red" && Links("tvshow") == "S1:Blue S1:Green S2:Blue S2:Green", "OK without a change keeps all tags");

            Edit(tag =>
            {
                State(tag("Blue"), "Movies", "M1", "ToRemove");
                State(tag("Blue"), "TVShows", "S1", "ToRemove");
                ((DataTable)Get(tag("Blue"), "Movies")).Rows.Add(ids["M3"], "M3", "New");
            });
            Check(Links("movie") == "M1:Green M1:Red M2:Blue M2:Green M2:Red M3:Blue", "a removed movie stays removed and a new one is added: " + Links("movie"));
            Check(Links("tvshow") == "S1:Green S2:Blue S2:Green", "a removed TV show stays removed: " + Links("tvshow"));

            Edit(tag =>
            {
                Set(tag("Green"), "NewName", "Forest");
                State(tag("Green"), "Movies", "M1", "ToRemove");
                Set(tag("Red"), "ToDelete", true);
            });
            Check(Links("movie") == "M2:Blue M2:Forest M3:Blue", "rename with a removed movie, and a deleted tag: " + Links("movie"));
            Check(Links("tvshow") == "S1:Forest S2:Blue S2:Forest", "rename for TV shows: " + Links("tvshow"));
            string names = string.Join(" ", Master.DB.LoadAll_Tags().Select(t => t.Name));
            Check(names == "Blue Forest", "deleted and old names leave the list: " + names);

            Edit(tag => Set(tag("Forest"), "NewName", "Blue"));
            Check(Links("movie") == "M2:Blue M3:Blue" && Links("tvshow") == "S1:Blue S2:Blue", "renaming to an existing tag joins both: " + Links("movie") + " / " + Links("tvshow"));
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} tag manager assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings();
        AdvancedSettings.Start();
        return Run();
    }
}
