using System;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

static class TVShowSave
{
    static int checks;

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        checks++;
    }

    static int Exec(SQLiteConnection connection, string sql, params object[] values)
    {
        using (var cmd = new SQLiteCommand(sql, connection))
        {
            for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("@p" + i, values[i]);
            return cmd.ExecuteNonQuery();
        }
    }

    static object Scalar(SQLiteConnection connection, string sql)
    {
        using (var cmd = new SQLiteCommand(sql, connection)) return cmd.ExecuteScalar();
    }

    static string IsolatedDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N"))).FullName;
    }

    static long PrepareCopy(string source, string profile, string media)
    {
        var dbPath = Path.Combine(profile, "MyVideos48.emm");
        File.Copy(source, dbPath);
        long showId;
        using (var db = new SQLiteConnection("Data Source=" + dbPath))
        {
            db.Open();
            showId = Convert.ToInt64(Scalar(db, "SELECT idShow FROM tvshow WHERE Title = 'Game of Thrones' COLLATE NOCASE"));
            using (var tx = db.BeginTransaction())
            {
                // Point every possible output used by this save at disposable local files.
                Exec(db, "UPDATE tvshow SET TVShowPath=@p0, NfoPath='', ThemePath='', EFanartsPath='' WHERE idShow=@p1", media, showId);
                Exec(db, "UPDATE files SET strFilename=@p0 || idFile || '.mkv' WHERE idFile IN (SELECT idFile FROM episode WHERE idShow=@p1 AND idFile<>-1)",
                    Path.Combine(media, "episode-"), showId);
                Exec(db, "UPDATE episode SET NfoPath='' WHERE idShow=@p0", showId);
                Exec(db, "UPDATE art SET url=''");
                Exec(db, "UPDATE actors SET strThumb=''");
                tx.Commit();
            }
            using (var cmd = new SQLiteCommand("SELECT strFilename FROM files WHERE idFile IN (SELECT idFile FROM episode WHERE idShow=" + showId + ")", db))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) File.WriteAllBytes(r.GetString(0), new byte[0]);
        }
        return showId;
    }

    static void Bench(string source)
    {
        var profile = IsolatedDirectory();
        var media = Directory.CreateDirectory(Path.Combine(profile, "media")).FullName;
        var showId = PrepareCopy(source, profile, media);
        Master.SettingsPath = profile;
        Master.DB.Connect_MyVideos();
        try
        {
            var item = Master.DB.Load_TVShow_Full(showId);
            Check(item.Episodes.Count == 376 && item.Episodes.Count(e => e.FilenameSpecified) == 73, "Expected the 73 local and 303 missing records");
            Check(item.ShowPath == media && item.Episodes.Where(e => e.FilenameSpecified).All(e => Path.GetDirectoryName(e.Filename) == media),
                "Every media path used by the benchmark must be inside the disposable folder");
            Check(HydrateProviderPersonIds(Master.DB.MyVideosDBConn, item) == 216,
                "The production-shaped benchmark must exercise 216 placeholders with provider person IDs");
            var originalIds = item.Episodes.ToDictionary(e => Tuple.Create(e.TVEpisode.Season, e.TVEpisode.Episode), e => e.ID);
            var timer = Stopwatch.StartNew();
            Master.DB.Save_TVShow(ref item, false, true, true, true);
            timer.Stop();
            var saved = Master.DB.Load_TVShow_Full(showId);
            Check(saved.Episodes.Count == 376 && saved.Episodes.All(e => originalIds[Tuple.Create(e.TVEpisode.Season, e.TVEpisode.Episode)] == e.ID),
                "The benchmark save must retain all episode IDs");
            Check(Directory.GetFiles(media, "episode-*.nfo").Length == 73, "The benchmark must write all 73 episode NFOs");
            Check((string)Scalar(Master.DB.MyVideosDBConn, "PRAGMA quick_check") == "ok", "The resulting database must pass quick_check");
            Console.WriteLine("Game of Thrones save: {0:F1} ms; 73 file-backed, 303 missing; 376 episode IDs preserved.", timer.Elapsed.TotalMilliseconds);
        }
        finally { Master.DB.Close_MyVideos(); }
    }

    static int HydrateProviderPersonIds(SQLiteConnection db, Database.DBElement show)
    {
        var affected = 0;
        using (var cmd = new SQLiteCommand("SELECT strIMDB,strTMDB FROM actors WHERE idActor=@id", db))
        {
            var id = cmd.Parameters.Add("@id", System.Data.DbType.Int64);
            foreach (var episode in show.Episodes.Where(e => !e.FilenameSpecified))
            {
                bool hasProviderIds = false;
                foreach (var person in episode.TVEpisode.Actors.Concat(episode.TVEpisode.GuestStars))
                {
                    id.Value = person.ID;
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (!reader.Read()) continue;
                        person.IMDbId = reader.IsDBNull(0) ? "" : reader.GetString(0);
                        person.TMDbId = reader.IsDBNull(1) ? "" : reader.GetString(1);
                        hasProviderIds |= person.IMDbId.Length > 0 || person.TMDbId.Length > 0;
                    }
                }
                if (hasProviderIds) affected++;
            }
        }
        return affected;
    }

    static void Regression(string source)
    {
        var profile = IsolatedDirectory();
        var media = Directory.CreateDirectory(Path.Combine(profile, "media")).FullName;
        var showId = PrepareCopy(source, profile, media);
        Master.SettingsPath = profile;
        Master.DB.Connect_MyVideos();
        try
        {
            var db = Master.DB.MyVideosDBConn;
            using (var plan = new SQLiteCommand("EXPLAIN QUERY PLAN DELETE FROM episode WHERE idShow=1222 AND Season=0 AND Episode=1 AND idFile=-1", db))
            using (var rows = plan.ExecuteReader())
            {
                Check(rows.Read() && rows.GetString(3).Contains("ix_episode_missing_lookup"), "Missing-episode deletion must use the index");
            }
            using (var plan = new SQLiteCommand("EXPLAIN QUERY PLAN SELECT idActor FROM actors WHERE strActor LIKE @p0 ORDER BY idActor LIMIT 1", db))
            {
                plan.Parameters.AddWithValue("@p0", "Fixture Person");
                using (var rows = plan.ExecuteReader())
                    Check(rows.Read() && rows.GetString(3).Contains("ix_actors_name_nocase"), "Actor lookup must use the index");
            }
            Exec(db, "UPDATE episode SET [New]=0 WHERE idShow=@p0 AND idFile=-1", showId);
            var show = Master.DB.Load_TVShow_Full(showId);
            var placeholders = show.Episodes.Where(e => !e.FilenameSpecified).OrderBy(e => e.TVEpisode.Episode).ToList();
            var keep = placeholders[0];
            var change = placeholders[1];
            var guard = placeholders[2];
            var keepId = keep.ID;
            var changeId = change.ID;
            var guardId = guard.ID;
            var art = Path.Combine(media, "placeholder-thumb.jpg");
            Exec(db, "INSERT INTO art(media_id,media_type,type,url) VALUES(@p0,'episode','thumb',@p1)", keepId, art);
            Exec(db, "UPDATE episode SET userNote='keep note', [Lock]=1, OriginalTitle='keep original' WHERE idEpisode=@p0", keepId);
            Exec(db, "INSERT INTO actors(strActor,strIMDB,strTMDB) VALUES('Fixture Person','nm9912301','9912301'),('fixture person','nm9912302','9912302')");
            var personId = Convert.ToInt64(Scalar(db, "SELECT min(idActor) FROM actors WHERE strActor LIKE 'Fixture Person'"));
            Exec(db, "INSERT INTO actorlinkepisode(idActor,idEpisode,strRole,iOrder) VALUES(@p0,@p1,'Fixture cast',999)", personId, keepId);
            Exec(db, "INSERT INTO gueststarlinkepisode(idActor,idEpisode,strRole,iOrder) VALUES(@p0,@p1,'Fixture guest',999)", personId, changeId);
            show = Master.DB.Load_TVShow_Full(showId);
            keep = show.Episodes.Single(e => e.ID == keepId);
            change = show.Episodes.Single(e => e.ID == changeId);
            guard = show.Episodes.Single(e => e.ID == guardId);
            var originalLinks = keep.TVEpisode.UniqueIDs.Items.Count;
            var originalRatings = keep.TVEpisode.Ratings.Items.Count;
            Check(originalLinks > 0 && originalRatings > 0, "Fixture must exercise stored IDs and ratings");
            Check(keep.TVEpisode.Actors.Single(p => p.ID == personId).IMDbId == "nm9912301" &&
                change.TVEpisode.GuestStars.Single(p => p.ID == personId).TMDbId == "9912301", "Cast and guest-star IDs must load from the database");
            Exec(db, "CREATE TEMP TABLE deleted_episode_ids(id INTEGER)");
            Exec(db, "CREATE TEMP TRIGGER audit_episode_delete AFTER DELETE ON main.episode BEGIN INSERT INTO deleted_episode_ids VALUES(OLD.idEpisode); END");
            var updatedTitle = "Stage 1 updated placeholder";
            change.TVEpisode.Title = updatedTitle;
            change.TVEpisode.Ratings.Add(new RatingDetails { Type = "trakt", Max = 10, Value = 8.4, Votes = 901 });
            change.TVEpisode.UniqueIDs.IMDbId = "tt9999901";

            // Exercise the merge's identity path separately from the save.
            var provider = new EmberAPI.MediaContainers.TVShow();
            provider.KnownEpisodes.Add(new EpisodeDetails { Season = change.TVEpisode.Season, Episode = change.TVEpisode.Episode, Plot = "Changed in merge" });
            var merged = NFO.MergeDataScraperResults_TV(show, new System.Collections.Generic.List<EmberAPI.MediaContainers.TVShow> { provider },
                default(Enums.ScrapeType), new Structures.ScrapeOptions { bEpisodePlot = true }, true);
            Check(merged.Episodes.Count == 376 && merged.Episodes.Single(e => e.ID == changeId).TVEpisode.Plot == "Changed in merge",
                "A provider result must update the existing missing episode instead of adding a duplicate");
            Master.DB.Save_TVShow(ref show, false, true, true, true);
            Check(Convert.ToInt32(Scalar(db, "SELECT COUNT(*) FROM deleted_episode_ids WHERE id=" + keepId)) == 0,
                "An unchanged placeholder must not be deleted or reinserted");
            var kept = Master.DB.Load_TVEpisode(keepId, false);
            var changed = Master.DB.Load_TVEpisode(changeId, false);
            Check(kept.TVEpisode.UserNote == "keep note" && kept.IsLock && kept.TVEpisode.OriginalTitle == "keep original" &&
                kept.ImagesContainer.Poster.LocalFilePath == art && kept.TVEpisode.UniqueIDs.Items.Count == originalLinks &&
                kept.TVEpisode.Ratings.Items.Count == originalRatings, "Unchanged placeholder must keep art, IDs, ratings, lock and metadata");
            Check(changed.TVEpisode.Title == updatedTitle && changed.TVEpisode.Plot == "Changed in merge" &&
                changed.TVEpisode.UniqueIDs.IMDbId == "tt9999901" &&
                changed.TVEpisode.Ratings.Items.Any(r => r.Type == "trakt" && r.Votes == 901), "A changed placeholder must save with its original ID");
            var guest = changed.TVEpisode.GuestStars.Single(p => p.ID == personId);
            guest.TMDbId = "9912303";
            show.Episodes[show.Episodes.FindIndex(e => e.ID == changeId)] = changed;
            Master.DB.Save_TVShow(ref show, false, true, true, true);
            Check(Master.DB.Load_TVEpisode(changeId, false).TVEpisode.GuestStars.Any(p => p.ID == personId && p.TMDbId == "9912303"),
                "An ID-only change must persist while retaining the original actor and episode IDs");
            show = Master.DB.Load_TVShow_Full(showId);
            guest = show.Episodes.Single(e => e.ID == changeId).TVEpisode.GuestStars.Single(p => p.ID == personId);
            guest.Name = "fixture pers_n";
            guest.TMDbId = "9912304";
            Master.DB.Save_TVShow(ref show, false, true, true, true);
            Check(Master.DB.Load_TVEpisode(changeId, false).TVEpisode.GuestStars.Any(p => p.ID == personId && p.TMDbId == "9912304"),
                "The first matching actor must be reused for case-insensitive wildcard matches");
            Check((string)Scalar(db, "SELECT strTMDB FROM actors WHERE strActor='fixture person'") == "9912302", "The other matching actor must remain unchanged");
            Check(Master.DB.Load_TVShow_Full(showId).Episodes.Count == 376, "Updating a placeholder must not duplicate it");

            Exec(db, "CREATE TEMP TRIGGER fail_later_episode BEFORE INSERT ON main.episode WHEN NEW.Title='stage1 rollback guard' BEGIN SELECT RAISE(ABORT,'forced rollback'); END");
            show = Master.DB.Load_TVShow_Full(showId);
            var previousTitle = show.TVShow.Title;
            show.TVShow.Title = "stage1 rollback show";
            show.Episodes.Single(e => e.ID == changeId).TVEpisode.Title = "stage1 rollback first";
            show.Episodes.Single(e => e.ID == guardId).TVEpisode.Title = "stage1 rollback guard";
            try
            {
                Master.DB.Save_TVShow(ref show, false, true, true, true);
                throw new InvalidOperationException("Expected SQLite rollback fixture to fail");
            }
            catch (SQLiteException ex) when (ex.Message.Contains("forced rollback")) { checks++; }
            Check(Master.DB.Load_TVShow(showId, false, false).TVShow.Title == previousTitle &&
                Master.DB.Load_TVEpisode(changeId, false).TVEpisode.Title == updatedTitle &&
                Master.DB.Load_TVEpisode(guardId, false).ID == guardId, "Rollback must restore show and all episode rows");
            using (var tx = db.BeginTransaction()) tx.Rollback();
            Check((string)Scalar(db, "PRAGMA quick_check") == "ok", "Database integrity after rollback");
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("Passed {0} TV show save assertions.", checks);
    }

    [STAThread]
    static void Main(string[] args)
    {
        Check(!Environment.Is64BitProcess, "Run the fixture as x86");
        var log = new NLog.Config.LoggingConfiguration();
        log.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Trace, new NLog.Targets.ConsoleTarget { Layout = "${message}" }, "EmberAPI.Database");
        NLog.LogManager.Configuration = log;
        Master.eSettings.TVUseFrodo = true;
        Master.eSettings.TVEpisodeNFOFrodo = true;
        Master.eSettings.TVEpisodePosterFrodo = true;
        if (args.Length != 2) throw new ArgumentException("Supply --benchmark or --regression and the isolated snapshot path.");
        var snapshot = Path.GetFullPath(args[1]);
        if (args[0] == "--benchmark") Bench(snapshot);
        else if (args[0] == "--regression") Regression(snapshot);
        else throw new ArgumentException("Unknown mode.");
    }
}
