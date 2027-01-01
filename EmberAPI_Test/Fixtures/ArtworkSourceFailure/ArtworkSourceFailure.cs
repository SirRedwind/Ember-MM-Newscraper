// Verifies that a failed download or a failed write never removes media files that are already in place.
// Pass --x64 for the x64 build. Pass --report to list every result without stopping, for example against an older build.
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using EmberAPI;
using EmberAPI.MediaContainers;
using Image = EmberAPI.MediaContainers.Image;

static class ArtworkSourceFailure
{
    static string DeadUrl;
    static readonly string[] MovieTypes = { "banner", "clearart", "clearlogo", "discart", "fanart", "keyart", "landscape", "poster" };
    static readonly string[] ShowTypes = { "banner", "characterart", "clearart", "clearlogo", "fanart", "keyart", "landscape", "poster" };
    static readonly string[] SeasonTypes = { "banner", "fanart", "landscape", "poster" };
    static int checks, failures, requests;
    static bool report;
    static string root, blue, green, red;

    static void Check(bool condition, string label)
    {
        checks++;
        if (condition) { if (report) Console.WriteLine("ok    " + label); return; }
        failures++;
        if (!report) throw new InvalidOperationException(label);
        Console.WriteLine("LOST  " + label);
    }
    // Answers every request with 404 at once. A refused connection would take Windows two seconds per image.
    static string Answer = "404 Not Found";
    static void StartMissingFileServer()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        DeadUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
        new Thread(() =>
        {
            while (true)
                using (var client = listener.AcceptTcpClient())
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream))
                {
                    while (!string.IsNullOrEmpty(reader.ReadLine())) { }
                    Interlocked.Increment(ref requests);
                    var answer = Encoding.ASCII.GetBytes("HTTP/1.1 " + Answer + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    stream.Write(answer, 0, answer.Length);
                }
        }) { IsBackground = true }.Start();
    }
    // A photo that is gone from a website is normal. A website that does not work is an error.
    static void LogLevels()
    {
        var target = new NLog.Targets.MemoryTarget { Layout = "${level}" };
        NLog.Config.SimpleConfigurator.ConfigureForTargetLogging(target, NLog.LogLevel.Info);
        foreach (string answer in new[] { "404 Not Found", "410 Gone", "503 Service Unavailable" })
        {
            Answer = answer; target.Logs.Clear();
            var image = Dead("level.jpg");
            Check(!image.LoadAndCache(Enums.ContentType.Movie, true) && target.Logs.SequenceEqual(new[] { answer.StartsWith("503") ? "Error" : "Info" }), answer + " is logged as: " + string.Join(",", target.Logs));
        }
        Answer = "404 Not Found"; NLog.LogManager.Configuration = null;
    }
    static string Picture(string name, Color color)
    {
        string path = Path.Combine(root, name);
        using (var image = new Bitmap(64, 64))
        using (var graphics = Graphics.FromImage(image)) { graphics.Clear(color); image.Save(path, ImageFormat.Jpeg); }
        return path;
    }
    static bool Same(string path, string source) => File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(source));
    static Image Local(string path) => new Image { LocalFilePath = path };
    static Image Dead(string name) => new Image { URLOriginal = DeadUrl + name };
    static string Art(long id, string media, string type) => Master.DB.Get_ArtForItem(id, media, type);
    static string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
    static int Pictures(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0;

    static ImagesContainer Main(Func<Image> image) => new ImagesContainer
    {
        Banner = image(), CharacterArt = image(), ClearArt = image(), ClearLogo = image(), DiscArt = image(),
        Fanart = image(), Keyart = image(), Landscape = image(), Poster = image()
    };
    static Database.DBElement Movie(string name)
    {
        string file = Path.Combine(Folder(name), "movie.mkv");
        File.WriteAllBytes(file, new byte[0]);
        return new Database.DBElement(Enums.ContentType.Movie) { Filename = file, IsSingle = true, Movie = new Movie { Title = name } };
    }
    static void Save(Database.DBElement movie, bool force = false) => Master.DB.Save_Movie(movie, false, false, true, false, force);
    static string Column(string table, string key, string column, long id)
    {
        using (var command = new SQLiteCommand("SELECT " + column + " FROM " + table + " WHERE " + key + "=" + id, Master.DB.MyVideosDBConn))
            return Convert.ToString(command.ExecuteScalar());
    }

    // Images reported to the user since the last call
    static string[] Problems()
    {
        var type = typeof(Master).Assembly.GetType("EmberAPI.ArtworkProblems");
        return type == null ? new[] { "(not reported)" } : ((System.Collections.Generic.List<string>)type.GetMethod("TakeAll").Invoke(null, null)).ToArray();
    }

    static void MovieArtwork()
    {
        var movie = Movie("movie-artwork");
        string folder = Path.GetDirectoryName(movie.Filename);
        var paths = MovieTypes.Select(t => Path.Combine(folder, t + ".jpg")).ToArray();
        Func<bool> intact = () => paths.All(p => Same(p, blue)) && MovieTypes.Select(t => Art(movie.ID, "movie", t)).SequenceEqual(paths);
        movie.ImagesContainer = Main(() => Local(blue));
        Save(movie);
        Check(intact(), "movie: initial artwork saved");
        Check(Problems().Length == 0, "movie: nothing to report after a successful save");
        foreach (bool force in new[] { false, true })
        {
            movie.ImagesContainer = Main(() => Dead("new.jpg"));
            Save(movie, force);
            Check(intact(), "movie: failed downloads keep all artwork and references" + (force ? " (forced cleanup)" : ""));
            Check(Problems().OrderBy(p => p).SequenceEqual(MovieTypes.Select(t => "movie-artwork: " + t).OrderBy(p => p)), "movie: every failed image is reported once" + (force ? " (forced cleanup)" : ""));
            Check(movie.ImagesContainer.Poster.LocalFilePath == paths.Last(), "movie: kept poster is still selected" + (force ? " (forced cleanup)" : ""));
        }
        movie.ImagesContainer = Main(() => Local(green));
        movie.ImagesContainer.Poster = Dead("poster.jpg");
        Save(movie);
        Check(Same(paths.Last(), blue) && paths.Take(7).All(p => Same(p, green)), "movie: one failed download does not affect the others");
        movie.ImagesContainer = Main(() => Local(Path.Combine(root, "gone.jpg")));
        Save(movie);
        Check(paths.All(File.Exists), "movie: a source file that disappeared does not remove artwork");
        movie.ImagesContainer = new ImagesContainer();
        Save(movie);
        Check(!paths.Any(File.Exists) && MovieTypes.All(t => Art(movie.ID, "movie", t) == ""), "movie: artwork removed by the user is still deleted");
        movie.ImagesContainer = Main(() => Dead("new.jpg"));
        Save(movie);
        Check(MovieTypes.All(t => Art(movie.ID, "movie", t) == ""), "movie: failed download stores no reference without existing artwork");
    }

    static void ExtraImages(bool thumbs)
    {
        string kind = thumbs ? "extrathumbs" : "extrafanart", label = kind + ": ";
        var movie = Movie("movie-" + kind);
        string folder = Path.Combine(Path.GetDirectoryName(movie.Filename), kind);
        Func<string> stored = () => Column("movie", "idMovie", thumbs ? "EThumbsPath" : "EFanartsPath", movie.ID);
        Action<Image[]> save = images =>
        {
            for (int i = 0; i < images.Length; i++) images[i].Index = i;
            movie.ImagesContainer = new ImagesContainer();
            (thumbs ? movie.ImagesContainer.Extrathumbs : movie.ImagesContainer.Extrafanarts).AddRange(images);
            Save(movie);
        };
        string first = Path.Combine(folder, thumbs ? "thumb1.jpg" : "blue.jpg"), second = Path.Combine(folder, thumbs ? "thumb2.jpg" : "green.jpg");
        Func<bool> intact = () => Same(first, blue) && Same(second, green) && Pictures(folder) == 2 && stored() == folder;
        save(new[] { Local(blue), Local(green) });
        Check(intact(), label + "initial images saved");
        save(new[] { Dead("a.jpg"), Dead("b.jpg") });
        Check(intact(), label + "failed downloads keep the images and their folder");
        save(new[] { Local(first), Local(second), Dead("c.jpg") });
        Check(intact(), label + "existing selection survives one failed addition without duplicates");
        save(new[] { Local(first), Local(second), Local(red), Dead("c.jpg") });
        Check(Same(first, blue) && Same(second, green) && Pictures(folder) == 3, label + "loaded image is added next to kept images");
        save(new[] { Local(first), Local(second) });
        Check(intact(), label + "deselected image is removed");
        if (thumbs)
        {
            using (File.Open(second, FileMode.Open, FileAccess.Read, FileShare.Read))
                save(new[] { Local(second), Local(first) });
            Check(intact(), label + "blocked reorder keeps both images");
            save(new[] { Local(second), Local(first) });
            Check(Same(first, green) && Same(second, blue) && Pictures(folder) == 2, label + "images can be reordered");
        }
        else
        {
            using (File.Open(second, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                File.Copy(red, Path.Combine(Folder("other"), "green.jpg"), true);
                File.Copy(red, Path.Combine(Folder("other"), "blue.jpg"), true);
                save(new[] { Local(Path.Combine(root, "other", "blue.jpg")), Local(Path.Combine(root, "other", "green.jpg")) });
            }
            Check(intact(), label + "blocked replacement restores the complete previous set");
            save(new[] { Local(first), Local(Path.Combine(root, "other", "blue.jpg")) });
            Check(Pictures(folder) == 2 && Same(first, blue), label + "two images with the same name are both saved");
            var twice = Local(first);
            save(new[] { twice, twice });
            Check(Pictures(folder) == 1 && Same(first, blue), label + "an image selected twice is saved once");
        }
        save(new Image[0]);
        Check(!Directory.Exists(folder) && stored() == "", label + "images removed by the user are still deleted");
        Check(!Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), label + "no staged files remain");
    }

    static void ActorPhotos()
    {
        var movie = Movie("movie-actors");
        string folder = Path.Combine(Path.GetDirectoryName(movie.Filename), ".actors");
        string ann = Path.Combine(folder, "Ann_One.jpg"), bob = Path.Combine(folder, "Bob_Two.jpg");
        Action<Image, Image> save = (a, b) =>
        {
            movie.Movie.Actors = new List<Person> { new Person { Name = "Ann One", Thumb = a } };
            if (b != null) movie.Movie.Actors.Add(new Person { Name = "Bob Two", Thumb = b });
            Save(movie);
        };
        save(Local(blue), Local(green));
        Check(Same(ann, blue) && Same(bob, green), "actors: initial photos saved");
        save(Dead("a.jpg"), Local(red));
        Check(Same(ann, blue) && Same(bob, red), "actors: failed photo download keeps the existing photo");
        Check(movie.Movie.Actors[0].Thumb.LocalFilePath == ann, "actors: kept photo is still referenced");
        using (File.Open(ann, FileMode.Open, FileAccess.Read, FileShare.Read)) save(Local(green), Local(red));
        Check(Same(ann, blue) && Same(bob, red), "actors: failed photo write keeps the existing photo");
        save(Local(ann), null);
        Check(Same(ann, blue) && !File.Exists(bob), "actors: photo of a removed actor is still deleted");
    }

    static void ThemeAndTrailer()
    {
        var movie = Movie("movie-media");
        string folder = Path.GetDirectoryName(movie.Filename), trailer = Path.Combine(folder, "movie-trailer.mp4"), theme = Path.Combine(folder, "theme.mp3");
        string oldTrailer = Path.Combine(root, "old.mp4"), newTrailer = Path.Combine(root, "new.mkv"), oldTheme = Path.Combine(root, "old.mp3");
        File.WriteAllBytes(oldTrailer, new byte[] { 1, 2, 3 }); File.WriteAllBytes(newTrailer, new byte[] { 4, 5, 6, 7 }); File.WriteAllBytes(oldTheme, new byte[] { 8, 9 });
        Func<string, string> stored = column => Column("movie", "idMovie", column, movie.ID);
        Func<bool> intact = () => Same(trailer, oldTrailer) && Same(theme, oldTheme) && stored("TrailerPath") == trailer && stored("ThemePath") == theme;
        movie.Trailer = new MediaFile { LocalFilePath = oldTrailer };
        movie.Theme = new MediaFile { LocalFilePath = oldTheme };
        Save(movie);
        Check(intact(), "media: initial trailer and theme saved");
        movie.Trailer = new MediaFile { UrlVideoStream = DeadUrl + "t.mp4" };
        movie.Theme = new MediaFile { UrlAudioStream = DeadUrl + "t.mp3" };
        Save(movie);
        Check(intact(), "media: failed downloads keep trailer and theme");
        movie.Trailer = new MediaFile { LocalFilePath = newTrailer };
        string blocked = Path.ChangeExtension(trailer, ".mkv");
        Directory.CreateDirectory(blocked);
        Save(movie);
        Check(intact(), "media: failed write keeps the trailer");
        Directory.Delete(blocked);
        movie.Trailer = new MediaFile { LocalFilePath = newTrailer };
        Save(movie);
        Check(Same(blocked, newTrailer) && !File.Exists(trailer) && stored("TrailerPath") == blocked, "media: new trailer replaces the old one");
        movie.Trailer = new MediaFile(); movie.Theme = new MediaFile();
        Save(movie);
        Check(!File.Exists(blocked) && !File.Exists(theme) && stored("TrailerPath") == "", "media: trailer and theme removed by the user are still deleted");
    }

    static void MovieSets()
    {
        string folder = Folder("sets"), unrelated = Path.Combine(folder, "-poster.jpg");
        Master.eSettings.MovieSetPathExpertSingle = folder;
        File.Copy(red, unrelated);
        Func<string, string[]> paths = title => MovieTypes.Select(t => Path.Combine(folder, title + "-" + t + ".jpg")).ToArray();
        var set = new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new Movieset { Title = "Alpha" } };
        Action save = () => Master.DB.Save_MovieSet(set, false, false, true, false, false);
        Func<string, string, bool> intact = (title, source) => paths(title).All(p => Same(p, source)) &&
            MovieTypes.Select(t => Art(set.ID, "set", t)).SequenceEqual(paths(title));
        set.ImagesContainer = Main(() => Local(blue));
        save();
        Check(intact("Alpha", blue), "set: initial artwork saved");
        Check(File.Exists(unrelated), "set: a new set does not remove unrelated files");
        set.MovieSet.OldTitle = "Alpha";
        set.ImagesContainer = Main(() => Dead("new.jpg"));
        save();
        Check(intact("Alpha", blue), "set: failed downloads keep all artwork and references");
        var handles = paths("Alpha").Select(p => File.Open(p, FileMode.Open, FileAccess.Read, FileShare.Read)).ToList();
        set.ImagesContainer = Main(() => Local(green));
        save();
        handles.ForEach(h => h.Dispose());
        Check(intact("Alpha", blue), "set: failed writes keep all artwork and references");
        set.MovieSet.Title = "Beta";
        foreach (var path in paths("Beta")) Directory.CreateDirectory(path);
        set.ImagesContainer = Main(() => Local(green));
        save();
        Check(intact("Alpha", blue), "set: renamed set keeps the old files if the new ones can not be written");
        foreach (var path in paths("Beta")) Directory.Delete(path);
        set.ImagesContainer = Main(() => Dead("new.jpg"));
        save();
        Check(intact("Alpha", blue), "set: renamed set keeps the old files after failed downloads");
        set.ImagesContainer = new ImagesContainer
        {
            Banner = Local(paths("Alpha")[0]), ClearArt = Local(paths("Alpha")[1]), ClearLogo = Local(paths("Alpha")[2]), DiscArt = Local(paths("Alpha")[3]),
            Fanart = Local(paths("Alpha")[4]), Keyart = Local(paths("Alpha")[5]), Landscape = Local(paths("Alpha")[6]), Poster = Local(paths("Alpha")[7])
        };
        save();
        Check(intact("Beta", blue) && !paths("Alpha").Any(File.Exists), "set: renamed set moves its artwork to the new title");
        set.MovieSet.OldTitle = "Beta"; set.MovieSet.Title = "BETA";
        set.ImagesContainer = Main(() => Local(green));
        save();
        Check(paths("BETA").All(p => Same(p, green)), "set: changing only upper and lower case keeps the artwork");
        set.MovieSet.OldTitle = "BETA";
        set.ImagesContainer = new ImagesContainer();
        save();
        Check(!paths("BETA").Any(File.Exists) && File.Exists(unrelated), "set: artwork removed by the user is still deleted");
    }

    static void MovieSetFolders()
    {
        var s = Master.eSettings;
        string expert = s.MovieSetPathExpertSingle, folder = Folder("kodi-sets");
        s.MovieSetPathExpertSingle = "";
        Check(!s.MovieSetArtworkAnyEnabled(), "set folder: missing folder is detected");
        s.MovieSetUseMatrix = s.MovieSetPosterMatrix = true;
        s.MovieSetPathMatrix = folder;
        Check(s.MovieSetArtworkAnyEnabled(), "set folder: Kodi folder is detected");
        foreach (var name in new[] { new[] { "Batman: Knightfall Collection", "Batman_ Knightfall Collection" }, new[] { "Who? Me/You...", "Who_ Me_You" }, new[] { "Monsters, Inc. Collection", "Monsters, Inc. Collection" } })
        {
            var set = new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new Movieset { Title = name[0] }, ImagesContainer = new ImagesContainer { Poster = Local(blue) } };
            Master.DB.Save_MovieSet(set, false, false, true, false, false);
            string poster = Path.Combine(folder, name[1], "poster.jpg");
            Check(Same(poster, blue) && Art(set.ID, "set", "poster") == poster, "set folder: saved for " + name[0]);
        }
        s.MovieSetUseMatrix = s.MovieSetPosterMatrix = false;
        s.MovieSetPathMatrix = "";
        s.MovieSetPathExpertSingle = expert;
    }

    static void Television()
    {
        string folder = Folder("show"), extra = Path.Combine(folder, "extrafanart"), actor = Path.Combine(folder, ".actors", "Ann_One.jpg"), theme = Path.Combine(folder, "theme.mp3");
        string oldTheme = Path.Combine(root, "show.mp3");
        File.WriteAllBytes(oldTheme, new byte[] { 1, 2 });
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = "Show" } };
        var paths = ShowTypes.Select(t => Path.Combine(folder, t + ".jpg")).ToArray();
        Action<Func<Image>, MediaFile, bool> save = (image, media, extras) =>
        {
            show.ImagesContainer = Main(image);
            if (extras) show.ImagesContainer.Extrafanarts.Add(image());
            show.TVShow.Actors = new List<Person> { new Person { Name = "Ann One", Thumb = image() } };
            show.Theme = media;
            Master.DB.Save_TVShow(ref show, false, false, true, false);
        };
        Func<bool> intact = () => paths.All(p => Same(p, blue)) && ShowTypes.Select(t => Art(show.ID, "tvshow", t)).SequenceEqual(paths);
        save(() => Local(blue), new MediaFile { LocalFilePath = oldTheme }, true);
        Check(intact() && Pictures(extra) == 1 && Same(actor, blue) && Same(theme, oldTheme), "show: initial artwork, extrafanart, actor and theme saved");
        save(() => Dead("new.jpg"), new MediaFile { UrlAudioStream = DeadUrl + "t.mp3" }, true);
        Check(intact(), "show: failed downloads keep all artwork and references");
        Check(Pictures(extra) == 1 && Column("tvshow", "idShow", "EFanartsPath", show.ID) == extra, "show: failed downloads keep extrafanart");
        Check(Same(actor, blue), "show: failed download keeps the actor photo");
        Check(Same(theme, oldTheme) && Column("tvshow", "idShow", "ThemePath", show.ID) == theme, "show: failed download keeps the theme");

        foreach (int number in new[] { 1, -1 })
        {
            string name = number == -1 ? "all seasons" : "season";
            var season = new Database.DBElement(Enums.ContentType.TVSeason) { ShowID = show.ID, ShowPath = folder, TVSeason = new SeasonDetails { Season = number, Title = name } };
            var seasonPaths = SeasonTypes.Select(t => Path.Combine(folder, (number == -1 ? "all-" : "s01-") + t + ".jpg")).ToArray();
            Func<string, bool> seasonIntact = source => seasonPaths.All(p => Same(p, source)) && SeasonTypes.Select(t => Art(season.ID, "season", t)).SequenceEqual(seasonPaths);
            season.ImagesContainer = Main(() => Local(blue));
            Master.DB.Save_TVSeason(ref season, false, true, false);
            Check(seasonIntact(blue), name + ": initial artwork saved");
            season.ImagesContainer = Main(() => Dead("new.jpg"));
            Master.DB.Save_TVSeason(ref season, false, true, false);
            Check(seasonIntact(blue), name + ": failed downloads keep all artwork and references");
            season.ImagesContainer = new ImagesContainer();
            Master.DB.Save_TVSeason(ref season, false, true, false);
            Check(!seasonPaths.Any(File.Exists), name + ": artwork removed by the user is still deleted");
        }

        string file = Path.Combine(folder, "s01e01.mkv");
        File.WriteAllBytes(file, new byte[0]);
        var episode = new Database.DBElement(Enums.ContentType.TVEpisode)
        {
            Filename = file, ShowID = show.ID, ShowPath = folder, TVShow = show.TVShow,
            TVEpisode = new EpisodeDetails { Season = 1, Episode = 1, Title = "Episode", Actors = new List<Person> { new Person { Name = "Guest Star", Thumb = Local(blue) } } }
        };
        string thumb = Path.Combine(folder, "e-poster.jpg"), fanart = Path.Combine(folder, "e-fanart.jpg"), guest = Path.Combine(folder, ".actors", "Guest_Star.jpg");
        Action saveEpisode = () => Master.DB.Save_TVEpisode(episode, false, false, true, false, false, false);
        Func<bool> episodeIntact = () => Same(thumb, blue) && Same(fanart, blue) && Art(episode.ID, "episode", "thumb") == thumb && Art(episode.ID, "episode", "fanart") == fanart;
        episode.ImagesContainer = Main(() => Local(blue));
        saveEpisode();
        Check(episodeIntact() && Same(guest, blue), "episode: initial artwork saved");
        episode.ImagesContainer = Main(() => Dead("new.jpg"));
        episode.TVEpisode.Actors[0].Thumb = Dead("guest.jpg");
        saveEpisode();
        Check(episodeIntact() && Same(guest, blue), "episode: failed downloads keep all artwork and references");
        episode.ImagesContainer = new ImagesContainer();
        saveEpisode();
        Check(!File.Exists(thumb) && !File.Exists(fanart), "episode: artwork removed by the user is still deleted");

        save(() => new Image(), new MediaFile(), false);
        Check(!paths.Any(File.Exists) && !Directory.Exists(extra) && !File.Exists(theme), "show: files removed by the user are still deleted");
    }

    static void OfflineFolder()
    {
        var movie = Movie("movie-offline");
        string folder = Path.GetDirectoryName(movie.Filename), poster = Path.Combine(folder, "poster.jpg"), away = folder + "-away";
        movie.ImagesContainer = new ImagesContainer { Poster = Local(blue) };
        Save(movie);
        Directory.Move(folder, away);
        movie.ImagesContainer = new ImagesContainer { Poster = Local(poster) };
        Save(movie);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.Move(away, folder);
        Check(Same(poster, blue) && Art(movie.ID, "movie", "poster") == poster, "offline: artwork reference survives an unreachable folder");
        File.Delete(poster);
        movie.ImagesContainer = new ImagesContainer { Poster = Local(poster) };
        Save(movie);
        Check(Art(movie.ID, "movie", "poster") == "", "offline: reference to a file deleted outside Ember is cleared");
    }

    [STAThread]
    static int Main(string[] args)
    {
        report = args.Contains("--report");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        root = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "runs", Guid.NewGuid().ToString("N").Replace('d', 'x').Substring(0, 8))).FullName;
        Master.SettingsPath = Folder("profile");
        var s = Master.eSettings = new Settings { MovieUseFrodo = false, MovieUseExpert = true, MovieSetUseExpert = true, TVUseFrodo = false, TVUseExpert = true };
        foreach (string type in new[] { "Banner", "CharacterArt", "ClearArt", "ClearLogo", "DiscArt", "Fanart", "Keyart", "Landscape", "Poster" })
        {
            string file = type.ToLowerInvariant() + ".jpg";
            Action<string, string> set = (name, value) => { var p = typeof(Settings).GetProperty(name); if (p != null) p.SetValue(s, value); };
            set("Movie" + type + "ExpertSingle", file);
            set("MovieSet" + type + "ExpertSingle", "<settitle>-" + file);
            set("TVShow" + type + "Expert", file);
            set("TVSeason" + type + "Expert", "s{0}-" + file);
            set("TVAllSeasons" + type + "Expert", "all-" + file);
            set("TVEpisode" + type + "Expert", "e-" + file);
        }
        s.MovieExtrafanartsExpertSingle = s.MovieExtrathumbsExpertSingle = s.MovieActorThumbsExpertSingle = true;
        s.TVShowExtrafanartsExpert = s.TVShowActorThumbsExpert = s.TVEpisodeActorThumbsExpert = true;
        s.MovieActorThumbsExtExpertSingle = s.TVShowActorThumbsExtExpert = s.TVEpisodeActorThumbsExtExpert = ".jpg";
        s.MovieTrailerExpertSingle = "<filename>-trailer";
        s.MovieThemeTvTunesEnable = s.MovieThemeTvTunesMoviePath = s.TVShowThemeTvTunesEnable = s.TVShowThemeTvTunesShowPath = true;
        AdvancedSettings.Start();
        StartMissingFileServer();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            blue = Picture("blue.jpg", Color.Blue); green = Picture("green.jpg", Color.Green); red = Picture("red.jpg", Color.Red);
            foreach (Action group in new Action[] { MovieArtwork, () => ExtraImages(false), () => ExtraImages(true), ActorPhotos, ThemeAndTrailer, MovieSets, MovieSetFolders, Television, OfflineFolder, LogLevels })
            {
                try { group(); }
                catch (Exception ex) when (report) { failures++; Console.WriteLine("ERROR " + ex.GetType().Name + ": " + ex.Message); }
            }
            Check(requests > 15, "failed downloads really reached the local server: " + requests);
            using (var command = new SQLiteCommand("PRAGMA integrity_check", Master.DB.MyVideosDBConn))
                Check(Convert.ToString(command.ExecuteScalar()) == "ok", "SQLite integrity preserved");
            Console.WriteLine("{0} artwork source failure assertions, {1} failed", checks, failures);
            return failures == 0 ? 0 : 1;
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
