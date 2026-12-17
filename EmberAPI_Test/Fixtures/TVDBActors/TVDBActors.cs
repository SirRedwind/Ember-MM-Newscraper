extern alias TVDBImage;

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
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

    static byte[] MakeArchive(string actors, string series, string banners, string language = "en")
    {
        using (var bytes = new MemoryStream())
        {
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            {
                if (actors != null) AddFile(zip, "actors.xml", actors);
                if (banners != null) AddFile(zip, "banners.xml", banners);
                if (series != null) AddFile(zip, language + ".xml", series);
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

    static void TestArtworkSettings(bool baseline)
    {
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-" + Guid.NewGuid())).FullName;
        var module = new TVDBImage::ScraperModule.TVDB_Image();
        using (var settings = new AdvancedSettings())
        {
            settings.SetBooleanSetting("DoShowPoster", false, "scraper.Image.TVDB");
            settings.SetBooleanSetting("DoShowFanart", true, "scraper.Image.TVDB");
        }
        module.Init("scraper.Image.TVDB");
        Check("fanart option loads independently", !baseline, TVDBImage::ScraperModule.TVDB_Image.ConfigModifier.MainFanart);
        Check("disabled poster option stays disabled", false, TVDBImage::ScraperModule.TVDB_Image.ConfigModifier.MainPoster);
        if (baseline) return;

        using (var setup = new TVDBImage::ScraperModule.frmSettingsHolder())
        {
            SetField(module, "_setup", setup);
            var checkboxes = setup.GetType();
            const BindingFlags controls = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            ((CheckBox)checkboxes.GetProperty("chkScrapeShowPoster", controls).GetValue(setup)).Checked = true;
            ((CheckBox)checkboxes.GetProperty("chkScrapeShowFanart", controls).GetValue(setup)).Checked = false;
            module.SaveSetupScraper(false);
            AdvancedSettings.Start();
            module.LoadSettings();
            Check("poster option survives saving", true, TVDBImage::ScraperModule.TVDB_Image.ConfigModifier.MainPoster);
            Check("fanart stays off after saving with posters on", false, TVDBImage::ScraperModule.TVDB_Image.ConfigModifier.MainFanart);
            Check("poster preference controls keyart", true, TVDBImage::ScraperModule.TVDB_Image.ConfigModifier.MainKeyart);
        }
    }

    static TVDBImage::ScraperModule.TVDBs.Scraper NewArtworkScraper(string host, int deadlineMs, Func<bool> cancel = null, string key = "fixture")
    {
        var type = typeof(TVDBImage::ScraperModule.TVDBs.Scraper);
        var settings = new TVDBImage::ScraperModule.TVDB_Image.SpecialSettings { ApiKey = key };
        var scraper = (TVDBImage::ScraperModule.TVDBs.Scraper)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { settings, cancel, TimeSpan.FromMilliseconds(deadlineMs) }, null);
        SetField(scraper, "_TVDBMirror", new Mirror { Address = host });
        return scraper;
    }

    static void TestArtworkReliability()
    {
        TestArtworkSettings(false);
        string numbered = SeriesXml.Replace("<EpisodeNumber>2</EpisodeNumber>",
            "<EpisodeNumber>2</EpisodeNumber><DVD_season>3</DVD_season><DVD_episodenumber>4.2</DVD_episodenumber><absolute_number>18</absolute_number>");
        string specials = "<Episode><id>457</id><SeasonNumber>0</SeasonNumber><EpisodeNumber>1</EpisodeNumber><filename>episodes/special.jpg</filename></Episode>";
        string series = numbered.Replace("</Data>", specials + "</Data>");
        string neutral = "<Banner><id>43</id><BannerPath>fanart/neutral.jpg</BannerPath><BannerType>fanart</BannerType><BannerType2>1920x1080</BannerType2></Banner>";
        string de = Banners.Replace("graphical/123.jpg", "graphical/de.jpg").Replace("<Language>en</Language>", "<Language>de</Language>");
        byte[] english = MakeArchive(Cast, series, Banners.Replace("</Banners>", neutral + "</Banners>"));
        byte[] german = MakeArchive(Cast, series, de, "de");
        var modifiers = new Structures.ScrapeModifiers { EpisodePoster = true, MainBanner = true, MainFanart = true };
        using (var server = new ArtworkServer(english, german))
        {
            var scraper = NewArtworkScraper(server.Host, 1200);
            var aired = scraper.GetAllImages_TV(123, modifiers, "de", Enums.EpisodeOrdering.Standard);
            Check("aired episode maps to S01E02", true, aired.EpisodePosters.Any(img => img.Season == 1 && img.Episode == 2));
            Check("aired ordering keeps specials", true, aired.EpisodePosters.Any(img => img.Season == 0 && img.Episode == 1));
            Check("localized banner remains available", true, aired.MainBanners.Any(img => img.ShortLang == "de"));
            Check("English banner remains available", true, aired.MainBanners.Any(img => img.ShortLang == "en"));
            Check("neutral fanart remains available", server.Host + "/banners/fanart/neutral.jpg", aired.MainFanarts.Single().URLOriginal);
            var dvd = scraper.GetAllImages_TV(123, modifiers, "de", Enums.EpisodeOrdering.DVD);
            Check("DVD artwork matches the library's integer coordinates", true, dvd.EpisodePosters.All(img => img.Season == 3 && img.Episode == 4));
            Check("DVD skips unmapped specials and duplicate candidates", 1, dvd.EpisodePosters.Count);
            var absolute = scraper.GetAllImages_TV(123, modifiers, "de", Enums.EpisodeOrdering.Absolute);
            Check("absolute ordering matches library season one", true, absolute.EpisodePosters.All(img => img.Season == 1 && img.Episode == 18));
            Check("absolute skips unmapped episodes and duplicate candidates", 1, absolute.EpisodePosters.Count);
            Check("standalone absolute episode still resolves", 18,
                scraper.GetImages_TVEpisode(123, 1, 18, Enums.EpisodeOrdering.Absolute, modifiers).EpisodePosters.Single().Episode);
        }

        using (var server = new ArtworkServer(english, german) { StallGerman = true })
        {
            var timer = Stopwatch.StartNew();
            var images = NewArtworkScraper(server.Host, 350).GetAllImages_TV(123, modifiers, "de");
            Check("body stall hits the retrieval deadline", true, timer.ElapsedMilliseconds >= 250 && timer.ElapsedMilliseconds < 1800);
            Check("timed-out archive connection closes", true, server.StallClosed.Wait(1500));
            Check("English fallback remains available after timeout", "en", images.MainBanners.Single().ShortLang);
            Check("neutral fanart survives the localized timeout", 1, images.MainFanarts.Count);
            Console.WriteLine("350 ms artwork deadline plus English fallback returned in {0} ms.", timer.ElapsedMilliseconds);
        }

        using (var server = new ArtworkServer(english, german) { StallGerman = true })
        using (var cancel = new CancellationTokenSource())
        {
            var scraper = NewArtworkScraper(server.Host, 4000, () => cancel.IsCancellationRequested);
            var pending = Task.Run(() => scraper.GetAllImages_TV(123, modifiers, "de"));
            Check("localized archive body is active", true, server.StallStarted.Wait(1500));
            var timer = Stopwatch.StartNew();
            cancel.Cancel();
            try { pending.GetAwaiter().GetResult(); throw new Exception("Artwork cancellation did not propagate"); }
            catch (OperationCanceledException) { Check("active artwork returns promptly", true, timer.ElapsedMilliseconds < 600); }
            Check("user cancellation closes the active connection", true, server.StallClosed.Wait(1500));
            Check("cancellation sends no English fallback request", 1, server.Targets.Count);
            Console.WriteLine("Active artwork cancellation returned in {0} ms.", timer.ElapsedMilliseconds);
        }

        using (var server = new ArtworkServer(english, german) { FailGerman = true })
        {
            var artwork = NewArtworkScraper(server.Host, 1200).GetAllImages_TV(123, modifiers, "de");
            Check("localized HTTP failure still yields English artwork", "en", artwork.MainBanners.Single().ShortLang);
            var data = new ScraperModule.TVDBs.Scraper(new ScraperModule.TVDB_Data.SpecialSettings { APIKey = "fixture", Language = "de" });
            SetField(data, "_TVDBMirror", new Mirror { Address = server.Host });
            Check("metadata HTTP failure returns a provider miss", null, data.GetTVShowInfo("123", modifiers, new Structures.ScrapeOptions(), false));
        }

        var provider = (Interfaces.CancellableArtworkProvider)new TVDBImage::ScraperModule.TVDB_Image();
        var item = new Database.DBElement(Enums.ContentType.TVShow);
        var candidates = new EmberAPI.MediaContainers.SearchResultsContainer();
        var cancelled = provider.ScrapeArtwork(ref item, ref candidates, modifiers, () => true);
        Check("TVDB module reports worker cancellation", true, cancelled.Cancelled && cancelled.breakChain);
    }

    static EmberAPI.MediaContainers.SearchResultsContainer ScrapeEpisode(TVDBImage::ScraperModule.TVDBs.Scraper scraper, int id, string language)
    {
        var method = scraper.GetType().GetMethod("GetEpisodeArtwork", BindingFlags.Instance | BindingFlags.NonPublic);
        return (EmberAPI.MediaContainers.SearchResultsContainer)method.Invoke(scraper, new object[] {
            id, 1, 2, Enums.EpisodeOrdering.Standard,
            new Structures.ScrapeModifiers { EpisodePoster = true, MainFanart = true }, language
        });
    }

    static void TestArchiveCache()
    {
        const string neutral = "<Banner><id>43</id><BannerPath>fanart/neutral.jpg</BannerPath><BannerType>fanart</BannerType><BannerType2>1920x1080</BannerType2></Banner>";
        const string poster = "<Banner><id>44</id><BannerPath>posters/shared.jpg</BannerPath><BannerType>poster</BannerType><Language>en</Language></Banner>";
        string banners = Banners.Replace("</Banners>", neutral + poster + "</Banners>");
        var english = MakeArchive(Cast, SeriesXml, banners);
        var german = MakeArchive(Cast, SeriesXml.Replace("456.jpg", "456-de.jpg"), banners.Replace("<Language>en</Language>", "<Language>de</Language>"), "de");
        var modifiers = new Structures.ScrapeModifiers { MainBanner = true, MainPoster = true, MainFanart = true, EpisodePoster = true, withEpisodes = true };
        using (var server = new ArtworkServer(english, german))
        {
            var scraper = NewArtworkScraper(server.Host, 1200);
            var show = scraper.GetAllImages_TV(123, modifiers, "EN");
            Check("cold English show requests one archive", 1, server.Targets.Count);
            Check("cold English show has episode artwork", 1, show.EpisodePosters.Count);
            show.MainFanarts.Clear();
            var warm = NewArtworkScraper(server.Host, 1200).GetAllImages_TV(123, modifiers, "en");
            Check("warm English show sends no request", 1, server.Targets.Count);
            Check("caller mutations do not affect subsequent projections", 1, warm.MainFanarts.Count);

            var localized = scraper.GetAllImages_TV(123, modifiers, "de");
            Check("localized show only needs missing language", 2, server.Targets.Count);
            Check("neutral fanart shared by languages appears once", 1, localized.MainFanarts.Count);
            Check("same poster path with distinct tags stays available", "de,en", string.Join(",", localized.MainPosters.Select(img => img.ShortLang)));
            Check("distinct localized and English stills survive", 2, localized.EpisodePosters.Count);
            scraper.GetAllImages_TV(123, modifiers, "de");
            Check("warm localized show sends no request", 2, server.Targets.Count);

            var stillAndFanart = ScrapeEpisode(scraper, 124, "en");
            Check("cold episode with fanart requests English once", 3, server.Targets.Count);
            Check("combined episode scrape retains a still", 1, stillAndFanart.EpisodePosters.Count);
            Check("combined episode scrape retains fanart", 1, stillAndFanart.MainFanarts.Count);
            ScrapeEpisode(scraper, 125, "de");
            var episodeTargets = server.Targets.Where(target => target.Contains("/125/")).ToArray();
            Check("cold localized episode requests two archives", 2, episodeTargets.Length);
            Check("only one English archive for localized episode", 1, episodeTargets.Count(target => target.Contains("/en.zip")));

            NewArtworkScraper(server.Host, 1200, key: "another-key").GetAllImages_TV(123, modifiers, "en");
            Check("different credential has its own request", true, server.Targets.Any(target => target.Contains("/another-key/series/123/")));
            using (var other = new ArtworkServer(english, german))
            {
                NewArtworkScraper(other.Host, 1200).GetAllImages_TV(123, modifiers, "en");
                Check("different mirror has its own request", 1, other.Targets.Count);
            }

            int beforeMetadata = server.Targets.Count;
            var data = new ScraperModule.TVDBs.Scraper(new ScraperModule.TVDB_Data.SpecialSettings { APIKey = "fixture", Language = "en" });
            SetField(data, "_TVDBMirror", new Mirror { Address = server.Host });
            var options = new Structures.ScrapeOptions { bMainTitle = true, bMainActors = true, bEpisodeTitle = true };
            var metadata = data.GetTVShowInfo("123", modifiers, options, false);
            Check("metadata uses its isolated cache", beforeMetadata + 1, server.Targets.Count);
            Check("metadata title is retained", "Fixture show", metadata.Title);
            var episode = data.GetTVEpisodeInfo(123, 1, 2, Enums.EpisodeOrdering.Standard, ref options);
            Check("episode metadata is retained", "Fixture episode", episode.Title);
            Check("episode metadata reuses the series archive", beforeMetadata + 1, server.Targets.Count);

            int beforeCancellation = server.Targets.Count;
            try
            {
                NewArtworkScraper(server.Host, 1200, () => true).GetAllImages_TV(123, modifiers, "en");
                throw new Exception("Warm archive ignored cancellation");
            }
            catch (OperationCanceledException)
            {
                Check("warm scrape honors cancellation without network activity", beforeCancellation, server.Targets.Count);
            }
        }

        using (var server = new ArtworkServer(MakeArchive(Cast, SeriesXml, "<Banners>"), german))
        {
            var scraper = NewArtworkScraper(server.Host, 1200);
            var partial = ScrapeEpisode(scraper, 123, "en");
            Check("malformed banners leave episode still usable", 1, partial.EpisodePosters.Count);
            Check("malformed banners give no fanart", 0, partial.MainFanarts.Count);
            Check("partial combined retrieval needs only one request", 1, server.Targets.Count);
            server.English = english;
            Check("repaired banners are fetched on retry", 1, ScrapeEpisode(scraper, 123, "en").MainFanarts.Count);
            Check("cold malformed result was not cached", 2, server.Targets.Count);

            server.English = MakeArchive(Cast, SeriesXml, null);
            scraper.GetImages_TVEpisode(124, 1, 2, Enums.EpisodeOrdering.Standard, modifiers);
            server.English = english;
            Check("newly requested missing section refreshes a warm archive", 1, ScrapeEpisode(scraper, 124, "en").MainFanarts.Count);
            Check("warm archive with missing banners triggered one refresh", 4, server.Targets.Count);

            server.FailGerman = true;
            Check("localized HTTP failure retains English still", 1, scraper.GetAllImages_TV(123, modifiers, "de").EpisodePosters.Count);
            server.FailGerman = false;
            Check("failed localized response is retryable", 2, scraper.GetAllImages_TV(123, modifiers, "de").EpisodePosters.Count);
            Check("localized failure and retry each made a request", 6, server.Targets.Count);

            server.English = MakeArchive(Cast, SeriesXml, null);
            scraper.GetImages_TVEpisode(125, 1, 2, Enums.EpisodeOrdering.Standard, modifiers);
            server.English = MakeArchive(Cast, "<Data>", banners);
            var recovered = ScrapeEpisode(scraper, 125, "en");
            Check("partial refresh preserves the previously valid still", 1, recovered.EpisodePosters.Count);
            Check("partial refresh supplies its newly valid fanart", 1, recovered.MainFanarts.Count);
            server.English = english;
            ScrapeEpisode(scraper, 125, "en");
            Check("a partial refresh remains retryable", 9, server.Targets.Count);

            var data = new ScraperModule.TVDBs.Scraper(new ScraperModule.TVDB_Data.SpecialSettings { APIKey = "fixture", Language = "en" });
            SetField(data, "_TVDBMirror", new Mirror { Address = server.Host });
            var options = new Structures.ScrapeOptions { bMainTitle = true, bMainActors = true };
            server.English = MakeArchive("<Actors>", SeriesXml, banners);
            Check("malformed cast leaves the metadata title usable", "Fixture show", data.GetTVShowInfo("123", modifiers, options, false).Title);
            server.English = english;
            data.GetTVShowInfo("123", modifiers, options, false);
            data.GetTVShowInfo("123", modifiers, options, false);
            Check("metadata retries malformed cast and reuses the repaired archive", 11, server.Targets.Count);
        }

        using (var server = new ArtworkServer(english, german))
        {
            var archive = typeof(TVDBImage::ScraperModule.TVDBs.Scraper).Assembly.GetType("ScraperModule.TVDBs.TVDBSeriesArchive");
            var download = archive.GetMethod("Download", BindingFlags.Static | BindingFlags.NonPublic);
            var args = new object[] { 123, "en", "fixture", new Mirror { Address = server.Host }, NLog.LogManager.GetCurrentClassLogger(),
                true, false, true, CancellationToken.None, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(800) };
            Action read = () => ((Task)download.Invoke(null, args)).GetAwaiter().GetResult();
            read();
            read();
            Check("archive within TTL is reused", 1, server.Targets.Count);
            Thread.Sleep(950);
            read();
            Check("expired archive requires a fresh request", 2, server.Targets.Count);

            var scraper = NewArtworkScraper(server.Host, 1200);
            for (int id = 200; id <= 232; id++) scraper.GetAllImages_TV(id, modifiers, "en");
            int filled = server.Targets.Count;
            scraper.GetAllImages_TV(232, modifiers, "en");
            Check("newest archive survives the cache bound", filled, server.Targets.Count);
            scraper.GetAllImages_TV(200, modifiers, "en");
            Check("oldest archive is evicted at the cache bound", filled + 1, server.Targets.Count);
        }
        Console.WriteLine("Loopback request counts: cold English show 1, cold English episode with fanart 1, cold localized episode with fanart 2, warm scrapes 0.");
    }

    sealed class ArtworkServer : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        readonly byte[] german;
        public volatile byte[] English;
        public volatile bool StallGerman, StallEnglish, FailGerman;
        public int DelayMs;
        public readonly ManualResetEventSlim StallStarted = new ManualResetEventSlim();
        public readonly ManualResetEventSlim StallClosed = new ManualResetEventSlim();
        public readonly ConcurrentQueue<string> Targets = new ConcurrentQueue<string>();
        public string Host { get { return "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port; } }

        public ArtworkServer(byte[] english, byte[] german)
        {
            English = english;
            this.german = german;
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }

        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                ThreadPool.QueueUserWorkItem(_ => Respond(client));
            }
        }

        void Respond(TcpClient client)
        {
            using (client)
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, Encoding.ASCII))
            {
                try
                {
                    string target = reader.ReadLine();
                    for (var header = reader.ReadLine(); !string.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                    Targets.Enqueue(target);
                    if (DelayMs > 0) Thread.Sleep(DelayMs);
                    bool localized = target.Contains("/de.zip ");
                    var body = localized ? german : English;
                    bool failed = localized && FailGerman;
                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + (failed ? "503 Unavailable" : "200 OK") +
                        "\r\nContent-Length: " + (failed ? 0 : body.Length) + "\r\nConnection: close\r\n\r\n");
                    stream.Write(headers, 0, headers.Length);
                    if (failed) return;
                    if (localized ? StallGerman : StallEnglish)
                    {
                        stream.WriteByte(body[0]);
                        StallStarted.Set();
                        stream.ReadTimeout = 3000;
                        try { if (stream.ReadByte() == -1) StallClosed.Set(); }
                        catch (IOException ex) when (ex.InnerException is SocketException &&
                            ((SocketException)ex.InnerException).SocketErrorCode == SocketError.ConnectionReset) { StallClosed.Set(); }
                        return;
                    }
                    stream.Write(body, 0, body.Length);
                }
                catch (IOException) { }
            }
        }

        public void Dispose()
        {
            listener.Stop();
            accept.Join();
        }
    }

    static void TestParallelShow()
    {
        var settings = new AdvancedSettings();
        settings.SetSetting("APIKey", "fixture-key", "scraper.Data.TVDB");
        settings.SetBooleanSetting("FallBackEn", true, "scraper.Data.TVDB", false, Enums.ContentType.TV);
        var englishXml = SeriesXml.Replace("tt1234567", "tt2345678").Replace("<Series>", "<Series><Language>en</Language>");
        var germanXml = englishXml.Replace("<Language>en</Language>", "<Language>de</Language>").
            Replace("Fixture show", "Lokaler Titel").Replace("Show plot", "");
        var english = MakeArchive(Cast, englishXml, Banners);
        var german = MakeArchive(Cast, germanXml, Banners, "de");
        using (var warmup = new ArtworkServer(english, german)) RunTVDBShow(warmup, false);
        using (var serialServer = new ArtworkServer(english, german) { DelayMs = 140 })
        using (var parallelServer = new ArtworkServer(english, german) { DelayMs = 140 })
        {
            var serial = RunTVDBShow(serialServer, false);
            var parallel = RunTVDBShow(parallelServer, true);
            Check("deterministic merged TVDB metadata", serial.Metadata, parallel.Metadata);
            Check("localized title and English plot", true, parallel.Metadata.StartsWith("Lokaler Titel|Show plot|"));
            Check("serial waits for the ratings provider", false, serial.Overlap);
            Check("parallel overlaps the archive requests and ratings provider", true, parallel.Overlap);
            Check("serial and parallel make the same two archive requests", 2, serialServer.Targets.Count);
            Check("prepared worker uses the locale and fallback exactly once", "de,en",
                string.Join(",", parallelServer.Targets.Select(path => path.Contains("/de.zip ") ? "de" : "en")));
            Check("earlier ratings see the original IMDb ID", "tt1234567", parallel.RatingsId);
            Check("later provider sees TVDB identity before running", "tt2345678", parallel.DownstreamId);
            Check("single execution per ratings provider", 1, parallel.RatingsCalls);
            Check("no further TVDB GETs on a warm run", parallel.Metadata, RunTVDBShow(parallelServer, true).Metadata);
            Check("warm localized and fallback archives reused", 2, parallelServer.Targets.Count);
            Console.WriteLine("TVDB controlled cold retrieval: serial {0} ms, parallel {1} ms, two archive requests each.", serial.Elapsed, parallel.Elapsed);
            var locked = RunTVDBShow(parallelServer, true, locked: true);
            Check("locked title, plot and ratings preserved", true, locked.Metadata.StartsWith("Stored title|Stored plot|imdb:1:10:2:True"));
        }
        using (var server = new ArtworkServer(english, german) { StallGerman = true })
        {
            var cancelled = RunTVDBShow(server, true, cancel: true);
            Check("show scrape cancellation", ModulesManager.MetadataScrapeOutcome.Cancelled, cancelled.Outcome);
            Check("cancel closes the active archive response", true, server.StallClosed.Wait(1500));
            Check("cancel prevents merge and downstream work", true, cancelled.Metadata.StartsWith("Stored title|Stored plot|") && cancelled.DownstreamId == null);
            Check("cancelled localized archive starts no fallback", 1, server.Targets.Count);
        }
        using (var server = new ArtworkServer(english, german) { StallEnglish = true })
        {
            var cancelled = RunTVDBShow(server, true, cancel: true);
            Check("cancellation during English fallback", ModulesManager.MetadataScrapeOutcome.Cancelled, cancelled.Outcome);
            Check("fallback transport closes on cancellation", true, server.StallClosed.Wait(1500));
            Check("fallback cancellation preserves stored metadata", true, cancelled.Metadata.StartsWith("Stored title|Stored plot|") && cancelled.DownstreamId == null);
            Check("localized and fallback requests were made once", 2, server.Targets.Count);
        }
        using (var server = new ArtworkServer(english, german) { FailGerman = true })
        {
            var failed = RunTVDBShow(server, true);
            Check("ratings survive a failed archive", ModulesManager.MetadataScrapeOutcome.Success, failed.Outcome);
            Check("failed TVDB retrieval supplies no IDs or text", true, failed.Metadata.StartsWith("Stored title|Stored plot|") && failed.DownstreamId == "tt1234567");
            Check("failed archive was requested once", 1, server.Targets.Count);
        }
        var wrong = MakeArchive(Cast, germanXml.Replace("<id>123</id>", "<id>555</id>"), Banners, "de");
        using (var server = new ArtworkServer(english, wrong))
        {
            var mismatch = RunTVDBShow(server, true);
            Check("wrong series is rejected before merging", "tt1234567", mismatch.DownstreamId);
            Check("wrong series cannot trigger fallback", 1, server.Targets.Count);
        }
        using (var server = new ArtworkServer(english, german))
        {
            var reversedPriority = RunTVDBShow(server, true, tvdbFirst: true);
            Check("ratings behind TVDB use the resolved identity in serial", "tt2345678", reversedPriority.RatingsId);
            Check("ratings behind TVDB do not overlap its archive requests", false, reversedPriority.Overlap);
        }
        using (var server = new ArtworkServer(english, german))
        {
            Master.eSettings.TVShowScraperMergePreview = true;
            var tvdb = new ScraperModule.TVDB_Data();
            SetField(tvdb, "_showArchiveMirrorAddress", server.Host);
            var capability = (Interfaces.TVShowMetadataByConfirmedId)tvdb;
            var ids = new EmberAPI.MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) { TVDbId = 123 };
            var fields = new Structures.ScrapeOptions { bMainTitle = true, bMainPlot = true };
            var de = capability.PrepareConfirmedTVShowFetch(ids, "de", fields, () => false);
            var en = capability.PrepareConfirmedTVShowFetch(ids, "en", fields, () => false);
            ids.TVDbId = 999;
            settings.SetSetting("APIKey", "changed-key", "scraper.Data.TVDB");
            settings.SetBooleanSetting("FallBackEn", false, "scraper.Data.TVDB", false, Enums.ContentType.TV);
            var tasks = new[] { Task.Run(de), Task.Run(en) };
            Task.WaitAll(tasks);
            Check("request-local localized title and fallback", "Lokaler Titel|Show plot", tasks[0].Result.Result.Title + "|" + tasks[0].Result.Result.Plot);
            Check("request-local English title", "Fixture show", tasks[1].Result.Result.Title);
            Check("TVDB title uses record evidence", "record:de", tasks[0].Result.Result.ScrapedFieldLanguages["Title"]);
            Check("TVDB plot identifies the actual fallback record", "record:en", tasks[0].Result.Result.ScrapedFieldLanguages["Plot"]);
            Check("prepared operations retain API key and ID snapshot", true, server.Targets.All(path => path.Contains("/fixture-key/series/123/")));
        }
    }

    static (long Elapsed, string Metadata, bool Overlap, string RatingsId, int RatingsCalls, string DownstreamId, ModulesManager.MetadataScrapeOutcome Outcome)
        RunTVDBShow(ArtworkServer server, bool parallel, bool locked = false, bool cancel = false, bool tvdbFirst = false)
    {
        Master.eSettings = new Settings { TVScraperParallel = parallel, TVLockShowTitle = locked, TVLockShowPlot = locked,
            TVLockShowRating = locked, TVScraperRatingDefaultType = "imdb" };
        var tvdb = new ScraperModule.TVDB_Data { ScraperEnabled = true };
        SetField(tvdb, "_showArchiveMirrorAddress", server.Host);
        var ratings = new ShowRatingsProbe(server);
        string downstreamId = null;
        var downstream = new ShowProbe(ids => { downstreamId = ids.IMDbId; return default; });
        var manager = new ModulesManager();
        var providers = tvdbFirst ? new Interfaces.ScraperModule_Data_TV[] { tvdb, ratings, downstream } :
            new Interfaces.ScraperModule_Data_TV[] { ratings, tvdb, downstream };
        foreach (var provider in providers)
            manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV
                { ProcessorModule = provider, ModuleOrder = manager.externalScrapersModules_Data_TV.Count });
        var item = new Database.DBElement(Enums.ContentType.TVShow) { IsOnline = true, Language = "de-DE",
            TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Stored title", Plot = "Stored plot" } };
        item.TVShow.UniqueIDs.IMDbId = "tt1234567";
        item.TVShow.UniqueIDs.TVDbId = 123;
        item.TVShow.Ratings.Items.Add(new EmberAPI.MediaContainers.RatingDetails { Type = "imdb", Value = 1, Max = 10, Votes = 2, IsDefault = true });
        item.Seasons.Add(new Database.DBElement(Enums.ContentType.TVSeason) { TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = -1 } });
        var fields = new Structures.ScrapeOptions { bMainTitle = true, bMainPlot = true, bMainRating = true };
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var watch = Stopwatch.StartNew();
        var outcome = manager.ScrapeData_TVShowWithOutcome(ref item, ref modifiers, Enums.ScrapeType.SingleField, fields, false,
            () => cancel && server.StallStarted.IsSet);
        var show = item.TVShow;
        var signature = show.Title + "|" + show.Plot + "|" + string.Join(",", show.Ratings.Items.Select(r =>
            FormattableString.Invariant($"{r.Type}:{r.Value}:{r.Max}:{r.Votes}:{r.IsDefault}"))) + "|" + show.UniqueIDs.IMDbId;
        return (watch.ElapsedMilliseconds, signature, ratings.Overlap, ratings.Imdb, ratings.Calls, downstreamId, outcome);
    }

    class ShowProbe : Interfaces.ScraperModule_Data_TV
    {
        readonly Func<EmberAPI.MediaContainers.UniqueidContainer, Interfaces.ModuleResult_Data_TVShow> read;
        public ShowProbe(Func<EmberAPI.MediaContainers.UniqueidContainer, Interfaces.ModuleResult_Data_TVShow> read) { this.read = read; }
        public string ModuleName => GetType().Name;
        public string ModuleVersion => "1";
        public bool ScraperEnabled { get; set; } = true;
        public virtual Interfaces.ModuleResult_Data_TVShow Scraper_TVShow(ref Database.DBElement show, ref Structures.ScrapeModifiers modifiers,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions options) => read(show.TVShow.UniqueIDs);
        public Interfaces.ModuleResult_Data_TVEpisode Scraper_TVEpisode(ref Database.DBElement item, Structures.ScrapeOptions options) => default;
        public Interfaces.ModuleResult_Data_TVSeason Scraper_TVSeason(ref Database.DBElement item, Structures.ScrapeOptions options) => default;
        public event Interfaces.ScraperModule_Data_TV.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperEventEventHandler ScraperEvent { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperSetupChangedEventHandler ScraperSetupChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public void Init(string assemblyName) { }
        public void ScraperOrderChanged() { }
        public Containers.SettingsPanel InjectSetupScraper() => null;
        public void SaveSetupScraper(bool dispose) { }
    }

    sealed class ShowRatingsProbe : ShowProbe, Interfaces.TVShowPublicRatingsByConfirmedIds
    {
        readonly ArtworkServer server;
        public bool Overlap;
        public int Calls;
        public string Imdb;
        public ShowRatingsProbe(ArtworkServer server) : base(_ => default) { this.server = server; }
        public override Interfaces.ModuleResult_Data_TVShow Scraper_TVShow(ref Database.DBElement show, ref Structures.ScrapeModifiers modifiers,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions options) => Fetch(show.TVShow.UniqueIDs.IMDbId, () => false);
        public Func<Interfaces.ModuleResult_Data_TVShow> PrepareTVShowRatingsFetch(EmberAPI.MediaContainers.UniqueidContainer ids,
            Structures.ScrapeOptions options, Func<bool> cancellationPending)
        {
            var id = ids.IMDbId;
            return () => Fetch(id, cancellationPending);
        }
        Interfaces.ModuleResult_Data_TVShow Fetch(string id, Func<bool> cancellationPending)
        {
            Calls++;
            Imdb = id;
            var requestsAtStart = server.Targets.Count;
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 365)
            {
                if (cancellationPending()) return new Interfaces.ModuleResult_Data_TVShow { Cancelled = true };
                Thread.Sleep(10);
            }
            Overlap = server.Targets.Count > requestsAtStart;
            var show = new EmberAPI.MediaContainers.TVShow();
            show.Ratings.Add(new EmberAPI.MediaContainers.RatingDetails { Type = "imdb", Value = 8.1, Max = 10, Votes = 42 });
            return new Interfaces.ModuleResult_Data_TVShow { Result = show };
        }
    }

    static void VerifyLive()
    {
        const int seriesId = 80379;
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var logging = new NLog.Config.LoggingConfiguration();
        var console = new NLog.Targets.ConsoleTarget { Layout = "${message}" };
        logging.AddRule(NLog.LogLevel.Warn, NLog.LogLevel.Error, console);
        NLog.LogManager.Configuration = logging;

        var imageModule = new TVDBImage::ScraperModule.TVDB_Image();
        imageModule.Init("scraper.Image.TVDB");
        var dataModule = new ScraperModule.TVDB_Data();
        dataModule.Init("scraper.Data.TVDB");
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var image = new TVDBImage::ScraperModule.TVDBs.Scraper((TVDBImage::ScraperModule.TVDB_Image.SpecialSettings)
            imageModule.GetType().GetField("_SpecialSettings", fields).GetValue(imageModule));
        var settings = (ScraperModule.TVDB_Data.SpecialSettings)dataModule.GetType().GetField("_SpecialSettings", fields).GetValue(dataModule);
        settings.Language = "en";
        var data = new ScraperModule.TVDBs.Scraper(settings);
        var mirror = new Mirror { Address = "https://thetvdb.com", ContainsBannerFile = true, ContainsXmlFile = true };
        SetField(image, "_TVDBMirror", mirror);
        SetField(data, "_TVDBMirror", mirror);

        var options = new Structures.ScrapeOptions { bMainTitle = true, bMainActors = true, bEpisodeTitle = true };
        var modifiers = new Structures.ScrapeModifiers { withEpisodes = true, MainPoster = true, MainFanart = true, SeasonPoster = true, EpisodePoster = true };
        var show = data.GetTVShowInfo(seriesId.ToString(), modifiers, options, false);
        var episode = data.GetTVEpisodeInfo(seriesId, 1, 2, Enums.EpisodeOrdering.Standard, ref options);
        var artwork = image.GetAllImages_TV(seriesId, modifiers, "en");
        var still = image.GetImages_TVEpisode(seriesId, 1, 2, Enums.EpisodeOrdering.Standard, modifiers);
        bool metadata = show?.UniqueIDs.TVDbId == seriesId && show.KnownEpisodes.Count > 0 && episode?.UniqueIDs.TVDbId > 0;
        Console.WriteLine("Live series and episode metadata verified: {0}; show posters: {1}; season posters: {2}; fanart: {3}; standalone stills: {4}.",
            metadata, artwork.MainPosters.Count, artwork.SeasonPosters.Count, artwork.MainFanarts.Count, still.EpisodePosters.Count);
        if (!metadata || artwork.MainPosters.Count == 0 || still.EpisodePosters.Count == 0) Environment.ExitCode = 2;
    }

    static void TestEpisodeIdentity()
    {
        var series = SeriesXml.Replace("</Episode>", "<DVD_season>3</DVD_season><DVD_episodenumber>4.2</DVD_episodenumber><absolute_number>18</absolute_number></Episode>");
        var duplicate = "<Episode><id>457</id><seasonid>790</seasonid><SeasonNumber>2</SeasonNumber><EpisodeNumber>1</EpisodeNumber>" +
            "<DVD_season>3</DVD_season><DVD_episodenumber>4</DVD_episodenumber><absolute_number>18</absolute_number>" +
            "<EpisodeName>Second episode</EpisodeName><FirstAired>2020-01-02</FirstAired></Episode>";
        using (var server = new ArtworkServer(MakeArchive(Cast, series.Replace("</Data>", duplicate + "</Data>"), Banners), null))
        {
            var data = new ScraperModule.TVDBs.Scraper(new ScraperModule.TVDB_Data.SpecialSettings { APIKey = "fixture", Language = "en" });
            SetField(data, "_TVDBMirror", new Mirror { Address = server.Host });
            var options = new Structures.ScrapeOptions { bEpisodeTitle = true };
            var first = data.GetTVEpisodeInfo(123, 1, 2, Enums.EpisodeOrdering.Standard, ref options);
            Check("aired key resolves the correct episode", 456, first.UniqueIDs.TVDbId);
            Check("standalone archive result carries its series identity", 123, first.ScrapedParentIds.TVDbId);
            Check("archive locale is request evidence only", "requested:en", first.ScrapedFieldLanguages["Title"]);
            Check("DVD precision is retained in the provider result", 4.2, first.EpisodeDVD);
            Check("exact integer DVD lookup skips the neighboring fraction", 457,
                data.GetTVEpisodeInfo(123, 3, 4, Enums.EpisodeOrdering.DVD, ref options).UniqueIDs.TVDbId);
            Check("duplicate absolute numbering is ambiguous", null,
                data.GetTVEpisodeInfo(123, 1, 18, Enums.EpisodeOrdering.Absolute, ref options));
            Check("same-day episodes across seasons are ambiguous", null, data.GetTVEpisodeInfo(123, "2020-01-02", ref options));
            Check("episode verification reuses the existing archive", 1, server.Targets.Count);
        }
    }

    static void TestPreparedEpisode()
    {
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "child-settings")).FullName;
        var settings = new AdvancedSettings();
        settings.SetSetting("APIKey", "fixture-key", "scraper.Data.TVDB");
        settings.SetBooleanSetting("FallBackEn", true, "scraper.Data.TVDB", false, Enums.ContentType.TV);
        var archive = MakeArchive(Cast, SeriesXml, Banners);
        using (var server = new ArtworkServer(archive, archive))
        {
            var provider = new ScraperModule.TVDB_Data();
            SetField(provider, "_showArchiveMirrorAddress", server.Host);
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode) {
                Language = "en-US", Ordering = Enums.EpisodeOrdering.Standard,
                TVShow = new EmberAPI.MediaContainers.TVShow(),
                TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 2 } };
            episode.TVShow.UniqueIDs.TVDbId = 123;
            episode.TVEpisode.UniqueIDs.TVDbId = 456;
            var capability = (Interfaces.TVEpisodeMetadataByConfirmedId)provider;
            var options = new Structures.ScrapeOptions { bEpisodeTitle = true, bEpisodePlot = true };
            var fetch = capability.PrepareConfirmedEpisodeFetch(episode, options, () => false);
            Check("preparation sends no requests", 0, server.Targets.Count);
            var result = fetch().Result;
            Check("numbered episode identity", 456, result.UniqueIDs.TVDbId);
            Check("direct episode title and plot", "Fixture episode|Episode plot", result.Title + "|" + result.Plot);
            Check("one archive request", 1, server.Targets.Count);
            episode.Ordering = Enums.EpisodeOrdering.Absolute;
            Check("absolute ordering stays serial", null, capability.PrepareConfirmedEpisodeFetch(episode, options, () => false));
        }
        using (var server = new ArtworkServer(archive, archive) { StallEnglish = true })
        {
            var provider = new ScraperModule.TVDB_Data();
            SetField(provider, "_showArchiveMirrorAddress", server.Host);
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode) {
                Language = "en-US", Ordering = Enums.EpisodeOrdering.Standard,
                TVShow = new EmberAPI.MediaContainers.TVShow(),
                TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 2 } };
            episode.TVShow.UniqueIDs.TVDbId = 123;
            episode.TVEpisode.UniqueIDs.TVDbId = 456;
            var capability = (Interfaces.TVEpisodeMetadataByConfirmedId)provider;
            var fetch = capability.PrepareConfirmedEpisodeFetch(episode, new Structures.ScrapeOptions { bEpisodePlot = true }, () => server.StallStarted.IsSet);
            Check("active episode request cancels", true, fetch().Cancelled);
            Check("cancel closes active archive", true, server.StallClosed.Wait(1500));
        }
    }

    static void TestPreparedCatalog()
    {
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "catalog-settings")).FullName;
        var settings = new AdvancedSettings();
        settings.SetSetting("APIKey", "fixture-key", "scraper.Data.TVDB");
        settings.SetBooleanSetting("FallBackEn", true, "scraper.Data.TVDB", false, Enums.ContentType.TV);
        var englishXml = SeriesXml.Replace("</Episode>", "<DVD_season>3</DVD_season><DVD_episodenumber>4.2</DVD_episodenumber><absolute_number>18</absolute_number></Episode>");
        var english = MakeArchive(Cast, englishXml, Banners);
        var german = MakeArchive(Cast, englishXml.Replace("Fixture episode", "Lokaler Titel").Replace("Episode plot", ""), Banners, "de");
        var ids = new EmberAPI.MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) { TVDbId = 123, TMDbId = 42 };
        var fields = new Structures.ScrapeOptions { bEpisodeTitle = true, bEpisodePlot = true };
        var mods = new Structures.ScrapeModifiers { MainNFO = true, EpisodeNFO = true, withEpisodes = true, withSeasons = true };
        string Signature(EmberAPI.MediaContainers.TVShow show)
        {
            var episode = show.KnownEpisodes.Single();
            return string.Join("|", show.UniqueIDs.TVDbId, show.KnownSeasons.Single().UniqueIDs.TVDbId,
                episode.UniqueIDs.TVDbId, episode.Season, episode.Episode, episode.SeasonDVD, episode.EpisodeDVD, episode.EpisodeAbsolute, episode.Title, episode.Plot);
        }
        using (var serial = new ArtworkServer(english, german))
        using (var parallel = new ArtworkServer(english, german))
        {
            var scraper = new ScraperModule.TVDBs.Scraper(new ScraperModule.TVDB_Data.SpecialSettings { APIKey = "fixture-key", Language = "de", FallBackEng = true });
            SetField(scraper, "_TVDBMirror", new Mirror { Address = serial.Host });
            var expected = scraper.GetTVShowInfo("123", mods, fields, false);
            var provider = new ScraperModule.TVDB_Data();
            SetField(provider, "_showArchiveMirrorAddress", parallel.Host);
            var catalog = (Interfaces.TVShowEpisodeCatalogByConfirmedId)provider;
            var fetch = catalog.PrepareConfirmedEpisodeCatalogFetch(ids, "de-DE", mods, fields, () => false, () => { throw new Exception("Unexpected extra archive slot"); });
            Check("archive preparation sends no requests", 0, parallel.Targets.Count);
            Check("archive catalog preserves serial mapping and language fallback", Signature(expected), Signature(fetch().Result));
            Check("archive requested once per locale", 2, parallel.Targets.Count);
            Check("serial archive request count equivalent", serial.Targets.Count, parallel.Targets.Count);
        }
        using (var server = new ArtworkServer(english, german) { StallGerman = true })
        {
            var provider = new ScraperModule.TVDB_Data();
            SetField(provider, "_showArchiveMirrorAddress", server.Host);
            var catalog = (Interfaces.TVShowEpisodeCatalogByConfirmedId)provider;
            var result = catalog.PrepareConfirmedEpisodeCatalogFetch(ids, "de-DE", mods, fields, () => server.StallStarted.IsSet, () => null)();
            Check("active whole catalog cancellation", true, result.Cancelled);
            Check("cancel closes the archive response", true, server.StallClosed.Wait(1500));
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        Check("x86 process", false, Environment.Is64BitProcess);
        if (args.Length > 0 && args[0] == "--live")
        {
            VerifyLive();
            return;
        }
        WebRequest.DefaultWebProxy = null;
        if (args.Length > 0 && args[0] == "--whole-catalog-parallel")
        {
            TestPreparedCatalog();
            Console.WriteLine("Passed " + checks + " TVDB whole catalog assertions.");
            return;
        }
        if (args.Length > 0 && args[0] == "--child-parallel")
        {
            TestPreparedEpisode();
            Console.WriteLine("Passed " + checks + " TVDB prepared episode assertions.");
            return;
        }
        if (args.Length > 0 && args[0] == "--episode-identity")
        {
            TestEpisodeIdentity();
            Console.WriteLine("Passed " + checks + " TVDB episode identity assertions.");
            return;
        }
        if (args.Length > 0 && args[0] == "--parallel-show")
        {
            TestParallelShow();
            Console.WriteLine("Passed " + checks + " TVDB parallel show assertions.");
            return;
        }
        if (args.Length > 0 && args[0] == "--artwork-settings-baseline")
        {
            TestArtworkSettings(true);
            Console.WriteLine("Reproduced the TVDB fanart settings defect in " + checks + " assertions.");
            return;
        }
        if (args.Length > 0 && args[0] == "--artwork-reliability")
        {
            TestArtworkReliability();
            Console.WriteLine("Passed " + checks + " TVDB artwork reliability assertions.");
            return;
        }
        if (args.Length > 0 && args[0] == "--archive-cache")
        {
            TestArchiveCache();
            Console.WriteLine("Passed " + checks + " TVDB archive cache assertions.");
            return;
        }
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
