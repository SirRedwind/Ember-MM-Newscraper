using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using EmberAPI;
using EmberAPI.MediaContainers;

// Use a disposable copy of an existing library and a separate empty profile for migration tests.
static class EpisodeLookupIndexes
{
    static int checks;
    static SQLiteConnection Connection => Master.DB.MyVideosDBConn;
    static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException(label);
        checks++;
    }

    static List<long[]> QueryArguments(string sql)
    {
        var result = new List<long[]>();
        using (var command = new SQLiteCommand(sql, Connection))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                result.Add(Enumerable.Range(0, reader.FieldCount).Select(reader.GetInt64).ToArray());
        return result;
    }

    static string Plan(string sql)
    {
        using (var command = new SQLiteCommand("EXPLAIN QUERY PLAN " + sql, Connection))
        using (var reader = command.ExecuteReader())
        {
            var details = new List<string>();
            while (reader.Read()) details.Add(reader.GetString(3));
            return string.Join("; ", details);
        }
    }

    static void VerifyIndexes(bool indexed)
    {
        string show = Plan("SELECT idEpisode FROM episode WHERE idShow=1");
        string file = Plan("SELECT idEpisode FROM episode WHERE idFile=1");
        Check(show.Contains("ix_episode_show") == indexed, "show lookup plan: " + show);
        Check(file.Contains("ix_episode_file") == indexed, "file lookup plan: " + file);
        string missing = Plan("SELECT idEpisode FROM episode WHERE idShow=1 AND Season=1 AND Episode=1 AND idFile=-1");
        Check(missing.Contains("ix_episode_missing_lookup"), "missing episode index retained: " + missing);
        using (var command = new SQLiteCommand("PRAGMA integrity_check", Connection))
            Check(Convert.ToString(command.ExecuteScalar()) == "ok", "SQLite integrity");
    }

    static void Benchmark(string name, string sql, List<long[]> inputs)
    {
        var timings = new List<double>();
        string expected = null;
        for (int repeat = 0; repeat < 3; repeat++)
        {
            var values = new StringBuilder();
            var timer = Stopwatch.StartNew();
            using (var command = new SQLiteCommand(sql, Connection))
            {
                command.Parameters.AddWithValue("@a", 0L);
                if (inputs[0].Length == 2) command.Parameters.AddWithValue("@b", 0L);
                foreach (var input in inputs)
                {
                    for (int i = 0; i < input.Length; i++) command.Parameters[i].Value = input[i];
                    using (var reader = command.ExecuteReader())
                        while (reader.Read()) values.Append(reader.GetInt64(0)).Append(',');
                    values.Append(';');
                }
            }
            timer.Stop();
            timings.Add(timer.Elapsed.TotalMilliseconds);
            string digest;
            using (var sha = SHA256.Create()) digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(values.ToString()))).Replace("-", "");
            if (expected == null) expected = digest;
            else Check(expected == digest, "ordered query results repeat for " + name);
        }
        Console.WriteLine("{0}: {1} queries, median {2:F1} ms, digest {3}", name, inputs.Count, timings.OrderBy(x => x).ElementAt(1), expected);
    }

    static void VerifyExistingPublicLookups()
    {
        long show = QueryArguments("SELECT idShow FROM episode GROUP BY idShow HAVING count(*) BETWEEN 2 AND 12 ORDER BY idShow LIMIT 1").Single()[0];
        long file = QueryArguments("SELECT idFile FROM episode WHERE idFile>=0 GROUP BY idFile ORDER BY count(*) DESC, idFile LIMIT 1").Single()[0];
        var expectedShow = QueryArguments($"SELECT idEpisode FROM episode WHERE idShow={show} ORDER BY idEpisode").Select(x => x[0]);
        var expectedFile = QueryArguments($"SELECT idEpisode FROM episode WHERE idFile={file} ORDER BY idEpisode").Select(x => x[0]);
        Check(Master.DB.LoadAll_TVEpisodes(show, false, -1, true).Select(x => x.ID).SequenceEqual(expectedShow), "actual show lookup preserves IDs and order");
        Check(Master.DB.LoadAll_TVEpisodes_ByFileId(file, false).Select(x => x.ID).SequenceEqual(expectedFile), "actual shared-file lookup preserves IDs and order");
    }

    static void VerifyFreshProfile(bool indexed)
    {
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "Profiles", "Fresh")).FullName;
        Check(Master.DB.Connect_MyVideos(), "fresh profile database initialized");
        try
        {
            VerifyIndexes(indexed);
            string media = Directory.CreateDirectory(Path.Combine(Master.SettingsPath, "media")).FullName;
            var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = media, TVShow = new TVShow { Title = "Fixture show" } };
            Master.DB.Save_TVShow(ref show, false, false, false, false);
            for (int i = 1; i <= 12; i++)
            {
                var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { ShowID = show.ID, ShowPath = media, TVEpisode = new EpisodeDetails { Season = 1, Episode = i, Title = "Fixture episode " + i } };
                Master.DB.Save_TVEpisode(episode, false, false, false, false, false);
            }
            var all = Master.DB.LoadAll_TVEpisodes(show.ID, false, -1, true);
            Check(all.Count == 12, "missing episode rows inserted");
            var keep = all.Where(x => x.TVEpisode.Episode % 4 == 0).ToList();
            Master.DB.Delete_Invalid_TVEpisodes(keep, show.ID, false);
            Check(Master.DB.LoadAll_TVEpisodes(show.ID, false, -1, true).Select(x => x.ID).SequenceEqual(keep.Select(x => x.ID)), "pruning retains precisely the valid episode identities");
            VerifyIndexes(indexed);
        }
        finally { Master.DB.Close_MyVideos(); }
        Check(!Master.DB.Connect_MyVideos(), "reopen existing profile is idempotent");
        try { VerifyIndexes(indexed); }
        finally { Master.DB.Close_MyVideos(); }
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool indexed = args.Contains("--indexed");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested architecture");
        Master.SettingsPath = Path.Combine(Functions.AppPath(), "Profiles", "Default");
        Check(File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm")), "isolated existing database required");
        Master.eSettings = new Settings { TVUseFrodo = true };
        AdvancedSettings.Start();
        var timer = Stopwatch.StartNew();
        Check(!Master.DB.Connect_MyVideos(), "existing database reopened");
        Console.WriteLine("Open/migration: {0:F1} ms; SQLite {1}", timer.Elapsed.TotalMilliseconds, Connection.ServerVersion);
        try
        {
            VerifyIndexes(indexed);
            var files = QueryArguments("SELECT DISTINCT idFile FROM episode WHERE idFile>=0 ORDER BY idFile LIMIT 3000");
            var shows = QueryArguments("SELECT idShow FROM tvshow ORDER BY idShow");
            var seasons = QueryArguments("SELECT idShow,Season FROM seasons WHERE Season>=0 ORDER BY idShow,Season");
            Benchmark("file", "SELECT idEpisode FROM episode WHERE idFile=@a", files);
            Benchmark("show", "SELECT count(idEpisode) FROM episode WHERE idShow=@a AND NOT idFile=-1", shows);
            Benchmark("season", "SELECT * FROM episode WHERE idShow=@a AND Season=@b", seasons);
            VerifyExistingPublicLookups();
        }
        finally { Master.DB.Close_MyVideos(); }
        VerifyFreshProfile(indexed);
        Console.WriteLine("Passed {0} episode lookup assertions", checks);
    }
}
