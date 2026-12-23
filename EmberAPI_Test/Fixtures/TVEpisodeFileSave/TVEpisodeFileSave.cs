using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using EmberAPI;
using EmberAPI.MediaContainers;
using FileUtils = EmberAPI.FileUtils;

static class TVEpisodeFileSave
{
    static readonly DateTime OldTimestamp = new DateTime(2001, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static int checks;

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
    }

    static void SetOld(IEnumerable<string> paths)
    {
        foreach (string path in paths) File.SetLastWriteTimeUtc(path, OldTimestamp);
    }

    static int Unchanged(IEnumerable<string> paths)
    {
        return paths.Count(path => File.GetLastWriteTimeUtc(path) == OldTimestamp);
    }

    static string Hash(byte[] bytes)
    {
        using (var sha256 = SHA256.Create()) return BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", "");
    }

    static void MakeImage(string path, Color color)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var bitmap = new Bitmap(64, 64))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(color);
            bitmap.Save(path, ImageFormat.Jpeg);
        }
    }

    static Database.DBElement Episode(string filename, int number)
    {
        return new Database.DBElement(Enums.ContentType.TVEpisode)
        {
            Filename = filename, ShowID = 1, ShowPath = Path.GetDirectoryName(filename),
            TVEpisode = new EpisodeDetails { Season = 1, Episode = number, Title = "Fixture episode " + number, Plot = "Fixture plot", DateAdded = "2001-01-01 12:00:00", DisplaySeason = 3, DisplayEpisode = 7 }
        };
    }

    static void Save(Database.DBElement episode, bool nfo, bool artwork)
    {
        Master.DB.Save_TVEpisode(episode, false, nfo, artwork, false, false, false);
    }

    static int NfoEntries(string path)
    {
        return Regex.Matches(File.ReadAllText(path), "<episodedetails(?:\\s[^>]*)?>").Count;
    }

    static void VerifyNfo(string media, bool baseline)
    {
        string filename = Path.Combine(media, "episode.mkv");
        File.WriteAllBytes(filename, new byte[0]);
        var episode = Episode(filename, 1);
        Save(episode, true, false);
        Check(episode.IDSpecified && File.Exists(episode.NfoPath), "first episode and NFO saved");
        string primary = episode.NfoPath;
        byte[] original = File.ReadAllBytes(primary);
        Console.WriteLine("Single episode NFO SHA-256: {0}", Hash(original));
        Check(episode.TVEpisode.DisplaySeason == 3 && episode.TVEpisode.DisplayEpisode == 7 && !File.ReadAllText(primary).Contains("<displayepisode>"), "display-coordinate NFO settings preserve database metadata");
        SetOld(new[] { primary });
        Save(episode, true, false);
        Check(File.ReadAllBytes(primary).SequenceEqual(original), "repeat save preserves exact NFO bytes");
        Check(Unchanged(new[] { primary }) == (baseline ? 0 : 1), "repeat NFO write count");
        Check(Master.DB.Load_TVEpisode(episode.ID, false).NfoPath == primary, "NFO database reference preserved");
        Console.WriteLine("Identical NFO: {0}/1 destination left untouched.", Unchanged(new[] { primary }));

        File.SetAttributes(primary, FileAttributes.Hidden | FileAttributes.Archive);
        episode.TVEpisode.Title = "Updated episode 1";
        Save(episode, true, false);
        Check(File.ReadAllText(primary).Contains("Updated episode 1") && File.ReadAllBytes(primary).Length == original.Length, "changed equal-length metadata written to NFO");
        Check((File.GetAttributes(primary) & (FileAttributes.Hidden | FileAttributes.Archive)) == (FileAttributes.Hidden | FileAttributes.Archive), "existing attributes preserved");
        byte[] changed = File.ReadAllBytes(primary);
        SetOld(new[] { primary });
        File.SetAttributes(primary, FileAttributes.ReadOnly);
        episode.TVEpisode.Title = "Read-only title";
        Save(episode, true, false);
        Check(File.ReadAllBytes(primary).SequenceEqual(changed) && Unchanged(new[] { primary }) == 1, "read-only NFO preserved when payload changes");
        File.SetAttributes(primary, FileAttributes.Normal);

        File.WriteAllText(primary, "foreign NFO text");
        Save(episode, true, false);
        Check(File.ReadAllText(Path.ChangeExtension(primary, ".info")) == "foreign NFO text", "foreign NFO backed up with overwrite disabled");
        Check(NfoEntries(primary) == 1 && File.ReadAllText(primary).Contains("Read-only title"), "foreign NFO replaced with valid episode NFO");
        File.WriteAllText(primary, "overwrite this foreign NFO");
        Master.eSettings.GeneralOverwriteNfo = true;
        Save(episode, true, false);
        Check(NfoEntries(primary) == 1 && Directory.GetFiles(media, "*.info").Length == 1, "overwrite-enabled NFO does not create a new backup");
        SetOld(new[] { primary });
        Save(episode, true, false);
        Check(Unchanged(new[] { primary }) == (baseline ? 0 : 1), "overwrite-enabled identical NFO write count");
        Master.eSettings.GeneralOverwriteNfo = false;

        // Two episode rows sharing one physical file must be serialized exactly once each to each configured NFO.
        var sibling = Episode(filename, 2);
        Save(sibling, false, false);
        Master.eSettings.TVEpisodeNFOExpert = "<filename>-alternate.nfo";
        var paths = FileUtils.GetFilenameList.TVEpisode(episode, Enums.ModifierType.EpisodeNFO);
        Check(paths.Count == 2, "two unique NFO destinations configured");
        Save(episode, true, false);
        Check(NfoEntries(paths[0]) == 2 && NfoEntries(paths[1]) == (baseline ? 6 : 2), "all sibling episodes serialized in configured destinations");
        Check(episode.NfoPath == paths[1] && Master.DB.Load_TVEpisode(episode.ID, false).NfoPath == paths[1], "last configured NFO reference preserved");
        Check(File.ReadAllBytes(paths[0]).SequenceEqual(File.ReadAllBytes(paths[1])) != baseline, "alternate NFO contains the same payload");
        SetOld(paths);
        var multiPayload = File.ReadAllBytes(paths[0]);
        Console.WriteLine("Shared episode NFO SHA-256: {0}", Hash(multiPayload));
        Save(episode, true, false);
        Check(File.ReadAllBytes(paths[0]).SequenceEqual(multiPayload), "shared-file NFO payload remains stable");
        Check(Unchanged(paths) == (baseline ? 0 : 2), "repeat shared-file NFO avoids duplicate writes");
        File.Delete(paths[1]);
        Save(episode, true, false);
        Check(File.Exists(paths[1]) && NfoEntries(paths[0]) == 2 && NfoEntries(paths[1]) == (baseline ? 6 : 2), "missing alternate NFO recreated correctly");
        Check(Master.DB.Load_TVEpisode(sibling.ID, false).TVEpisode.Episode == 2, "sibling episode identity retained");
        Master.eSettings.TVEpisodeNFOExpert = "";
    }

    static void VerifyArtwork(string media, bool baseline)
    {
        string filename = Path.Combine(media, "artwork-episode.mkv");
        File.WriteAllBytes(filename, new byte[0]);
        var episode = Episode(filename, 3);
        Master.eSettings.TVEpisodePosterExpert = "<filename>-alt-thumb.jpg";
        Master.eSettings.TVEpisodeFanartExpert = "<filename>-fanart.jpg,<filename>-alt-fanart.jpg";
        var poster = FileUtils.GetFilenameList.TVEpisode(episode, Enums.ModifierType.EpisodePoster);
        var fanart = FileUtils.GetFilenameList.TVEpisode(episode, Enums.ModifierType.EpisodeFanart);
        Check(poster.Count == 2 && fanart.Count == 2, "two poster and two fanart destinations");
        MakeImage(poster[0], Color.Blue);
        MakeImage(fanart[0], Color.Red);
        File.Copy(poster[0], poster[1]);
        File.Copy(fanart[0], fanart[1]);
        string actorThumb = FileUtils.GetFilenameList.TVEpisode(episode, Enums.ModifierType.EpisodeActorThumbs)[0].Replace("<placeholder>", "Fixture_Actor");
        MakeImage(actorThumb, Color.Green);
        var actor = new Person { Name = "Fixture Actor" };
        actor.Thumb.LocalFilePath = actorThumb;
        episode.TVEpisode.Actors.Add(actor);
        var all = poster.Concat(fanart).Concat(new[] { actorThumb }).ToArray();
        var expected = all.ToDictionary(path => path, File.ReadAllBytes);
        SetOld(all);
        episode.ImagesContainer.Poster.LocalFilePath = poster[0];
        episode.ImagesContainer.Fanart.LocalFilePath = fanart[0];
        Save(episode, false, true);
        Check(all.All(path => File.ReadAllBytes(path).SequenceEqual(expected[path])), "all artwork retains exact bytes");
        Check(Unchanged(all) == (baseline ? 0 : 5), "identical artwork write count");
        Check(Master.DB.Get_ArtForItem(episode.ID, "episode", "thumb") == poster[1] && Master.DB.Get_ArtForItem(episode.ID, "episode", "fanart") == fanart[1], "artwork database references preserved");
        Console.WriteLine("Identical artwork: {0}/5 destinations left untouched.", Unchanged(all));
        byte[] different = (byte[])expected[poster[1]].Clone();
        different[different.Length / 2] ^= 1;
        File.WriteAllBytes(poster[1], different);
        File.Delete(fanart[1]);
        episode.ImagesContainer.Poster.LocalFilePath = poster[0];
        episode.ImagesContainer.Fanart.LocalFilePath = fanart[0];
        SetOld(poster.Take(1).Concat(fanart.Take(1)).Concat(new[] { actorThumb }));
        Save(episode, false, true);
        Check(File.ReadAllBytes(poster[1]).SequenceEqual(expected[poster[1]]), "changed equal-length poster replaced");
        Check(File.ReadAllBytes(fanart[1]).SequenceEqual(expected[fanart[1]]), "missing fanart recreated");
        Check(Unchanged(poster.Take(1).Concat(fanart.Take(1)).Concat(new[] { actorThumb })) == (baseline ? 0 : 3), "unchanged artwork siblings retained when other destinations change");
        Master.eSettings.TVEpisodePosterResize = true;
        Master.eSettings.TVEpisodePosterWidth = 32;
        Master.eSettings.TVEpisodePosterHeight = 32;
        episode.ImagesContainer.Poster.LocalFilePath = poster[0];
        Save(episode, false, true);
        using (var image = System.Drawing.Image.FromFile(poster[1])) Check(image.Width == 32 && image.Height == 32, "configured artwork resize preserved");
        Check(File.ReadAllBytes(poster[0]).SequenceEqual(File.ReadAllBytes(poster[1])), "resized bytes saved to both configured destinations");
    }

    static void VerifyWholeShow(string root, bool baseline)
    {
        string media = Directory.CreateDirectory(Path.Combine(root, "whole-show")).FullName;
        Master.eSettings.TVEpisodePosterResize = false;
        var show = new Database.DBElement(Enums.ContentType.TVShow)
        {
            ShowPath = media, TVShow = new TVShow { Title = "Whole show fixture" }
        };
        Master.DB.Save_TVShow(ref show, false, false, false, false);
        show.Seasons.Add(new Database.DBElement(Enums.ContentType.TVSeason)
        {
            ShowID = show.ID, ShowPath = media, TVSeason = new SeasonDetails { Season = 1 }
        });
        var paths = new List<string>();
        for (int number = 1; number <= 73; number++)
        {
            string filename = Path.Combine(media, "episode-" + number + ".mkv");
            File.WriteAllBytes(filename, new byte[0]);
            var episode = Episode(filename, number);
            episode.ShowID = show.ID;
            var posterPaths = FileUtils.GetFilenameList.TVEpisode(episode, Enums.ModifierType.EpisodePoster);
            MakeImage(posterPaths[0], Color.Blue);
            File.Copy(posterPaths[0], posterPaths[1]);
            episode.ImagesContainer.Poster.LocalFilePath = posterPaths[0];
            show.Episodes.Add(episode);
            paths.AddRange(posterPaths);
            paths.AddRange(FileUtils.GetFilenameList.TVEpisode(episode, Enums.ModifierType.EpisodeNFO));
        }
        Master.DB.Save_TVShow(ref show, false, true, true, true);
        show = Master.DB.Load_TVShow_Full(show.ID);
        Check(show.Episodes.Count == 73, "whole-show fixture reloads 73 file-backed episodes");
        Master.DB.Save_TVShow(ref show, false, true, true, true);
        show = Master.DB.Load_TVShow_Full(show.ID);
        var ids = show.Episodes.ToDictionary(e => e.TVEpisode.Episode, e => e.ID);
        Check(paths.Count == 219 && paths.All(File.Exists), "73 NFO and 146 poster destinations exist");
        var expected = paths.ToDictionary(path => path, File.ReadAllBytes);
        SetOld(paths);
        var timer = Stopwatch.StartNew();
        Master.DB.Save_TVShow(ref show, false, true, true, true);
        timer.Stop();
        Check(paths.All(path => File.ReadAllBytes(path).SequenceEqual(expected[path])), "whole-show repeat preserves every NFO and artwork byte");
        Check(Unchanged(paths) == (baseline ? 0 : 219), "whole-show repeat write count");
        show = Master.DB.Load_TVShow_Full(show.ID);
        Check(show.Episodes.Count == 73 && show.Episodes.All(e => ids[e.TVEpisode.Episode] == e.ID), "whole-show repeat preserves all episode identities");
        Console.WriteLine("Whole show: {0}/219 identical destinations left untouched; local save {1:F1} ms.", Unchanged(paths), timer.Elapsed.TotalMilliseconds);
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N"))).FullName;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        string media = Directory.CreateDirectory(Path.Combine(root, "media")).FullName;
        Master.eSettings = new Settings
        {
            TVUseFrodo = true, TVUseExpert = true, TVEpisodeNFOFrodo = true, TVEpisodePosterFrodo = true,
            TVEpisodeActorThumbsFrodo = true, GeneralOverwriteNfo = false, GeneralDateAddedIgnoreNFO = false, TVScraperUseDisplaySeasonEpisode = false
        };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            using (var command = new SQLiteCommand("INSERT INTO tvshow(idShow,idSource,TVShowPath,Title) VALUES (1,1,@path,'Fixture show')", Master.DB.MyVideosDBConn))
            {
                command.Parameters.AddWithValue("@path", media);
                command.ExecuteNonQuery();
            }
            VerifyNfo(media, baseline);
            VerifyArtwork(media, baseline);
            VerifyWholeShow(root, baseline);
            using (var command = new SQLiteCommand("PRAGMA quick_check", Master.DB.MyVideosDBConn))
                Check((string)command.ExecuteScalar() == "ok", "database integrity preserved");
            Console.WriteLine("{0}: passed {1} episode file save assertions.", baseline ? "Baseline" : "Corrected", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
