using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using EmberAPI;
using NLog;
using NLog.Targets;

static class CleanDatabase
{
    sealed class PhaseTarget : Target
    {
        readonly Stopwatch watch;
        public PhaseTarget(Stopwatch watch) { this.watch = watch; }
        protected override void Write(LogEventInfo log)
        {
            string message = log.FormattedMessage;
            if (message.StartsWith("Cleaning ") || message.StartsWith("Removing ") || message.StartsWith("Rebulding "))
                Console.WriteLine("{0,7} ms  {1}", watch.ElapsedMilliseconds, message);
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (Environment.Is64BitProcess) throw new Exception("x86 fixture required");
        Master.SettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "Profiles", "Default");
        if (!File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm"))) throw new Exception("isolated database required");
        Master.eSettings = new Settings { MovieSetCleanFiles = false };
        AdvancedSettings.Start();
        var watch = new Stopwatch();
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(LogLevel.Info, LogLevel.Fatal, new PhaseTarget(watch), "EmberAPI.Database");
        LogManager.Configuration = config;
        Master.DB.Connect_MyVideos();
        try
        {
            if (args.Contains("--people"))
            {
                VerifyPeople(args[Array.IndexOf(args, "--people") + 1]);
                return;
            }
            if (args.Contains("--countries"))
            {
                VerifyCountries();
                return;
            }
            bool rollback = args.Contains("--rollback");
            if (rollback)
            {
                using (var command = Master.DB.MyVideosDBConn.CreateCommand())
                {
                    command.CommandText = "CREATE TRIGGER fixture_abort_orphan_cleanup BEFORE DELETE ON files " +
                        "WHEN old.idFile=99000001 BEGIN SELECT RAISE(ABORT,'fixture forced cleanup failure'); END;";
                    command.ExecuteNonQuery();
                }
            }
            watch.Start();
            try
            {
                Master.DB.Clean(true, true, true);
                if (rollback) throw new Exception("expected transaction abort");
            }
            catch (System.Data.SQLite.SQLiteException ex) when (rollback && ex.Message.Contains("fixture forced cleanup failure"))
            {
                Console.WriteLine("Injected orphan cleanup failure propagated");
            }
            watch.Stop();
            Console.WriteLine("{0} in {1} ms", rollback ? "Clean rollback" : "Clean completed", watch.ElapsedMilliseconds);
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = "PRAGMA integrity_check";
                if (Convert.ToString(command.ExecuteScalar()) != "ok") throw new Exception("integrity check failed");
                Console.WriteLine("SQLite integrity: ok");
            }
        }
        finally { Master.DB.Close_MyVideos(); }
    }

