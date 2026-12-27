using System;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using EmberAPI;

// Creates a small invented library for the fixtures that need an existing database, so that no private library is needed.
// Usage: FixtureLibrary.exe <empty folder> <sample video>. Creates Profiles\Default\MyVideos48.emm, the folders "media",
// "movies" and "selection", episodes.txt (TVEpisodeSelection) and people.txt (CleanDatabase --people).
static class FixtureLibrary
{
    static SQLiteConnection db;

    static long Add(string sql, params object[] values)
    {
        using (var command = new SQLiteCommand(sql, db))
        {
            for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("@p" + i, values[i]);
            command.ExecuteNonQuery();
        }
        return db.LastInsertRowId;
    }

    static void Id(string mediaType, long id, string type, string value, bool isDefault = false) =>
        Add("INSERT INTO uniqueid(media_id,media_type,value,type,isDefault) VALUES(@p0,@p1,@p2,@p3,@p4)", id, mediaType, value, type, isDefault);

    static long NewFile(string path, string sample)
    {
        if (sample == null) File.WriteAllBytes(path, new byte[0]); else File.Copy(sample, path);
        return Add("INSERT INTO files(strFilename) VALUES(@p0)", path);
    }

    static void Show(long id, long source, string path, string title, string tvdb, string tmdb, string imdb)
    {
        Add("INSERT INTO tvshow(idShow,idSource,TVShowPath,Title,SortTitle,Plot,Language,Premiered) VALUES(@p0,@p1,@p2,@p3,@p3,'Invented plot','en-US','2011-04-17')", id, source, path, title);
        Id("tvshow", id, "tvdb", tvdb, true);
        Id("tvshow", id, "tmdb", tmdb);
        Id("tvshow", id, "imdb", imdb);
    }

    static void Season(long id, long show, int season, string plot = "Invented season plot") =>
        Add("INSERT INTO seasons(idSeason,idShow,Season,Title,strPlot) VALUES(@p0,@p1,@p2,@p3,@p4)", id, show, season, season < 0 ? "" : "Season " + season, plot);

    static long Episode(long? id, long show, long file, long source, int season, int episode, string title, string aired) =>
        Add("INSERT INTO episode(idEpisode,idShow,idFile,idSource,Season,Episode,SubEpisode,Title,Plot,Aired,DateAdded) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,-1,@p6,'Invented episode plot',@p7,1577836800)",
            (object)id ?? DBNull.Value, show, file, source, season, episode, title, aired);

