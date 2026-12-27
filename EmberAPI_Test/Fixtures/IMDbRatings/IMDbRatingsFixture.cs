using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EmberAPI;

// The ratings file of IMDb is fetched once a day, compared without changing anything, and stored completely or not at all.
static class IMDbRatingsFixture
{
    static int checks, failed;
    static string profile, database;
    static readonly CancellationToken none = CancellationToken.None;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
        catch (Exception ex) { Console.WriteLine("FAILED unexpected " + ex.GetType().Name + ": " + ex.Message); return false; }
    }

    sealed class Server : HttpMessageHandler
    {
        public int Requests; public byte[] Content; public HttpStatusCode Status = HttpStatusCode.OK; public long? Length; public Uri Address;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++; Address = request.RequestUri;
            token.ThrowIfCancellationRequested();
            var response = new HttpResponseMessage(Status) { Content = new StreamContent(new MemoryStream(Content)) };
            response.Content.Headers.ContentLength = Length ?? Content.Length;
            return Task.FromResult(response);
        }
    }

    static byte[] Zip(string text)
    {
        var memory = new MemoryStream();
        using (var zip = new GZipStream(memory, CompressionMode.Compress)) { var bytes = Encoding.UTF8.GetBytes(text); zip.Write(bytes, 0, bytes.Length); }
        return memory.ToArray();
    }

    const string Header = "tconst\taverageRating\tnumVotes\n";
    static readonly byte[] ratings = Zip(Header + "tt0000001\t7.9\t11897\ntt0000002\t6.0\t100\ntt0000003\t5.5\t50\ntt0000004\t8.0\t2147483647\ntt0000005\t10.0\t7\ntt0000006\t11.0\t7\ntt0000007\tx\t7\ntt10000008\t9.1\t123\ntt0000010\t8.8\t10\ntt0000011\t7.7\t11\ntt0000012\t6.6\t12\n");

    static void Execute(string sql, params object[] values)
    {
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = sql;
            foreach (object value in values) command.Parameters.AddWithValue(null, value);
            command.ExecuteNonQuery();
        }
    }

    static string Text(string sql)
    {
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = sql;
            var rows = new List<string>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) rows.Add(string.Join(":", Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader[i], System.Globalization.CultureInfo.InvariantCulture))));
            return string.Join(" ", rows);
        }
    }

    static string Ratings(string type, int id) { return Text("SELECT rating_type, rating, votes, CAST(isDefault AS integer) FROM rating WHERE media_type='" + type + "' AND media_id=" + id + " ORDER BY idRating;"); }

    static void AddID(string type, int id, string imdb) { Execute("INSERT INTO uniqueid (media_id, media_type, value, type, isDefault) VALUES (?,?,?,'imdb',1);", id, type, imdb); }
    static void AddRating(string type, int id, string name, double value, int votes, bool shown) { Execute("INSERT INTO rating (media_id, media_type, rating_type, rating_max, rating, votes, isDefault) VALUES (?,?,?,10,?,?,?);", id, type, name, value, votes, shown); }
    static void AddMovie(int id, string imdb, bool locked = false)
    {
        Execute("INSERT INTO movie (idMovie, idSource, MoviePath, Type, Title, Lock, Rating, Votes) VALUES (?,1,?,0,?,?,'5','9');", id, "gone\\" + id + ".mkv", "M" + id, locked);
        if (imdb != null) AddID("movie", id, imdb);
    }

    static void Ids()
    {
        foreach (var pair in new[] { new[] { "tt0111161", "tt0111161" }, new[] { " TT0111161 ", "tt0111161" }, new[] { "111161", "tt0111161" }, new[] { "0111161", "tt0111161" }, new[] { "tt10000008", "tt10000008" }, new[] { "tt00111161", "tt0111161" } })
            Check(IMDbRatings.CleanId(pair[0]) == pair[1], "ID " + pair[0] + " -> " + IMDbRatings.CleanId(pair[0]));
        foreach (var bad in new[] { null, "", "tt", "0", "tt0000000", "nm0000001", "tt12a4567", "tt1234567890123", "\u0661\u0662" })
            Check(IMDbRatings.CleanId(bad) == null, "no ID: " + bad);
    }

    static string Fetch(Server server, string folder, CancellationToken token = default(CancellationToken))
    {
        try { return Task.Run(() => IMDbRatings.GetFileAsync(new HttpClient(server), folder, null, token)).GetAwaiter().GetResult(); }
        catch (AggregateException ex) { throw ex.InnerException; }
    }

    static string Download()
    {
        string folder = Path.GetFullPath("Temp");
        var server = new Server { Content = ratings };
        string file = Fetch(server, folder);
        Check(server.Requests == 1 && File.ReadAllBytes(file).SequenceEqual(ratings), "the file is downloaded");
        Check(server.Address.Host == "datasets.imdbws.com", "only the data site of IMDb is asked");
        Fetch(server, folder);
        Check(server.Requests == 1, "it is not downloaded again within a day");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-25));
        Fetch(server, folder);
        Check(server.Requests == 2 && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromMinutes(5), "it is downloaded again after a day");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(3));
        Fetch(server, folder);
        Check(server.Requests == 3, "a file from the future does not stop updates");

        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
        Check(Throws<HttpRequestException>(() => Fetch(new Server { Content = new byte[1], Status = HttpStatusCode.Forbidden }, folder)), "a refused download is an error");
        Check(Throws<InvalidDataException>(() => Fetch(new Server { Content = ratings, Length = ratings.Length + 10 }, folder)), "an incomplete download is an error");
        Check(Throws<OperationCanceledException>(() => Fetch(new Server { Content = ratings }, folder, new CancellationToken(true))), "cancelling ends the download");
        Check(Directory.GetFiles(folder).Length == 1 && File.ReadAllBytes(file).SequenceEqual(ratings), "failed downloads leave nothing behind");
        Fetch(server, folder);
        return file;
    }

    static void Reading(string file)
    {
        var found = IMDbRatings.Read(file, new HashSet<string> { "tt0000001", "tt0000006", "tt0000007", "tt10000008", "tt0000099" }, none);
        Check(found.Count == 2 && found["tt0000001"].Value == 7.9 && found["tt0000001"].Votes == 11897 && found["tt10000008"].Value == 9.1, "only wanted and valid ratings are read");
        foreach (var content in new[] { Encoding.ASCII.GetBytes("<html>blocked</html>"), Zip("id\tother\n1\t2\n"), Zip(Header), Zip("") })
        {
            string bad = Path.GetFullPath("bad.gz"); File.WriteAllBytes(bad, content);
            Check(Throws<InvalidDataException>(() => IMDbRatings.Read(bad, new HashSet<string>(), none)), "a wrong file is refused: " + content.Length);
            Check(!File.Exists(bad), "a wrong file is removed: " + content.Length);
        }
    }

    static void Library(string file)
    {
        Execute("INSERT INTO moviesource (idSource, strName, strPath, bRecursive, bFoldername, bSingle, strLastScan) VALUES (1,'m','gone',1,0,0,'');");
        AddMovie(1, "tt0000001"); AddRating("movie", 1, "default", 7.8, 11000, true); AddRating("movie", 1, "themoviedb", 6.1, 5, false);
        AddMovie(2, "2"); AddRating("movie", 2, "imdb", 6.0, 90, true); AddRating("movie", 2, "default", 6.0, 90, true);
        AddMovie(3, "tt0000003"); AddRating("movie", 3, "imdb", 5.5, 50, true);
        AddMovie(4, "tt0000004", true);
        AddMovie(5, "tt0000005"); AddRating("movie", 5, "trakt", 8.2, 20, true);
        AddMovie(6, "tt0000006"); AddMovie(7, null); AddMovie(8, "nothing");
        Execute("INSERT INTO tvshow (idShow, idSource, TVShowPath, Title, Lock, Rating, Votes) VALUES (1,1,'gone\\s','S',0,'5','9');");
        AddID("tvshow", 1, "tt0000010"); AddRating("tvshow", 1, "themoviedb", 7.0, 3, true);
        for (int i = 1; i <= 3; i++)
        {
            Execute("INSERT INTO episode (idEpisode, idShow, idFile, idSource, Episode, Season, Title, Lock, Rating, Votes) VALUES (?,1,?,1,?,1,'E',0,'5','9');", i, i == 3 ? -1 : i, i);
            AddID("episode", i, i == 2 ? "tt0000012" : "tt0000011");
        }
        AddRating("episode", 2, "imdb", 4.0, 1, true); AddRating("episode", 2, "default", 4.0, 1, true);

        string before = Text("SELECT * FROM rating;") + Text("SELECT * FROM movie;");
        var result = Master.DB.IMDbRatings_Compare(file, none);
        Check(before == Text("SELECT * FROM rating;") + Text("SELECT * FROM movie;"), "comparing changes nothing");
        var movies = result.Summaries[Enums.ContentType.Movie];
        Check(movies.Total == 8 && movies.Current == 1 && movies.NoID == 2 && movies.NoRating == 1, string.Format("movies {0} {1} {2} {3}", movies.Total, movies.Current, movies.NoID, movies.NoRating));
        Check(result.Summaries[Enums.ContentType.TVEpisode].Total == 2, "missing episodes are not counted");
        Check(string.Join(",", result.GetChanges(false).Select(c => c.ContentType + "" + c.ID + (c.IsNew ? "n" : ""))) == "Movie1n,Movie2,Movie5n,TVShow1n,TVEpisode1n,TVEpisode2", "changes " + string.Join(",", result.GetChanges(false).Select(c => c.ContentType + "" + c.ID + (c.IsNew ? "n" : ""))));
        Check(result.GetChanges(true).Count == 7, "locked ones only on request");

        // an error in the middle takes everything back
        Execute("CREATE TRIGGER fail_rating BEFORE INSERT ON rating WHEN NEW.media_type='episode' BEGIN SELECT RAISE(ABORT,'test'); END;");
        Check(Throws<System.Data.SQLite.SQLiteException>(() => Master.DB.IMDbRatings_Apply(result.GetChanges(false))), "a database error is reported");
        Check(before == Text("SELECT * FROM rating;") + Text("SELECT * FROM movie;"), "an error leaves the old ratings");
        Execute("DROP TRIGGER fail_rating;");

        // no backup, no change
        string backups = Path.Combine(profile, "Backups");
        Check(Directory.GetFiles(backups, "*_BeforeRatings.emm").Length == 1, "a backup is made first");
        Directory.Delete(backups, true); File.WriteAllText(backups, "");
        Check(Throws<DatabaseBackupException>(() => Master.DB.IMDbRatings_Apply(result.GetChanges(false))), "without a backup nothing is done");
        Check(before == Text("SELECT * FROM rating;") + Text("SELECT * FROM movie;"), "without a backup the old ratings stay");
        File.Delete(backups);

        string culture = (7.9).ToString();
        Master.DB.IMDbRatings_Apply(result.GetChanges(false));
        Check(Ratings("movie", 1) == "default:7.8:11000:0 themoviedb:6.1:5:0 imdb:7.9:11897:1", "the new rating replaces the shown old one: " + Ratings("movie", 1));
        Check(Text("SELECT Rating, Votes FROM movie WHERE idMovie=1;") == culture + ":11897", "the list shows it: " + Text("SELECT Rating, Votes FROM movie WHERE idMovie=1;"));
        Check(Ratings("movie", 2) == "imdb:6:100:1 default:6:90:0", "a changed rating: " + Ratings("movie", 2));
        Check(Ratings("movie", 4) == "" && Text("SELECT Rating FROM movie WHERE idMovie=4;") == "5", "a locked movie is left alone");
        Check(Ratings("movie", 5) == "trakt:8.2:20:1 imdb:10:7:0" && Text("SELECT Rating FROM movie WHERE idMovie=5;") == "5", "a rating chosen on purpose stays shown: " + Ratings("movie", 5));
        Check(Ratings("tvshow", 1) == "themoviedb:7:3:1 imdb:8.8:10:0" && Text("SELECT Rating FROM tvshow;") == "5", "TV keeps the website chosen in the settings: " + Ratings("tvshow", 1));
        Check(Ratings("episode", 1) == "imdb:7.7:11:0" && Text("SELECT Rating FROM episode WHERE idEpisode=1;") == "5", "episode: " + Ratings("episode", 1));
        Check(Ratings("episode", 2) == "imdb:6.6:12:1 default:4:1:0" && Text("SELECT Votes FROM episode WHERE idEpisode=2;") == "12", "episode with IMDb shown: " + Ratings("episode", 2));
        Check(Ratings("episode", 3) == "", "a missing episode is left alone");

        result = Master.DB.IMDbRatings_Compare(file, none);
        Check(result.GetChanges(false).Count == 0 && result.GetChanges(true).Count == 1, "a second run has nothing to do");
        Master.DB.IMDbRatings_Apply(result.GetChanges(true));
        Check(Ratings("movie", 4) == "imdb:8:2147483647:1" && Text("SELECT CAST(Lock AS integer) FROM movie WHERE idMovie=4;") == "1", "on request a locked movie gets it and stays locked");
    }

    static IMDbRatingsComparison.Item Changed(Enums.ContentType type, long id) { return new IMDbRatingsComparison.Item { ContentType = type, ID = id }; }

    static void NfoFiles()
    {
        string folder = Directory.CreateDirectory("films").FullName, video = Path.Combine(folder, "Film.mkv"), nfo = Path.Combine(folder, "Film.nfo"), name = null;
        File.WriteAllText(video, "video");
        var element = new Database.DBElement(Enums.ContentType.Movie) { Filename = video, IsSingle = false, Movie = new EmberAPI.MediaContainers.Movie { Title = "Film" }, Source = Master.DB.Load_Source_Movie(1) };
        element.Movie.UniqueIDs.IMDbId = "tt0000001";
        element = Master.DB.Save_Movie(element, false, true, false, false, false);
        Check(File.Exists(nfo) && !File.ReadAllText(nfo).Contains("7.9"), "an NFO without the rating");
        Master.DB.IMDbRatings_Apply(new[] { new IMDbRatingsComparison.Item { ContentType = Enums.ContentType.Movie, ID = element.ID, IsNew = true, Value = 7.9, Votes = 11897 } });
        const string own = "<actor>\r\n    <name>A &amp; B</name>\r\n    <rating>not mine</rating>\r\n    <tmdbid>87335</tmdbid>\r\n  </actor>\r\n  <!-- votes --><shelf>Attic</shelf>";
        File.WriteAllText(nfo, File.ReadAllText(nfo).Replace("</movie>", own + "</movie>") + "\r\nhttps://www.themoviedb.org/movie/1");
        string start = File.ReadAllText(nfo);
        string other = Path.Combine(folder, "Film-poster.jpg"); File.WriteAllText(other, "poster");
        string database = Text("SELECT * FROM movie;");
        Check(RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name) == RatingsNfo.Result.Written && name == "Film", "the NFO is written");
        string text = File.ReadAllText(nfo);
        Check(text.Contains("7.9") && text.Contains("11897") && text.Contains("<title>Film</title>") && text.Contains(own) && text.EndsWith("movie/1"), "it has the new rating and keeps the rest: " + text);
        Check(database == Text("SELECT * FROM movie;") && Directory.GetFiles(folder).Length == 3 && File.ReadAllText(other) == "poster", "nothing else is changed");

        Func<string, string> bare = value => System.Text.RegularExpressions.Regex.Replace(value, @"\s*<ratings />|\s*<ratings>.*?</ratings>|\s*<rating>[\d.]*</rating>|\s*<votes>\d*</votes>", "", System.Text.RegularExpressions.RegexOptions.Singleline).Replace("\r\n", "");
        Check(bare(text) == bare(start), "only the ratings are different");
        RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name);
        Check(File.ReadAllText(nfo) == text, "a second run changes nothing");
        const string site = "<rating name=\"trakt\" max=\"10\" default=\"true\"><value>6.7</value><votes>84</votes></rating>", unnamed = "<rating name=\"default\" max=\"10\" default=\"false\"><value>2.2</value><votes>3</votes></rating>";
        File.WriteAllText(nfo, text.Replace("<ratings>", "<ratings>" + site + unnamed));
        RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name);
        string merged = File.ReadAllText(nfo);
        Check(merged.Contains("6.7") && merged.Contains("7.9") && !merged.Contains("2.2") && merged.Split(new[] { "default=\"true\"" }, StringSplitOptions.None).Length == 3, "ratings of other websites stay, only one is the shown one: " + merged);
        RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name);
        Check(File.ReadAllText(nfo) == merged, "a second run changes nothing here either");
        File.WriteAllText(nfo, text.Replace("<shelf>", "<shelf>&bad;"));
        Check(RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name) == RatingsNfo.Result.Failed && File.ReadAllText(nfo).Contains("&bad;"), "a damaged NFO is reported and left alone");
        File.WriteAllText(nfo, text, new UTF8Encoding(true));

        Execute("UPDATE rating SET rating=8.1 WHERE media_type='movie' AND media_id=" + element.ID);
        File.SetAttributes(nfo, FileAttributes.ReadOnly);
        Check(RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name) == RatingsNfo.Result.Failed && File.ReadAllText(nfo) == text, "a read-only NFO is reported");
        File.SetAttributes(nfo, FileAttributes.Normal);
        using (File.Open(nfo, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name) == RatingsNfo.Result.Failed, "an NFO in use is reported");
        Master.eSettings.MovieNFOFrodo = false;
        Check(RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name) == RatingsNfo.Result.NoNfo, "no NFO files in the settings");
        Master.eSettings.MovieNFOFrodo = true;
        File.Delete(nfo);
        Check(RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name) == RatingsNfo.Result.NoNfo && !File.Exists(nfo), "a missing NFO is not created");
        File.Delete(video);
        Check(RatingsNfo.Write(Changed(Enums.ContentType.Movie, element.ID), false, ref name) == RatingsNfo.Result.NotReachable, "a missing video is reported");

        string series = Directory.CreateDirectory("series").FullName, episodeFile = Path.Combine(series, "Series S01E01.mkv"), episodeNfo = Path.ChangeExtension(episodeFile, ".nfo"), showNfo = Path.Combine(series, "tvshow.nfo");
        File.WriteAllText(episodeFile, "video");
        Execute("INSERT INTO tvshowsource (idSource, strName, strPath, strLastScan) VALUES (1,'s',?,'');", Path.GetDirectoryName(series));
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = series, TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Series" }, Source = Master.DB.Load_Source_TVShow(1) };
        show = Master.DB.Save_TVShow(ref show, false, true, false, false);
        var episode = Master.DB.Save_TVEpisode(new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = episodeFile, ShowID = show.ID, ShowPath = series, Source = show.Source, TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Title = "One", Season = 1, Episode = 1 } }, false, true, false, false, false, false);
        Check(File.Exists(showNfo) && File.Exists(episodeNfo), "NFOs of a show and an episode");
        AddRating("tvshow", (int)show.ID, "imdb", 8.3, 1234, true); AddRating("episode", (int)episode.ID, "imdb", 9.2, 4321, true);
        Check(RatingsNfo.Write(Changed(Enums.ContentType.TVShow, show.ID), false, ref name) == RatingsNfo.Result.Written && name == "Series" && File.ReadAllText(showNfo).Contains("8.3"), "TV show");
        Check(RatingsNfo.Write(Changed(Enums.ContentType.TVEpisode, episode.ID), false, ref name) == RatingsNfo.Result.Written && name == "Series S01E01.mkv" && File.ReadAllText(episodeNfo).Contains("9.2"), "episode");
        // two episodes in one file: only the changed one gets the new rating
        var second = Master.DB.Save_TVEpisode(new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = episodeFile, ShowID = show.ID, ShowPath = series, Source = show.Source, TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Title = "Two", Season = 1, Episode = 2 } }, false, true, false, false, false, false);
        AddRating("episode", (int)second.ID, "imdb", 7.4, 777, true);
        string own2 = Path.Combine(series, "Series S01E01-S01E02.nfo"), own1 = Path.Combine(series, "Series S01E01-S01E01.nfo"), untouched = File.ReadAllText(own1);
        Check(RatingsNfo.Write(Changed(Enums.ContentType.TVEpisode, second.ID), false, ref name) == RatingsNfo.Result.Written, "second episode of a file");
        string both = File.ReadAllText(episodeNfo);
        Check(both.IndexOf("9.2") > 0 && both.IndexOf("9.2") < both.IndexOf("<title>Two") && both.IndexOf("7.4") > both.IndexOf("9.2") && both.Split(new[] { "<ratings>" }, StringSplitOptions.None).Length == 4, "each episode keeps its own rating");
        Check(File.ReadAllText(own2).Contains("7.4") && File.ReadAllText(own1) == untouched, "the NFO of the single episode is written too");
    }

    static void Picture(Control control, string file)
    {
        using (var image = new System.Drawing.Bitmap(control.Width, control.Height)) { control.DrawToBitmap(image, new System.Drawing.Rectangle(System.Drawing.Point.Empty, control.Size)); image.Save(file); }
    }

    static void Window()
    {
        var type = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe")).GetTypes().Single(t => t.Name == "dlgIMDbRatings");
        using (var window = (Form)Activator.CreateInstance(type)) Check(window.Controls.Count == 1 && window.Text == "Update IMDb Ratings", "the window opens");

        // after saving, the window offers the NFO files; closing it writes none
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (bool agree in new[] { false, true })
            using (var window = (Form)Activator.CreateInstance(type))
            {
                Func<string, object> field = name => type.GetFields(hidden).Single(f => f.Name.TrimStart('_') == name).GetValue(window);
                var comparison = new IMDbRatingsComparison(); comparison.Changes.Add(Changed(Enums.ContentType.Movie, 1));
                type.GetField("_comparison", hidden).SetValue(window, comparison);
                var shown = typeof(Form).GetField("EVENT_SHOWN", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                var events = (System.ComponentModel.EventHandlerList)typeof(System.ComponentModel.Component).GetProperty("Events", hidden).GetValue(window);
                events.RemoveHandler(shown, events[shown]);
                window.StartPosition = FormStartPosition.Manual; window.Location = new System.Drawing.Point(-5000, -5000);
                window.Show();
                type.GetMethod("Save", hidden).Invoke(window, new object[] { window, EventArgs.Empty });
                var limit = DateTime.Now.AddSeconds(20);
                while ((bool)field("isSaving") && DateTime.Now < limit) { Application.DoEvents(); Thread.Sleep(10); }
                var button = (Button)field("btnUpdate");
                Check((bool)type.GetProperty("HasChanged").GetValue(window) && button.Visible && button.Enabled && button.Text == "Write NFO Files", "the NFO files are offered");
                ((CheckBox)field("chkLocked")).Visible = true;
                if (agree) { Picture(window, "ratings.png"); button.PerformClick(); } else window.Close();
                var items = (List<IMDbRatingsComparison.Item>)type.GetProperty("ItemsForNfo").GetValue(window);
                Check(agree ? items != null && items.Count == 1 : items == null, "NFO files only if the user wants it: " + agree);
                Check(!(bool)type.GetProperty("WithSync").GetValue(window), "Kodi only if the user wants it");
            }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        profile = Directory.CreateDirectory("profile").FullName;
        database = Path.Combine(profile, "MyVideos48.emm");
        Master.SettingsPath = profile;
        Master.eSettings = new Settings { MovieUseFrodo = true, MovieNFOFrodo = true, TVUseFrodo = true, TVShowNFOFrodo = true, TVEpisodeNFOFrodo = true };
        AdvancedSettings.Start();
        Check(Master.eSettings.MovieScraperRatingDefaultType == "imdb" && Master.eSettings.TVScraperRatingDefaultType == "themoviedb", "settings this test relies on");
        try
        {
            Ids();
            string file = Download();
            Reading(file);
            Check(Master.DB.Connect_MyVideos(), "new database");
            Library(file);
            NfoFiles();
            Window();
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("Passed {0} IMDb rating checks, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
