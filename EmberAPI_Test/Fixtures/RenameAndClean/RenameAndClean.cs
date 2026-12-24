using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EmberAPI;
using EmberAPI.MediaContainers;
using FileUtils = EmberAPI.FileUtils;

// Renaming moves only the files of the chosen video, completely or not at all.
// Cleaning the database keeps everything that belongs to a source folder that cannot be reached.
static class RenameAndClean
{
    static int checks, failed;
    static string root;
    static Type renamer;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string Folder(params string[] parts)
    {
        return Directory.CreateDirectory(Path.Combine(new[] { root }.Concat(parts).ToArray())).FullName;
    }

    static void Fill(string folder, params string[] names)
    {
        foreach (string name in names) File.WriteAllText(Path.Combine(folder, name), name);
    }

    // file name = original name, so that swapped or lost files are noticed
    static string State(string folder)
    {
        return string.Join("; ", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => f.Substring(folder.Length + 1) + "=" + File.ReadAllText(f)));
    }

    static void Same(string folder, string expected, string message)
    {
        string actual = Directory.Exists(folder) ? State(folder) : "(folder missing)";
        Check(actual == expected, message + "\n    expected " + expected + "\n    actual   " + actual);
    }

    static void Rename(string method, ref Database.DBElement element, params object[] patterns)
    {
        var args = new object[] { element }.Concat(patterns).Concat(new object[] { false, false, false }).ToArray();
        renamer.GetMethod(method, BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
        element = (Database.DBElement)args[0];
    }

    static Database.DBElement Movie(string source, string file, bool single, string title)
    {
        string name = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file));
        var movie = new Database.DBElement(Enums.ContentType.Movie) { Filename = file, IsSingle = single, IsOnline = true, Source = new Database.DBSource { Path = source }, Movie = new Movie { Title = title } };
        if (File.Exists(name + ".nfo")) movie.NfoPath = name + ".nfo";
        if (File.Exists(name + "-poster.jpg")) movie.ImagesContainer.Poster.LocalFilePath = name + "-poster.jpg";
        if (File.Exists(name + "-keyart.jpg")) movie.ImagesContainer.Keyart.LocalFilePath = name + "-keyart.jpg";
        return movie;
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        root = Directory.CreateDirectory("work").FullName;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings();
        Master.eSettings.FileSystemValidExts.Clear();
        Master.eSettings.FileSystemValidExts.AddRange(new[] { ".mkv", ".mp4", ".avi" });
        AdvancedSettings.Start();
        using (var settings = new AdvancedSettings())
            settings.SetSetting("FileStacking", @"(.*?)([ _.-]*(?:cd|dvd|p(?:ar)?t|dis[ck])[0-9]+)(.*?)(\.[^.]+)$", "*EmberAPP");
        string program = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        renamer = Assembly.LoadFrom(Directory.GetFiles(Path.Combine(program, "Modules"), "*BulkRename*.dll", SearchOption.AllDirectories).First()).GetTypes().First(t => t.Name == "FileFolderRenamer");
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            SharedFolder();
            Failures();
            OwnFolder();
            Episodes();
            Clean();
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} rename and clean assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }

    static readonly string[] Neighbours = { "Rocky 2-poster.jpg", "Rocky 2.mkv", "Rocky 2.nfo", "Rocky Balboa.avi", "Rocky Balboa.srt", "Rockyana.jpg" };

    static void SharedFolder()
    {
        string source = Folder("shared"), folder = Folder("shared", "Boxing");
        Fill(folder, Neighbours);
        Fill(folder, "Rocky.mkv", "Rocky.nfo", "Rocky-poster.jpg", "Rocky-keyart.jpg", "Rocky-trailer.mp4", "Rocky.en.srt");
        var movie = Movie(source, Path.Combine(folder, "Rocky.mkv"), false, "Rocky (1976)");
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, "Rocky (1976)-keyart.jpg=Rocky-keyart.jpg; Rocky (1976)-poster.jpg=Rocky-poster.jpg; Rocky (1976)-trailer.mp4=Rocky-trailer.mp4; Rocky (1976).en.srt=Rocky.en.srt; Rocky (1976).mkv=Rocky.mkv; Rocky (1976).nfo=Rocky.nfo; " +
            string.Join("; ", Neighbours.Select(n => n + "=" + n)), "only the files of the chosen movie are renamed");
        Check(File.Exists(movie.Filename) && File.ReadAllText(movie.Filename) == "Rocky.mkv", "movie path follows");
        Check(File.Exists(movie.NfoPath) && File.Exists(movie.ImagesContainer.Poster.LocalFilePath) && File.Exists(movie.ImagesContainer.Keyart.LocalFilePath), "NFO, poster and keyart paths follow");

        folder = Folder("shared", "Stacked");
        Fill(folder, "Virginia - CD01.avi", "Virginia - CD02.avi", "Virginia.nfo");
        movie = Movie(source, Path.Combine(folder, "Virginia - CD01.avi"), false, "Twixt");
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, "Twixt - CD01.avi=Virginia - CD01.avi; Twixt - CD02.avi=Virginia - CD02.avi; Twixt.nfo=Virginia.nfo", "all parts of a movie are renamed");

        folder = Folder("shared", "Subtitles");
        Fill(folder, "Big.mkv", "Big eng.srt", "Big Fish.nfo");
        movie = Movie(source, Path.Combine(folder, "Big.mkv"), false, "Big 1988");
        movie.Subtitles.Add(new Subtitle { Path = Path.Combine(folder, "Big eng.srt") });
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, "Big 1988 eng.srt=Big eng.srt; Big 1988.mkv=Big.mkv; Big Fish.nfo=Big Fish.nfo", "known subtitles follow, another title stays");
        Check(File.Exists(movie.Subtitles[0].Path), "subtitle path follows");

        folder = Folder("shared", "Repeat");
        Fill(folder, "Go.mkv", "Go-Go.nfo", "Go.nfo");
        movie = Movie(source, Path.Combine(folder, "Go.mkv"), false, "Go 1999");
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, "Go 1999-Go.nfo=Go-Go.nfo; Go 1999.mkv=Go.mkv; Go 1999.nfo=Go.nfo", "only the start of a file name is replaced");

        folder = Folder("shared", "Case");
        Fill(folder, "alien.mkv", "alien.nfo");
        movie = Movie(source, Path.Combine(folder, "alien.mkv"), false, "Alien");
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, "Alien.mkv=alien.mkv; Alien.nfo=alien.nfo", "upper and lower case can be corrected");
    }

    static void Failures()
    {
        string source = Folder("failures"), folder = Folder("failures", "Conflict");
        Fill(folder, "Heat.mkv", "Heat.nfo", "Heat-poster.jpg", "Heat 1995.nfo");
        string before = State(folder);
        var movie = Movie(source, Path.Combine(folder, "Heat.mkv"), false, "Heat 1995");
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, before, "nothing is renamed if one of the new names is taken");
        Check(movie.Filename.EndsWith("Heat.mkv"), "movie path stays after a conflict");

        folder = Folder("failures", "Locked");
        Fill(folder, "Heat.mkv", "Heat.nfo", "Heat-poster.jpg");
        before = State(folder);
        movie = Movie(source, Path.Combine(folder, "Heat.mkv"), false, "Heat 1995");
        using (new FileStream(Path.Combine(folder, "Heat.nfo"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, before, "files renamed before a failure get their old names back");
        Check(movie.Filename.EndsWith("Heat.mkv"), "movie path stays after a failure");

        folder = Folder("failures", "Untitled");
        Fill(folder, "Heat.mkv", "Heat.nfo");
        before = State(folder);
        movie = Movie(source, Path.Combine(folder, "Heat.mkv"), false, "Heat");
        Rename("RenameSingle_Movie", ref movie, "$T", "$O");
        Same(folder, before, "an empty new name is refused");
    }

    static void OwnFolder()
    {
        string source = Folder("single"), folder = Folder("single", "Heat");
        Fill(folder, "Heat.mkv", "Heat.nfo", "poster.jpg");
        Folder("single", "Heat", "extrafanart");
        Fill(Path.Combine(folder, "extrafanart"), "fanart1.jpg");
        var movie = Movie(source, Path.Combine(folder, "Heat.mkv"), true, "Heat 1995");
        movie.ImagesContainer.Poster.LocalFilePath = Path.Combine(folder, "poster.jpg");
        movie.ExtrafanartsPath = Path.Combine(folder, "extrafanart");
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(Path.Combine(source, "Heat 1995"), @"Heat 1995.mkv=Heat.mkv; Heat 1995.nfo=Heat.nfo; extrafanart\fanart1.jpg=fanart1.jpg; poster.jpg=poster.jpg", "folder and files are renamed together");
        Check(!Directory.Exists(folder), "old folder is gone");
        Check(File.Exists(movie.Filename) && File.Exists(movie.NfoPath) && File.Exists(movie.ImagesContainer.Poster.LocalFilePath) && Directory.Exists(movie.ExtrafanartsPath), "all paths follow the folder");

        folder = Folder("single", "Alien");
        Fill(folder, "Alien.mkv", "Alien.nfo", "Alien 1979.nfo");
        string before = State(folder);
        movie = Movie(source, Path.Combine(folder, "Alien.mkv"), true, "Alien 1979");
        Rename("RenameSingle_Movie", ref movie, "$T", "$T");
        Same(folder, before, "folder keeps its name if its files cannot be renamed");
        Check(File.Exists(movie.Filename), "movie path stays valid after a folder conflict");
    }

    static void Episodes()
    {
        string source = Folder("tv"), show = Folder("tv", "Show");
        Fill(show, "Show s01e12.mkv", "Show s01e12.nfo", "Show s01e12-S01E12.nfo", "Show s01e12-thumb.jpg", "Show s01e12-e13.mkv", "Show s01e12-e13.nfo", "Show s01e120.mkv");
        var episode = new Database.DBElement(Enums.ContentType.TVEpisode)
        {
            Filename = Path.Combine(show, "Show s01e12.mkv"), NfoPath = Path.Combine(show, "Show s01e12.nfo"), ShowPath = show, IsOnline = true,
            Source = new Database.DBSource { Path = source }, TVShow = new TVShow { Title = "Show" }, TVEpisode = new EpisodeDetails { Title = "Twelve", Season = 1, Episode = 12 }
        };
        episode.ImagesContainer.Poster.LocalFilePath = Path.Combine(show, "Show s01e12-thumb.jpg");
        Rename("RenameSingle_TVEpisode", ref episode, "Season 1", "$T");
        Same(show, @"Season 1\Twelve-S01E12.nfo=Show s01e12-S01E12.nfo; Season 1\Twelve-thumb.jpg=Show s01e12-thumb.jpg; Season 1\Twelve.mkv=Show s01e12.mkv; Season 1\Twelve.nfo=Show s01e12.nfo; Show s01e12-e13.mkv=Show s01e12-e13.mkv; Show s01e12-e13.nfo=Show s01e12-e13.nfo; Show s01e120.mkv=Show s01e120.mkv", "only the files of the chosen episode move");
        Check(File.Exists(episode.Filename) && File.Exists(episode.NfoPath) && File.Exists(episode.ImagesContainer.Poster.LocalFilePath), "episode paths follow");
    }

    static void Execute(string sql, params object[] values)
    {
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = sql;
            for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("p" + i, values[i]);
            command.ExecuteNonQuery();
        }
    }

    // Ember always stores its flags, an empty flag is not valid.
    static void FillFlags(string table)
    {
        var flags = new List<string>();
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(" + table + ");";
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                    if (reader["type"].ToString().ToUpperInvariant().StartsWith("BOOL") || reader["type"].ToString().ToUpperInvariant().StartsWith("INTEGER")) flags.Add(reader["name"].ToString());
        }
        foreach (string flag in flags) Execute("UPDATE " + table + " SET \"" + flag + "\" = 0 WHERE \"" + flag + "\" IS NULL;");
    }

    static string Names(string sql)
    {
        var names = new List<string>();
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = sql;
            using (var reader = command.ExecuteReader()) while (reader.Read()) names.Add(Path.GetFileNameWithoutExtension(reader.GetString(0)));
        }
        return string.Join(",", names.OrderBy(n => n, StringComparer.Ordinal));
    }

    static void Clean()
    {
        string online = Folder("clean", "online"), empty = Folder("clean", "empty"), offline = Path.Combine(root, "clean", "offline");
        Folder("clean", "online", "Kids"); Folder("clean", "online", "Kids TV");
        Fill(online, "present.mkv", "s01e01.mkv");
        Fill(Path.Combine(online, "Kids"), "excluded.mkv");
        Fill(Path.Combine(online, "Kids TV"), "similar.mkv");
        Execute("INSERT INTO ExcludeDir (Dirname) VALUES (?);", Path.Combine(online, "Kids"));
        string[] sources = { online, empty, offline };
        for (int i = 0; i < sources.Length; i++)
        {
            Execute("INSERT INTO moviesource (idSource, strName, strPath, bRecursive, bFoldername, bSingle, strLastScan) VALUES (?,?,?,1,0,0,'');", i + 1, "m" + i, sources[i]);
            Execute("INSERT INTO tvshowsource (idSource, strName, strPath, strLastScan) VALUES (?,?,?,'');", i + 1, "t" + i, sources[i]);
            Execute("INSERT INTO tvshow (idShow, idSource, TVShowPath, Title) VALUES (?,?,?,?);", i + 1, i + 1, sources[i], "show" + i);
        }
        Action<int, string> movie = (s, f) => Execute("INSERT INTO movie (idSource, MoviePath, Type, Title) VALUES (?,?,0,?);", s, Path.Combine(sources[s - 1], f), f);
        Action<int, string> episode = (s, f) =>
        {
            Execute("INSERT INTO files (strFilename) VALUES (?);", Path.Combine(sources[s - 1], f));
            Execute("INSERT INTO episode (idShow, idFile, idSource, Season, Episode, Title) VALUES (?, last_insert_rowid(), ?, 1, 1, ?);", s, s, f);
            Execute("INSERT INTO seasons (idShow, Season, Title) SELECT ?, 1, 'Season' WHERE NOT EXISTS (SELECT 1 FROM seasons WHERE idShow = ?);", s, s);
        };
        Action fill = () =>
        {
            foreach (string table in new[] { "movie", "episode", "tvshow", "seasons" }) FillFlags(table);
        };
        movie(1, "present.mkv"); movie(1, "gone.mkv"); movie(1, @"Kids\excluded.mkv"); movie(1, @"Kids TV\similar.mkv");
        movie(2, "unmounted.mkv"); movie(3, "offline1.mkv"); movie(3, "offline2.mkv");
        // entries of a NAS recycle bin are removed from the database, the files are not touched
        string bin = Folder("clean", "online", "@Recycle", "Show");
        Fill(bin, "deletedmovie.mkv", "deletedepisode.mkv");
        Execute("INSERT INTO tvshow (idShow, idSource, TVShowPath, Title) VALUES (77,1,?,'@Recycle');", Path.Combine(online, "@Recycle"));
        Execute("INSERT INTO files (strFilename) VALUES (?);", Path.Combine(bin, "deletedepisode.mkv"));
        Execute("INSERT INTO episode (idShow, idFile, idSource, Season, Episode, Title) VALUES (77, last_insert_rowid(), 1, 1, 1, 'x');");
        movie(1, @"@Recycle\Show\deletedmovie.mkv");
        episode(1, "s01e01.mkv"); episode(1, "s01e02.mkv"); episode(2, "unmounted.mkv"); episode(3, "offline1.mkv");
        fill();

        object result = typeof(Database).GetMethod("Clean").Invoke(Master.DB, new object[] { true, true, true, null });
        Check(Names("SELECT MoviePath FROM movie") == "offline1,offline2,present,similar,unmounted", "movies kept: " + Names("SELECT MoviePath FROM movie"));
        Check(Names("SELECT f.strFilename FROM files f JOIN episode e ON e.idFile = f.idFile") == "offline1,s01e01,unmounted", "episodes kept: " + Names("SELECT f.strFilename FROM files f JOIN episode e ON e.idFile = f.idFile"));
        Check(Names("SELECT Title FROM tvshow") == "show0,show1,show2", "shows kept: " + Names("SELECT Title FROM tvshow"));
        Check(File.Exists(Path.Combine(bin, "deletedmovie.mkv")) && File.Exists(Path.Combine(bin, "deletedepisode.mkv")), "files in the recycle bin are not touched");
        Check(FileUtils.Common.IsInNasFolder(@"N:\TV\@Recycle\a.mkv", @"N:\TV") && !FileUtils.Common.IsInNasFolder(@"N:\#recycle\TV\a.mkv", @"N:\#recycle\TV") && !FileUtils.Common.IsInNasFolder(@"N:\TV\Recycle\a.mkv", @"N:\TV"), "only NAS folders below the source");
        var unavailable = result as List<string>;
        Check(unavailable != null && unavailable.OrderBy(p => p).SequenceEqual(new[] { empty, offline }), "unreachable sources are reported");

        // Reconnected sources are cleaned normally.
        Directory.CreateDirectory(offline);
        Fill(offline, "offline1.mkv");
        Fill(empty, "unmounted.mkv");
        typeof(Database).GetMethod("Clean").Invoke(Master.DB, new object[] { true, true, true, null });
        Check(Names("SELECT MoviePath FROM movie") == "offline1,present,similar,unmounted", "reconnected movies: " + Names("SELECT MoviePath FROM movie"));

        // A source that was removed from the settings is still cleaned.
        Execute("PRAGMA foreign_keys = OFF;");
        Execute("DELETE FROM moviesource WHERE idSource = 3;");
        File.Delete(Path.Combine(offline, "offline1.mkv"));
        typeof(Database).GetMethod("Clean").Invoke(Master.DB, new object[] { true, false, false, null });
        Check(Names("SELECT MoviePath FROM movie") == "present,similar,unmounted", "movies of a removed source: " + Names("SELECT MoviePath FROM movie"));
    }
}