    static void Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]), sample = Path.GetFullPath(args[1]);
        string New(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        Master.SettingsPath = New(@"Profiles\Default");
        string database = Path.Combine(Master.SettingsPath, "MyVideos48.emm");
        if (File.Exists(database)) throw new InvalidOperationException("The folder already has a library: " + root);
        string media = New("media"), movies = New("movies"), selection = New("selection"), large = New("large");
        Master.eSettings = new Settings();
        Master.DB.Connect_MyVideos();
        try
        {
            db = Master.DB.MyVideosDBConn;
            using (var transaction = db.BeginTransaction())
            {
                long source = Add("INSERT INTO tvshowsource(strName,strPath) VALUES('Shows',@p0)", root);

                // One show with a verified identity, a file-backed episode and a missing one.
                Show(1317, source, media, "The Witcher", "362696", "71912", "tt5180504");
                Season(1452, 1317, 1);
                Season(1453, 1317, 2);
                Season(1454, 1317, 3);
                Season(1455, 1317, -1);
                Id("season", 1454, "tvdb", "2061593");
                Id("season", 1454, "tmdb", "338504");
                Episode(633752, 1317, NewFile(Path.Combine(media, "fixture.mkv"), sample), source, 1, 2, "Invented second episode", "2019-12-20");
                Id("episode", 633752, "tvdb", "7428567", true);
                Id("episode", 633752, "tmdb", "1954612");
                Id("episode", 633752, "imdb", "tt8343768");
                Episode(633753, 1317, -1, source, 1, 3, "Invented third episode", "2019-12-21");
                Id("episode", 633753, "tvdb", "7428568", true);
                Id("episode", 633753, "tmdb", "1954613");

                // Three episodes for the selection in the episode list.
                Show(1400, source, selection, "Fixture selection", "900001", "900001", "tt0900001");
                Season(1500, 1400, 1);
                var rows = Enumerable.Range(0, 3).Select(i =>
                {
                    string path = Path.Combine(selection, "episode-" + i + ".mkv");
                    long file = NewFile(path, null);
                    long episode = Episode(null, 1400, file, source, 1, i + 1, "Fixture episode " + i, "2020-01-0" + (i + 1));
                    return episode + "|" + file + "|" + path;
                }).ToArray();
                File.WriteAllLines(Path.Combine(root, "episodes.txt"), rows);

                // A large show: 73 episodes with a file and 303 specials without one, 216 of them with cast that has provider IDs.
                Show(1222, source, large, "Game of Thrones", "121361", "1399", "tt0944947");
                Season(1600, 1222, -1);
                Season(1601, 1222, 0);
                for (int season = 1; season <= 8; season++) Season(1601 + season, 1222, season);
                for (int i = 0; i < 73; i++)
                    Episode(null, 1222, NewFile(Path.Combine(large, "episode-" + i + ".mkv"), null), source, i / 10 + 1, i % 10 + 1, "Large episode " + i, "2011-04-17");
                for (int i = 1; i <= 303; i++)
                {
                    long episode = Episode(null, 1222, -1, source, 0, i, "Special " + i, "2010-12-05");
                    Id("episode", episode, "tvdb", (5000000 + i).ToString(), true);
                    Add("INSERT INTO rating(media_id,media_type,rating_type,rating_max,rating,votes,isDefault) VALUES(@p0,'episode','themoviedb',10,7.5,12,1)", episode);
                    if (i > 216) continue;
                    long person = Add("INSERT INTO actors(strActor,strIMDB,strTMDB) VALUES(@p0,@p1,@p2)", "Large cast " + i, "nm" + (8000000 + i), (8000000 + i).ToString());
                    Add("INSERT INTO actorlinkepisode(idActor,idEpisode,strRole,iOrder) VALUES(@p0,@p1,'Role',0)", person, episode);
                }

                // Movies, and 389 people of whom each is in use.
                long movieSource = Add("INSERT INTO moviesource(strName,strPath) VALUES('Movies',@p0)", movies);
                var people = new string[389];
                for (int i = 1; i <= 12; i++)
                {
                    string path = Path.Combine(movies, "Invented movie " + i + ".mkv");
                    File.Copy(sample, path);
                    long movie = Add("INSERT INTO movie(idSource,MoviePath,Type,Lock,OutOfTolerance,Title,SortTitle,Year,Language) VALUES(@p0,@p1,0,0,0,@p2,@p2,'2001','en-US')", movieSource, path, "Invented movie " + i);
                    for (int p = i - 1; p < people.Length; p += 12)
                    {
                        long person = Add("INSERT INTO actors(strActor) VALUES(@p0)", "Movie cast " + p);
                        Add("INSERT INTO actorlinkmovie(idActor,idMovie,strRole,iOrder) VALUES(@p0,@p1,'Role',@p2)", person, movie, p);
                        people[p] = person.ToString();
                    }
                }
                File.WriteAllLines(Path.Combine(root, "people.txt"), people);

                // A movie in the first media folder, with images whose files the fixture creates itself (TVArtwork).
                long mediaSource = Add("INSERT INTO moviesource(strName,strPath) VALUES('Media',@p0)", media);
                Add("INSERT INTO movie(idMovie,idSource,MoviePath,Type,Lock,OutOfTolerance,Title,SortTitle,Year,Language) VALUES(26197,@p0,@p1,0,0,0,'Artwork movie','Artwork movie','2001','en-US')",
                    mediaSource, Path.Combine(media, "fixture.mkv"));
                foreach (string type in new[] { "poster", "fanart" })
                    Add("INSERT INTO art(media_id,media_type,type,url) VALUES(26197,'movie',@p0,@p1)", type, Path.Combine(media, "fixture-" + type + ".jpg"));

                // Leftovers for the database cleanup: a file that nothing uses, and people and countries without a movie.
                Add("INSERT INTO files(idFile,strFilename) VALUES(99000001,@p0)", Path.Combine(movies, "unused.mkv"));
                Add("INSERT INTO country(idCountry,strCountry) VALUES(1,'Used country'),(2,'Unused country')");
                Add("INSERT INTO countrylinktvshow(idCountry,idShow) VALUES(1,1317)");
                Add("INSERT INTO actors(strActor) VALUES('Unused person')");
                transaction.Commit();
            }
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("Library created.");
    }
}
