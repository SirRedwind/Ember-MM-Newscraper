using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using EmberAPI;
using EmberAPI.MediaContainers;
using Image = EmberAPI.MediaContainers.Image;

// Files with several episodes: a thumbnail for each episode (Kodi 22) and the shared one (older versions).
static class EpisodeThumbnails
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

    static string Picture(string name, Color color)
    {
        string file = Path.Combine(Directory.CreateDirectory("pictures").FullName, name + ".jpg");
        using (var bitmap = new Bitmap(64, 36))
        using (var graphics = Graphics.FromImage(bitmap)) { graphics.Clear(color); bitmap.Save(file, ImageFormat.Jpeg); }
        return file;
    }

    static bool Same(string file, string picture) { return File.Exists(file) && File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(picture)); }
    static string Thumbs(string folder) { return string.Join(" ", Directory.GetFiles(folder, "*.jpg").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.Ordinal)); }
    static string Stored(Database.DBElement episode) { return Master.DB.Get_ArtForItem(episode.ID, "episode", "thumb"); }

    // a picture that was scraped: known by its address and in the cache
    static void Choose(Database.DBElement episode, string picture)
    {
        episode.ImagesContainer.Poster = new Image { URLOriginal = "http://127.0.0.1:1/" + Path.GetFileName(picture), CacheOriginalPath = picture };
    }

    static Database.DBElement Save(Database.DBElement episode) { return Master.DB.Save_TVEpisode(episode, false, false, true, false, false, false); }

    static Database.DBElement Show(string name)
    {
        string folder = Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = name } };
        return Master.DB.Save_TVShow(ref show, false, false, false, false);
    }

    static Database.DBElement Episode(Database.DBElement show, string file, int number)
    {
        string path = Path.Combine(show.ShowPath, file + ".mkv");
        if (!File.Exists(path)) File.WriteAllText(path, "video");
        return new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = path, ShowID = show.ID, ShowPath = show.ShowPath, TVShow = show.TVShow, TVEpisode = new EpisodeDetails { Season = 1, Episode = number, Title = "Title" + number } };
    }

    static int Main(string[] args)
    {
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { TVUseFrodo = true, TVEpisodeNFOFrodo = true, TVEpisodePosterFrodo = true };
        Master.eSettings.SetDefaultsForLists(Enums.DefaultType.All, true);
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        string red = Picture("red", Color.Red), green = Picture("green", Color.Green), blue = Picture("blue", Color.Blue);
        try
        {
            var show = Show("Series");
            string name = Path.Combine(show.ShowPath, "Series S01E01E02"), shared = name + "-thumb.jpg", first = name + "-S01E01-thumb.jpg", second = name + "-S01E02-thumb.jpg";

            // a normal episode
            var single = Episode(show, "Series S01E05", 5);
            Choose(single, red); single = Save(single);
            Check(Thumbs(show.ShowPath) == "Series S01E05-thumb", "a single episode has one thumbnail: " + Thumbs(show.ShowPath));
            File.Delete(Path.Combine(show.ShowPath, "Series S01E05-thumb.jpg"));

            // both episodes scraped
            var one = Master.DB.Save_TVEpisode(Episode(show, "Series S01E01E02", 1), false, false, false, false, false, false);
            var two = Master.DB.Save_TVEpisode(Episode(show, "Series S01E01E02", 2), false, false, false, false, false, false);
            Choose(one, red); Save(one);
            Choose(two, green); Save(two);
            Check(Same(first, red) && Same(second, green), "each episode has its own thumbnail");
            Check(Same(shared, red), "the shared thumbnail shows the first episode");
            Check(Stored(one) == first && Stored(two) == second, "Ember uses the own ones: " + Stored(one) + " " + Stored(two));
            Check(EmberAPI.FileUtils.Common.GetAllItemsOfDBElement(one).Count(f => f.Name.EndsWith("-thumb.jpg")) == 3, "all are deleted with the video");

            // saving again changes nothing
            var files = new[] { shared, first, second };
            foreach (string file in files) File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1));
            Save(Master.DB.Load_TVEpisode(one.ID, true)); Save(Master.DB.Load_TVEpisode(two.ID, true));
            Check(files.All(f => File.GetLastWriteTimeUtc(f) == new DateTime(2020, 1, 1)) && Same(second, green), "unchanged thumbnails are not written again");

            // the second one is changed, then removed
            two = Master.DB.Load_TVEpisode(two.ID, true);
            Choose(two, blue); two = Save(two);
            Check(Same(second, blue) && Same(first, red) && Same(shared, red), "a change of the second episode only changes its own");
            two.ImagesContainer.Poster = new Image(); two = Save(two);
            Check(!File.Exists(second) && Same(shared, red) && Same(first, red) && Stored(two) == "", "removing it keeps the others");
            File.Delete(shared);
            Choose(two, blue); two = Save(two);
            Check(Same(shared, blue) && Same(second, blue) && Stored(two) == second, "a missing shared thumbnail is made from any episode");
            Choose(one, red); one = Save(one);
            Check(Same(shared, red), "the first episode takes it over");
            one.ImagesContainer.Poster = new Image(); one = Save(one);
            Check(!File.Exists(shared) && !File.Exists(first) && Same(second, blue), "removing the first removes the shared one with it");

            // a library of an older version: only the shared one
            show = Show("Old"); name = Path.Combine(show.ShowPath, "Old S01E01E02"); shared = name + "-thumb.jpg";
            one = Master.DB.Save_TVEpisode(Episode(show, "Old S01E01E02", 1), false, false, false, false, false, false);
            two = Master.DB.Save_TVEpisode(Episode(show, "Old S01E01E02", 2), false, false, false, false, false, false);
            File.Copy(red, shared);
            foreach (var episode in new[] { one, two }) { episode.ImagesContainer.Poster.LocalFilePath = shared; Save(episode); }
            Check(Thumbs(show.ShowPath) == "Old S01E01E02-thumb" && Stored(one) == shared && Stored(two) == shared, "the shared one is not copied, it can show the wrong episode: " + Thumbs(show.ShowPath));
            Check(EpisodeThumbs.UsesSharedFile(one) && EpisodeThumbs.UsesSharedFile(two) && !EpisodeThumbs.UsesSharedFile(single), "such episodes are recognized");

            // "keep existing" does not keep the shared one
            Master.eSettings.TVEpisodePosterKeepExisting = true;
            var found = new SearchResultsContainer();
            found.EpisodePosters.Add(new Image { URLOriginal = "http://127.0.0.1:1/green.jpg", CacheOriginalPath = green, Season = 1, Episode = 2 });
            two = Master.DB.Load_TVEpisode(two.ID, true);
            Images.SetPreferredImages(ref two, found, new Structures.ScrapeModifiers { EpisodePoster = true });
            two = Save(two);
            Check(Same(name + "-S01E02-thumb.jpg", green) && Same(shared, red) && Stored(two) == name + "-S01E02-thumb.jpg", "scraping gives the second episode its own: " + Thumbs(show.ShowPath));
            found.EpisodePosters[0].CacheOriginalPath = blue;
            Images.SetPreferredImages(ref two, found, new Structures.ScrapeModifiers { EpisodePoster = true });
            Save(two);
            Check(Same(name + "-S01E02-thumb.jpg", green), "an own one is kept");

            // a scan finds them
            Func<string> scan = () =>
            {
                var element = new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = name + ".mkv", FilenameID = one.FilenameID, ShowID = show.ID, ShowPath = show.ShowPath, TVShow = show.TVShow, TVEpisode = new EpisodeDetails() };
                new Scanner().Load_TVEpisode(element, false, false, false);
                return string.Join(" ", Master.DB.LoadAll_TVEpisodes_ByFileId(one.FilenameID, false).OrderBy(e => e.TVEpisode.Episode).Select(e => Path.GetFileNameWithoutExtension(e.ImagesContainer.Poster.LocalFilePath)));
            };
            Check(one.FilenameIDSpecified, "file id"); string scanned = scan();
            Check(scanned == "Old S01E01E02-thumb Old S01E01E02-S01E02-thumb", "a scan finds the own ones: " + scanned);

            // renaming takes them along, for both episodes
            foreach (bool whole in new[] { false, true })
            {
                show = Show("Rename " + whole); show.IsOnline = true;
                string before = Path.Combine(show.ShowPath, "before S01E01E02");
                one = Master.DB.Save_TVEpisode(Episode(show, "before S01E01E02", 1), false, true, false, false, false, false);
                two = Master.DB.Save_TVEpisode(Episode(show, "before S01E01E02", 2), false, true, false, false, false, false);
                Choose(one, red); Save(one); Choose(two, green); Save(two);
                var renamer = Assembly.LoadFrom(Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "generic.EmberCore.BulkRename*.dll", SearchOption.AllDirectories).First()).GetTypes().Single(t => t.Name == "FileFolderRenamer");
                var element = whole ? Master.DB.Load_TVShow(show.ID, true, true) : Master.DB.Load_TVEpisode(one.ID, true);
                if (whole) { element.Source = new Database.DBSource { Path = Root }; foreach (var episode in element.Episodes) { episode.IsOnline = true; episode.Source = element.Source; } }
                else element.Source = new Database.DBSource { Path = Root };
                var values = whole ? new object[] { element, "$Z", ".", "after $S01", false, false, true } : new object[] { element, ".", "after", false, false, true };
                renamer.GetMethod(whole ? "RenameSingle_TVShow" : "RenameSingle_TVEpisode").Invoke(null, values);
                var saved = Master.DB.LoadAll_TVEpisodes_ByFileId(one.FilenameID, false).OrderBy(e => e.TVEpisode.Episode).ToList();
                Check(!File.Exists(before + ".mkv") && Directory.GetFiles(show.ShowPath, "before*", SearchOption.AllDirectories).Length == 0, "everything is renamed (" + whole + "): " + Thumbs(show.ShowPath));
                Check(saved.Count == 2 && saved.All(e => File.Exists(e.Filename) && File.Exists(e.NfoPath) && File.Exists(e.ImagesContainer.Poster.LocalFilePath)), "both episodes know the new names (" + whole + "): " + string.Join(" ", saved.Select(e => e.NfoPath + " " + e.ImagesContainer.Poster.LocalFilePath)));
                Check(saved.Count == 2 && Same(saved[0].ImagesContainer.Poster.LocalFilePath, red) && Same(saved[1].ImagesContainer.Poster.LocalFilePath, green), "and keep their own thumbnail (" + whole + ")");
            }

            // without the names of Kodi everything is as before
            Master.eSettings.TVUseFrodo = false; Master.eSettings.TVUseBoxee = true; Master.eSettings.TVEpisodePosterBoxee = true;
            show = Show("Boxee");
            one = Master.DB.Save_TVEpisode(Episode(show, "Boxee S01E01E02", 1), false, false, false, false, false, false);
            two = Master.DB.Save_TVEpisode(Episode(show, "Boxee S01E01E02", 2), false, false, false, false, false, false);
            Choose(one, red); Save(one); Choose(two, green); Save(two);
            Check(Directory.GetFiles(show.ShowPath).Length == 2 && Same(Path.Combine(show.ShowPath, "Boxee S01E01E02.tbn"), green), "other programs have one file, the last one counts");
        }
        finally { Master.DB.Close_MyVideos(); }

        Console.WriteLine("{0} episode thumbnail assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
