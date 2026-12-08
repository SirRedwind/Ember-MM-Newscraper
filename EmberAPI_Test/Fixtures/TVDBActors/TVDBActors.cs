extern alias TVDBImage;

using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using EmberAPI;
using TVDB.Model;

static class TVDBActors
{
    const string Declaration = "<?xml version='1.0' encoding='utf-8'?>";
    const string SeriesXml = Declaration + "<Data><Series><id>123</id><IMDB_ID>tt1234567</IMDB_ID>" +
        "<SeriesName>Fixture show</SeriesName><Overview>Show plot</Overview></Series>" +
        "<Episode><id>456</id><seasonid>789</seasonid><SeasonNumber>1</SeasonNumber><EpisodeNumber>2</EpisodeNumber>" +
        "<EpisodeName>Fixture episode</EpisodeName><FirstAired>2020-01-02</FirstAired><Overview>Episode plot</Overview>" +
        "<GuestStars>|Fixture guest|</GuestStars><filename>episodes/456.jpg</filename></Episode></Data>";
    const string Cast = "<Actors><Actor><id>8</id><Name>Second</Name><Role>Second role</Role><SortOrder>2</SortOrder></Actor>" +
        "<Actor><id>7</id><Name>First</Name><Role>First role</Role><SortOrder>1</SortOrder><Image>actors/7.jpg</Image></Actor></Actors>";
    const string Banners = Declaration + "<Banners><Banner><id>42</id><BannerPath>graphical/123.jpg</BannerPath>" +
        "<BannerType>series</BannerType><BannerType2>graphical</BannerType2><Language>en</Language></Banner></Banners>";
    static int checks;

    static void Check(string label, object expected, object actual)
    {
        if (!Equals(expected, actual))
            throw new Exception(label + ": expected " + expected + ", got " + actual);
        checks++;
    }

