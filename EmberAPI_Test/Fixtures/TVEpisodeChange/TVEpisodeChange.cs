using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

// Change Episode assigns a video file to one or more other episodes, completely or not at all.
static class TVEpisodeChange
{
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static void Execute(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn)) command.ExecuteNonQuery();
    }

    static string Query(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn))
        using (var reader = command.ExecuteReader())
        {
            var rows = new List<string>();
            while (reader.Read()) rows.Add(reader[0].ToString());
            return string.Join(" ", rows);
        }
    }

    static string Present() { return Query("SELECT e.Season||'x'||e.Episode||':'||e.Title FROM episode e JOIN files f ON f.idFile=e.idFile ORDER BY e.Season,e.Episode"); }
    static string Missing() { return Query("SELECT Season||'x'||Episode FROM episode WHERE idFile=-1 ORDER BY Season,Episode"); }
    static EpisodeDetails Details(int number) { return new EpisodeDetails { Season = 1, Episode = number, Title = "Title" + number, Plot = "Plot" + number }; }
    static Database.DBElement Load() { return Master.DB.Load_TVEpisode(Convert.ToInt64(Query("SELECT e.idEpisode FROM episode e JOIN files f ON f.idFile=e.idFile LIMIT 1")), true); }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { TVUseFrodo = true, TVEpisodeNFOFrodo = true, TVEpisodePosterFrodo = true, GeneralOverwriteNfo = true };
        AdvancedSettings.Start();
        string folder = Directory.CreateDirectory("Show").FullName, file = Path.Combine(folder, "Video.mkv"), nfo = Path.Combine(folder, "Video.nfo"), thumb = Path.Combine(folder, "Video-thumb.jpg");
        File.WriteAllText(file, "video");
        using (var image = new Bitmap(32, 32)) image.Save("source.jpg", ImageFormat.Jpeg);
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = "Show" } };
            Master.DB.Save_TVShow(ref show, false, false, false, false);
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = file, ShowID = show.ID, ShowPath = folder, TVEpisode = Details(1) };
            episode.ImagesContainer.Poster = new EmberAPI.MediaContainers.Image { LocalFilePath = Path.GetFullPath("source.jpg") };
            Master.DB.Save_TVEpisode(episode, false, true, true, true, false, false);
            Check(Present() == "1x1:Title1" && File.Exists(nfo) && File.Exists(thumb), "initial episode saved: " + Present());

            Master.DB.Change_TVEpisode(Load(), new List<EpisodeDetails> { Details(5) }, false);
            Check(Present() == "1x5:Title5", "the file belongs to the chosen episode: " + Present());
            Check(Missing() == "1x1", "the previous episode is marked as missing: " + Missing());
            Check(File.ReadAllText(nfo).Contains("Title5") && !File.ReadAllText(nfo).Contains("Title1"), "the NFO names the chosen episode");
            Check(File.ReadAllText(file) == "video" && File.Exists(thumb), "the video and its picture are kept");

            Master.DB.Change_TVEpisode(Load(), new List<EpisodeDetails> { Details(6), Details(7) }, false);
            Check(Present() == "1x6:Title6 1x7:Title7", "one file for two episodes: " + Present());
            Check(File.ReadAllText(nfo).Contains("Title6") && File.ReadAllText(nfo).Contains("Title7"), "the NFO names both episodes");

            string present = Present(), missing = Missing();
            Execute("CREATE TRIGGER fixture BEFORE INSERT ON episode WHEN NEW.Episode=9 BEGIN SELECT RAISE(ABORT,'fixture'); END");
            bool reported = false;
            try { Master.DB.Change_TVEpisode(Load(), new List<EpisodeDetails> { Details(8), Details(9) }, false); }
            catch (SQLiteException) { reported = true; }
            Execute("DROP TRIGGER fixture");
            Check(reported && Present() == present && Missing() == missing, "a failure brings the previous episodes back: " + Present());
            try { using (var transaction = Master.DB.MyVideosDBConn.BeginTransaction()) transaction.Commit(); Check(true, ""); }
            catch (Exception ex) { Check(false, "the database is usable after a failure: " + ex.Message); }
            Check(Query("PRAGMA quick_check") == "ok", "database integrity");
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} episode change assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
