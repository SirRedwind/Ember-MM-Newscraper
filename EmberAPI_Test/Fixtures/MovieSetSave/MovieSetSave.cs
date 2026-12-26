using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

// Saving a movie set with its movies: progress, a save that fails halfway and the mapping lists that are refreshed for every movie.
static class MovieSetSave
{
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string Scalar(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn)) return Convert.ToString(command.ExecuteScalar());
    }

    static void Mappings()
    {
        using (var transaction = Master.DB.MyVideosDBConn.BeginTransaction())
        using (var command = new SQLiteCommand("INSERT INTO studio (strStudio) VALUES (?)", Master.DB.MyVideosDBConn))
        {
            var name = command.Parameters.Add("name", System.Data.DbType.String);
            for (int i = 0; i < 6000; i++) { name.Value = "Studio " + i; command.ExecuteNonQuery(); }
            foreach (string other in new[] { "Mapped", "mapped" }) { name.Value = other; command.ExecuteNonQuery(); }
            transaction.Commit();
        }
        var list = APIXML.StudioMapping.Mappings;
        list.Clear();
        list.Add(new SimpleMapping { Input = "Mapped", MappedTo = "Other name" });
        Master.DB.LoadAll_Studios();
        Check(list.Count == 6002, "every studio has one mapping: " + list.Count);
        Check(list.Single(m => m.Input == "Mapped").MappedTo == "Other name", "an existing mapping is kept");
        Check(list.Single(m => m.Input == "mapped").MappedTo == "mapped", "upper and lower case stay different");
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) Master.DB.LoadAll_Studios();
        Check(list.Count == 6002, "loading again adds nothing");
        Check(watch.ElapsedMilliseconds < 1500, "20 refreshes with 6000 studios took " + watch.ElapsedMilliseconds + " ms");
        Execute("INSERT INTO genre (strGenre) VALUES ('Space Western')");
        Master.DB.LoadAll_Genres();
        Master.DB.LoadAll_Genres();
        Check(APIXML.GenreMapping.Mappings.Count(m => m.SearchString == "Space Western") == 1 && APIXML.GenreMapping.Genres.Count(g => g.Name == "Space Western") == 1, "a new genre is added once");
    }

    static void Execute(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn)) command.ExecuteNonQuery();
    }

    static long Prepare()
    {
        string folder = Directory.CreateDirectory("media").FullName;
        Execute("INSERT INTO moviesource (idSource, strPath, strName) VALUES (1, '" + folder + "', 'Test')");
        long idSet = 0;
        for (int i = 1; i <= 3; i++)
        {
            string file = Path.Combine(folder, "Film " + i + ".mkv");
            File.WriteAllText(file, "video");
            var movie = new Movie { Title = "Film " + i };
            movie.Studios.Add("Studio " + i);
            movie.Sets.Add(new MoviesetDetails { Title = "Trilogy" });
            var element = new Database.DBElement(Enums.ContentType.Movie) { Filename = file, IsSingle = true, Movie = movie, Source = new Database.DBSource { ID = 1, Path = folder } };
            Master.DB.Save_Movie(element, false, true, false, false, false);
            idSet = movie.Sets.Items[0].ID;
        }
        return idSet;
    }

    static void Save(long idSet)
    {
        var set = Master.DB.Load_Movieset(idSet);
        set.MovieSet.Plot = "New plot";
        var steps = new List<string>();
        Master.DB.Save_MovieSet(set, false, true, false, true, true, (done, total) => steps.Add(done + "/" + total));
        Check(string.Join(" ", steps) == "0/3 1/3 2/3 3/3", "progress is reported for each movie: " + string.Join(" ", steps));
        Check(Scalar("SELECT Plot FROM sets WHERE idSet=" + idSet) == "New plot" && Scalar("SELECT count(*) FROM setlinkmovie WHERE idSet=" + idSet) == "3", "the set and its movies are saved");
        Check(Directory.GetFiles("media", "*.nfo").All(f => File.ReadAllText(f).Contains("Trilogy")), "the NFO of each movie holds the set");

        set = Master.DB.Load_Movieset(idSet);
        set.MovieSet.Plot = "Lost plot";
        bool thrown = false;
        try { Master.DB.Save_MovieSet(set, false, true, false, true, true, (done, total) => { if (done == 2) throw new IOException("test"); }); }
        catch (IOException) { thrown = true; }
        Check(thrown && Scalar("SELECT Plot FROM sets WHERE idSet=" + idSet) == "New plot" && Scalar("SELECT count(*) FROM setlinkmovie WHERE idSet=" + idSet) == "3", "a failed save leaves the database as it was");

        set = Master.DB.Load_Movieset(idSet);
        set.MovieSet.Plot = "Next plot";
        Master.DB.Save_MovieSet(set, false, false, false, false, false);
        Master.DB.Close_MyVideos();
        Master.DB.Connect_MyVideos();
        Check(Scalar("SELECT Plot FROM sets WHERE idSet=" + idSet) == "Next plot", "a save after a failed one is kept");
    }

    // loading a movie again wrote its NFO again, because the file holds only the title of the set and the database also a plot
    static void Reload(bool extended)
    {
        Master.eSettings.MovieScraperCollectionsExtendedInfo = extended;
        string nfo = Path.Combine("media", "Film 1.nfo");
        var past = new DateTime(2020, 1, 2, 3, 4, 5);
        Func<bool> written = () =>
        {
            var element = Master.DB.Load_Movie(long.Parse(Scalar("SELECT idMovie FROM movie WHERE MoviePath LIKE '%Film 1.mkv'")));
            element.Movie = NFO.LoadFromNFO_Movie(nfo, true);
            File.SetLastWriteTime(nfo, past);
            Master.DB.Save_Movie(element, false, false, false, false, false);
            return File.GetLastWriteTime(nfo) != past;
        };
        Check(written() == extended, "a set plot that the NFO does not hold: written=" + !extended + ", extended=" + extended);
        Check(File.ReadAllText(nfo).Contains("Next plot") == extended, "the plot is only in the NFO with the extended option " + extended);
        Check(!written(), "loading it again writes nothing, extended=" + extended);
        Check(Scalar("SELECT count(*) FROM setlinkmovie") == "3", "the movie stays in its set");
        File.WriteAllText(nfo, File.ReadAllText(nfo).Replace("Trilogy", "Trilogy new"));
        Check((extended || !written()) && Scalar("SELECT count(*) FROM sets") != "1", "another set title of the NFO is taken over");
        File.WriteAllText(nfo, File.ReadAllText(nfo).Replace("Trilogy new", "Trilogy"));
        written();
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { GeneralOverwriteNfo = true, MovieUseFrodo = true, MovieNFOFrodo = true };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try { Mappings(); Save(Prepare()); Reload(false); Reload(true); }
        catch (Exception ex) { failed++; Console.WriteLine("FAILED " + ex); }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} movie set save assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