    static void AddFile(ZipArchive zip, string name, string xml)
    {
        using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)))
            writer.Write(xml);
    }

    static byte[] MakeArchive(string actors, string series, string banners)
    {
        using (var bytes = new MemoryStream())
        {
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            {
                if (actors != null) AddFile(zip, "actors.xml", actors);
                if (banners != null) AddFile(zip, "banners.xml", banners);
                if (series != null) AddFile(zip, "en.xml", series);
            }
            return bytes.ToArray();
        }
    }

    static void Reproduce(string path)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "actors.xml"), Cast);
        File.WriteAllText(Path.Combine(path, "banners.xml"), Banners);
        File.WriteAllText(Path.Combine(path, "en.xml"), SeriesXml);
        var response = new SeriesDetails(path, "en");
        try
        {
            var series = response.Series;
            throw new Exception("Expected the pinned library's first Series read to fail");
        }
        catch (NullReferenceException ex)
        {
            Check("exception starts in actor deserializer", true,
                ex.StackTrace.TrimStart().StartsWith("at TVDB.Model.SeriesDetails.DeserializeActors("));
        }
        Check("retry would keep an unpopulated series", 0, response.Series.Episodes.Count);
    }

    static void ReproduceCombined(string path, string archivePath)
    {
        Directory.CreateDirectory(path);
        if (archivePath == null)
        {
            File.WriteAllText(Path.Combine(path, "actors.xml"), Cast);
            File.WriteAllText(Path.Combine(path, "en.xml"), SeriesXml.Substring(Declaration.Length));
            File.WriteAllText(Path.Combine(path, "banners.xml"), Banners.Substring(Declaration.Length));
        }
        else
        {
            ZipFile.ExtractToDirectory(archivePath, path);
        }

        var response = new SeriesDetails(path, "en");
        CheckLegacyFailure("DeserializeActors", () => GC.KeepAlive(response.Actors));
        CheckLegacyFailure("DeserializeSeries", () => GC.KeepAlive(response.Series));
        CheckLegacyFailure("DeserializeBanners", () => GC.KeepAlive(response.Banners));
    }

    static void CheckLegacyFailure(string method, Action read)
    {
        try
        {
            read();
            throw new Exception("Expected TVDB " + method + " to fail");
        }
        catch (NullReferenceException ex)
        {
            Check("exception starts in " + method, true,
                ex.StackTrace.TrimStart().StartsWith("at TVDB.Model.SeriesDetails." + method + "("));
        }
    }

    static void SetField(object instance, string name, object value)
    {
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(instance, value);
    }

    static void TestScrapers(string host, bool hasCast, bool hasSeries, bool hasEpisodes, bool hasBanners)
    {
        var mirror = new Mirror { Address = host, ContainsBannerFile = true, ContainsXmlFile = true };
        var data = new ScraperModule.TVDBs.Scraper(new ScraperModule.TVDB_Data.SpecialSettings { APIKey = "fixture", Language = "en" });
        SetField(data, "_TVDBMirror", mirror);
        var image = new TVDBImage::ScraperModule.TVDBs.Scraper(new TVDBImage::ScraperModule.TVDB_Image.SpecialSettings { ApiKey = "fixture" });
        SetField(image, "_TVDBMirror", mirror);

        var modifiers = new Structures.ScrapeModifiers { withSeasons = true, withEpisodes = true, EpisodePoster = true, MainBanner = true };
        var options = new Structures.ScrapeOptions { bMainTitle = true, bMainPlot = true, bMainActors = true,
            bEpisodeTitle = true, bEpisodePlot = true, bEpisodeActors = true, bEpisodeGuestStars = true };
        var show = data.GetTVShowInfo("123", modifiers, options, false);
        if (hasSeries)
        {
            Check("series ID", 123, show.UniqueIDs.TVDbId);
            Check("series title", "Fixture show", show.Title);
            Check("series plot", "Show plot", show.Plot);
            Check("season ID", 789, show.KnownSeasons[0].UniqueIDs.TVDbId);
            Check("show cast count", hasCast ? 2 : 0, show.Actors.Count);
            if (hasCast)
            {
                Check("cast follows sort order", "First", show.Actors[0].Name);
                Check("actor role", "First role", show.Actors[0].Role);
                Check("actor image URL", host + "/banners/actors/7.jpg", show.Actors[0].URLOriginal);
            }
            CheckEpisode(show.KnownEpisodes[0], hasCast);
        }
        else
            Check("unavailable series metadata produces no show result", null, show);

        var numbered = data.GetTVEpisodeInfo(123, 1, 2, Enums.EpisodeOrdering.Standard, ref options);
        var dated = data.GetTVEpisodeInfo(123, "2020-01-02", ref options);
        if (hasEpisodes)
        {
            CheckEpisode(numbered, hasCast);
            CheckEpisode(dated, hasCast);
        }
        else
        {
            Check("unavailable numbered episode", null, numbered);
            Check("unavailable dated episode", null, dated);
        }

        if (hasSeries)
        {
            options.bMainActors = false;
            options.bEpisodeActors = false;
            var withoutCast = data.GetTVShowInfo("123", modifiers, options, false);
            Check("actor-disabled show still resolves", "Fixture show", withoutCast.Title);
            Check("actor-disabled episodes still resolve", "Fixture episode", withoutCast.KnownEpisodes[0].Title);
            Check("actor-disabled show cast", 0, withoutCast.Actors.Count);
            Check("actor-disabled episode cast", 0, withoutCast.KnownEpisodes[0].Actors.Count);
        }

        var showImages = image.GetAllImages_TV(123, modifiers, "en");
        Check("show banner preserved independently", hasBanners ? host + "/banners/graphical/123.jpg" : null,
            showImages.MainBanners.Count == 0 ? null : showImages.MainBanners[0].URLOriginal);
        Check("show episode poster preserved independently", hasEpisodes ? host + "/banners/episodes/456.jpg" : null,
            showImages.EpisodePosters.Count == 0 ? null : showImages.EpisodePosters[0].URLOriginal);
        var episodeImages = image.GetImages_TVEpisode(123, 1, 2, Enums.EpisodeOrdering.Standard, modifiers);
        Check("standalone episode poster preserved", hasEpisodes ? host + "/banners/episodes/456.jpg" : null,
            episodeImages.EpisodePosters.Count == 0 ? null : episodeImages.EpisodePosters[0].URLOriginal);
    }

    static void CheckEpisode(EmberAPI.MediaContainers.EpisodeDetails episode, bool hasCast)
    {
        Check("episode ID", 456, episode.UniqueIDs.TVDbId);
        Check("episode title", "Fixture episode", episode.Title);
        Check("episode plot", "Episode plot", episode.Plot);
        Check("episode cast count", hasCast ? 2 : 0, episode.Actors.Count);
        Check("episode guest star preserved", "Fixture guest", episode.GuestStars[0].Name);
    }

    static void Serve(TcpListener listener, byte[] body)
    {
        while (true)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch (SocketException) { return; }
            catch (InvalidOperationException) { return; }
            using (client)
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, Encoding.ASCII))
            {
                var request = reader.ReadLine();
                for (var header = reader.ReadLine(); !String.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                if (request != "GET /api/fixture/series/123/all/en.zip HTTP/1.1")
                    throw new InvalidOperationException("Unexpected fixture request " + request);
                var headers = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                stream.Write(headers, 0, headers.Length);
                stream.Write(body, 0, body.Length);
            }
        }
    }

    static void Main(string[] args)
    {
        Check("x86 process", false, Environment.Is64BitProcess);
        WebRequest.DefaultWebProxy = null;
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture-" + Guid.NewGuid());
        Reproduce(Path.Combine(path, "repro"));
        ReproduceCombined(Path.Combine(path, "combined"), args.Length == 2 && args[0] == "--repro-only" ? args[1] : null);
        Console.WriteLine("Reproduced sequential TVDB actor, series, and banner failures.");
        if (args.Length > 0 && args[0] == "--repro-only") return;

        var noDeclaration = SeriesXml.Substring(Declaration.Length);
        var noShow = noDeclaration.Remove(noDeclaration.IndexOf("<Series>"),
            noDeclaration.IndexOf("</Series>") + "</Series>".Length - noDeclaration.IndexOf("<Series>"));
        foreach (var sample in new[] {
            new { Actors = Cast, Series = noDeclaration, Images = Banners.Substring(Declaration.Length), HasCast = true, HasShow = true, HasEpisodes = true, HasBanners = true },
            new { Actors = Declaration + "<!--comment-->" + Cast, Series = "<!--comment-->" + noDeclaration, Images = Banners, HasCast = true, HasShow = true, HasEpisodes = true, HasBanners = true },
            new { Actors = Declaration + Cast, Series = SeriesXml, Images = Banners, HasCast = true, HasShow = true, HasEpisodes = true, HasBanners = true },
            new { Actors = "<Actors/>", Series = SeriesXml, Images = Banners, HasCast = false, HasShow = true, HasEpisodes = true, HasBanners = true },
            new { Actors = "<Actors>", Series = SeriesXml, Images = "<Banners>", HasCast = false, HasShow = true, HasEpisodes = true, HasBanners = false },
            new { Actors = (string)null, Series = "<Data>", Images = Banners, HasCast = false, HasShow = false, HasEpisodes = false, HasBanners = true },
            new { Actors = Cast, Series = noShow, Images = (string)null, HasCast = true, HasShow = false, HasEpisodes = true, HasBanners = false }
        })
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var body = MakeArchive(sample.Actors, sample.Series, sample.Images);
            var server = new Thread(() => Serve(listener, body)) { IsBackground = true };
            server.Start();
            try
            {
                TestScrapers("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port,
                    sample.HasCast, sample.HasShow, sample.HasEpisodes, sample.HasBanners);
            }
            finally
            {
                listener.Stop();
                server.Join();
            }
        }
        Console.WriteLine("Passed " + checks + " TVDB actor regression assertions.");
    }
}