    static void VerifyCountries()
    {
        int checks = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new Exception(label);
            checks++;
        }
        void Execute(string sql)
        {
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }
        long Scalar(string sql)
        {
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = sql;
                return Convert.ToInt64(command.ExecuteScalar());
            }
        }
        long first = Scalar("SELECT max(idCountry) FROM country") + 1000;
        long movie = Scalar("SELECT min(idMovie) FROM movie");
        long show = Scalar("SELECT min(idShow) FROM tvshow");
        long absentMovie = Scalar("SELECT max(idMovie) FROM movie") + 1000;
        long absentShow = Scalar("SELECT max(idShow) FROM tvshow") + 1000;
        for (int i = 0; i < 6; i++)
            Execute($"INSERT INTO country(idCountry,strCountry) VALUES({first+i},'Fixture country {i}')");
        Execute($"INSERT INTO countrylinkmovie VALUES({first},{movie}),({first+2},{movie}),({first+4},{absentMovie})");
        Execute($"INSERT INTO countrylinktvshow (idCountry,idShow) VALUES({first+1},{show}),({first+2},{show}),({first+5},{absentShow}),({first+1},{absentShow})");
        const string missingTV = "SELECT count(*) FROM countrylinktvshow l JOIN tvshow s ON s.idShow=l.idShow WHERE NOT EXISTS (SELECT 1 FROM country c WHERE c.idCountry=l.idCountry)";
        long missingBefore = Scalar(missingTV);
        Execute($"CREATE TRIGGER fixture_abort_country_cleanup BEFORE DELETE ON country WHEN old.idCountry={first+3} BEGIN SELECT RAISE(ABORT,'fixture country rollback'); END;");
        try
        {
            Master.DB.Clean(false, false, false);
            throw new Exception("Expected country cleanup rollback");
        }
        catch (System.Data.SQLite.SQLiteException ex) when (ex.Message.Contains("fixture country rollback")) { }
        Check(Scalar($"SELECT count(*) FROM country WHERE idCountry BETWEEN {first} AND {first+5}") == 6, "country rollback preserves rows");
        Check(Scalar($"SELECT count(*) FROM countrylinkmovie WHERE idCountry={first+4}") == 1, "country rollback preserves movie links");
        Check(Scalar($"SELECT count(*) FROM countrylinktvshow WHERE idShow={absentShow}") == 2, "country rollback preserves TV links");
        Execute("DROP TRIGGER fixture_abort_country_cleanup");
        for (int pass = 0; pass < 2; pass++)
        {
            Master.DB.Clean(false, false, false);
            for (int i = 0; i < 3; i++)
                Check(Scalar($"SELECT count(*) FROM country WHERE idCountry={first+i}") == 1, $"referenced country {i} retained");
            for (int i = 3; i < 6; i++)
                Check(Scalar($"SELECT count(*) FROM country WHERE idCountry={first+i}") == 0, $"unreferenced country {i} removed");
            Check(Scalar($"SELECT count(*) FROM countrylinkmovie WHERE idCountry BETWEEN {first} AND {first+5}") == 2, "valid movie links retained");
            Check(Scalar($"SELECT count(*) FROM countrylinktvshow WHERE idCountry BETWEEN {first} AND {first+5}") == 2, "valid TV links retained");
            Check(Scalar($"SELECT count(*) FROM countrylinktvshow WHERE idCountry={first+1} AND idShow={show}") == 1, "TV-only country link retained");
            Check(Scalar(missingTV) == missingBefore, "no new missing TV country references");
        }
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = "PRAGMA integrity_check";
            Check(Convert.ToString(command.ExecuteScalar()) == "ok", "database integrity");
        }
        Console.WriteLine("Passed {0} targeted country-pruning assertions", checks);
    }

    static void VerifyPeople(string recoveryIdsPath)
    {
        var relationships = new[]
        {
            ("actorlinkmovie", "idActor", "movie", "idMovie"),
            ("actorlinktvshow", "idActor", "tvshow", "idShow"),
            ("actorlinkepisode", "idActor", "episode", "idEpisode"),
            ("directorlinkmovie", "idDirector", "movie", "idMovie"),
            ("directorlinktvshow", "idDirector", "tvshow", "idShow"),
            ("directorlinkepisode", "idDirector", "episode", "idEpisode"),
            ("writerlinkmovie", "idWriter", "movie", "idMovie"),
            ("writerlinkepisode", "idWriter", "episode", "idEpisode"),
            ("gueststarlinkepisode", "idActor", "episode", "idEpisode"),
            ("creatorlinktvshow", "idActor", "tvshow", "idShow")
        };
        var checks = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new Exception(label);
            checks++;
        }
        void Execute(string sql)
        {
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }
        long Scalar(string sql)
        {
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = sql;
                return Convert.ToInt64(command.ExecuteScalar());
            }
        }
        HashSet<long> MissingPeople()
        {
            var result = new HashSet<long>();
            foreach (var (table, person, parent, key) in relationships)
            {
                using (var command = Master.DB.MyVideosDBConn.CreateCommand())
                {
                    command.CommandText = $"SELECT DISTINCT l.{person} FROM {table} l JOIN {parent} p ON p.{key}=l.{key} " +
                        $"WHERE l.{person} IS NOT NULL AND NOT EXISTS (SELECT 1 FROM actors WHERE idActor=l.{person})";
                    using (var reader = command.ExecuteReader())
                        while (reader.Read()) result.Add(reader.GetInt64(0));
                }
            }
            return result;
        }
        var recoveryIds = File.ReadAllLines(recoveryIdsPath).Select(long.Parse).ToArray();
        Check(recoveryIds.Length == 389 && recoveryIds.All(id => Scalar($"SELECT count(*) FROM actors WHERE idActor={id}") == 1),
            "all recovered production people present before cleanup");
        long firstId = Scalar("SELECT max(idActor) FROM actors") + 1000;
        var kept = new List<(long Id, string Table)>();
        for (int i = 0; i < relationships.Length; i++)
        {
            var (table, person, parent, key) = relationships[i];
            long id = firstId + i;
            long owner = Scalar($"SELECT min({key}) FROM {parent}");
            Execute($"INSERT INTO actors(idActor,strActor) VALUES({id},'Fixture person {i}')");
            Execute($"INSERT INTO {table}({person},{key}) VALUES({id},{owner})");
            kept.Add((id, table));
        }
        long unreferenced = firstId + relationships.Length;
        long orphanGuest = unreferenced + 1;
        long orphanCreator = unreferenced + 2;
        foreach (long id in new[] { unreferenced, orphanGuest, orphanCreator })
            Execute($"INSERT INTO actors(idActor,strActor) VALUES({id},'Fixture unreferenced {id}')");
        long absentEpisode = Scalar("SELECT max(idEpisode) FROM episode") + 1000;
        long absentShow = Scalar("SELECT max(idShow) FROM tvshow") + 1000;
        Execute($"INSERT INTO gueststarlinkepisode(idActor,idEpisode) VALUES({orphanGuest},{absentEpisode})");
        Execute($"INSERT INTO creatorlinktvshow(idActor,idShow) VALUES({orphanCreator},{absentShow})");
        Execute($"INSERT INTO art(media_id,media_type,type,url) VALUES({unreferenced},'actor','thumb','fixture')");
        var missingBefore = MissingPeople();
        Master.DB.Clean(false, false, false);
        foreach (var person in kept)
            Check(Scalar($"SELECT count(*) FROM actors WHERE idActor={person.Id}") == 1, "retained through " + person.Table);
        foreach (long id in new[] { unreferenced, orphanGuest, orphanCreator })
            Check(Scalar($"SELECT count(*) FROM actors WHERE idActor={id}") == 0, "unreferenced person removed");
        Check(Scalar($"SELECT count(*) FROM gueststarlinkepisode WHERE idActor={orphanGuest}") == 0, "orphan episode link removed");
        Check(Scalar($"SELECT count(*) FROM creatorlinktvshow WHERE idActor={orphanCreator}") == 0, "orphan creator link removed");
        Check(Scalar($"SELECT count(*) FROM art WHERE media_id={unreferenced} AND media_type='actor'") == 0, "unreferenced person artwork removed");
        Check(recoveryIds.All(id => Scalar($"SELECT count(*) FROM actors WHERE idActor={id}") == 1), "all recovered people survive subsequent cleanup");
        Check(MissingPeople().SetEquals(missingBefore), "no new missing person identities");
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = "PRAGMA integrity_check";
            Check(Convert.ToString(command.ExecuteScalar()) == "ok", "database integrity");
        }
        Console.WriteLine("Passed {0} targeted person-pruning assertions; all 389 recovered people retained.", checks);
    }
}
