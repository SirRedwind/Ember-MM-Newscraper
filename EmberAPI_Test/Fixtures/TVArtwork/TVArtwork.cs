using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EmberAPI;
using Artwork = EmberAPI.MediaContainers.Image;
using Results = EmberAPI.MediaContainers.SearchResultsContainer;

// Run beside the x86 application and its Translations with --baseline for the ninth checkpoint.
static class TVArtwork
{
    static readonly BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Type picker;
    static string cache;
    static int checks;
    static NLog.Targets.MemoryTarget log;
    static readonly byte[] Jpeg = Fixture(ImageFormat.Jpeg);
    static readonly byte[] Gif = Fixture(ImageFormat.Gif);

    [STAThread]
    static void Main(string[] args)
    {
        Check("x86", Environment.Is64BitProcess, false);
        bool baseline = args.Contains("--baseline");
        Application.EnableVisualStyles();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        WebRequest.DefaultWebProxy = null;
        ThreadPool.SetMinThreads(8, 8);
        picker = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe"))
            .GetType("Ember_Media_Manager.dlgImgSelect", true);
        cache = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cache);
        log = new NLog.Targets.MemoryTarget("fixture");
        var configuration = new NLog.Config.LoggingConfiguration();
        configuration.AddRuleForAllLevels(log);
        NLog.LogManager.Configuration = configuration;
        Master.eSettings.TVImagesCacheEnabled = true;

        if (args.Contains("--selection-defaults"))
        {
            CheckSelectionDefaults();
            Console.WriteLine("Passed {0} artwork selection and persistence assertions.", checks);
            return;
        }

        if (args.Contains("--amazon-404"))
        {
            CheckAmazonArtworkNotFound();
            Console.WriteLine("Passed {0} Amazon artwork HTTP 404 assertions.", checks);
            return;
        }

        if (args.Contains("--movie-progressive"))
        {
            CheckMovieProgressive();
            Console.WriteLine("Passed {0} movie artwork assertions.", checks);
            return;
        }

        if (args.Contains("--top-previews"))
        {
            CheckTopPreviews();
            Console.WriteLine("Passed {0} top preview assertions.", checks);
            return;
        }

        if (args.Contains("--before-progressive") || picker.GetMethod("OpenThumbnailCategory", Instance) != null)
        {
            bool progressive = !args.Contains("--before-progressive");
            CheckProgressive(progressive);
            CheckWarmViewport(progressive);
            if (progressive) CheckProgressiveFallbacks();
            Console.WriteLine("Passed {0} artwork assertions.", checks);
            return;
        }

        using (var server = new Server { Delay = 70 })
        {
            var cold = Candidates(server, 12);
            RunPicker(cold, "cold thumbnails");
            Check("one request per thumbnail", server.Requests, 12);
            Check("cold fixture exercised configured concurrency", server.Peak, baseline ? 1 : 2);
            Check("thumbnail cache bytes preserved", File.ReadAllBytes(cold.MainPosters[0].CacheThumbPath).SequenceEqual(Jpeg), true);
            Console.WriteLine("Server transfer workload: {0} ms summed, peak {1}.", server.NetworkMs, server.Peak);

            Master.eSettings.TVImagesCacheEnabled = false;
            RunPicker(Candidates(server, 12), "warm thumbnails with cache writes disabled");
            Check("warm disk still read with cache writes disabled", server.Requests, 12);
            CheckDiskAndDecode(cold.MainPosters);

            var uncached = Candidates(server, 1, "uncached");
            RunPicker(uncached, "uncached thumbnail");
            Check("disabled cache leaves no new file", File.Exists(uncached.MainPosters[0].CacheThumbPath), false);
        }

        CheckUi(baseline);
        if (!baseline)
        {
            CheckSharedCache();
            CheckCancellation();
        }
        Console.WriteLine("Passed {0} {1} artwork assertions.", checks, baseline ? "baseline" : "focused");
    }

    static Results Candidates(Server server, int count, string prefix = "main")
    {
        var candidates = new Results();
        for (int i = 0; i < count; i++)
            candidates.MainPosters.Add(new Artwork
            {
                URLThumb = server == null ? "" : server.Url + prefix + i + ".jpg", Width = "640", Height = "360",
                CacheThumbPath = Path.Combine(cache, prefix + i + ".jpg")
            });
        return candidates;
    }

    static void CheckAmazonArtworkNotFound()
    {
        using (var server = new Server())
        {
            // Proxy only the isolated test client. The HTTP request uses the real
            // Amazon hostname and exact path, while responses come from loopback.
            WebRequest.DefaultWebProxy = new WebProxy(server.Url, false);
            const string url = "http://m.media-amazon.com/images/M/missing.jpg";
            Artwork Candidate(string address) => new Artwork { URLOriginal = address };
            bool Load(Artwork artwork) => artwork.LoadAndCache(Enums.ContentType.TVShow, true, true);
            var missing = Candidate(url);
            Check("first not-found response is unavailable", Load(missing), false);
            Check("first request made", server.Requests, 1);
            Check("same saved artwork reference retries without a request", Load(Candidate(url)), false);
            Check("repeat network request suppressed", server.Requests, 1);
            Check("original URL retained", missing.URLOriginal, url);
            Check("same URL also skipped by picker", Candidate(url).LoadForPicker(Enums.ContentType.TVShow, true, true,
                CancellationToken.None, new Artwork.PickerLoadTiming()), false);
            Check("picker does not request known-missing URL", server.Requests, 1);

            var cachedPath = Path.Combine(cache, "existing-cached.jpg");
            var localPath = Path.Combine(cache, "existing-local.jpg");
            File.WriteAllBytes(cachedPath, Jpeg);
            File.WriteAllBytes(localPath, Jpeg);
            var cached = Candidate(url);
            cached.CacheOriginalPath = cachedPath;
            var local = Candidate(url);
            local.LocalFilePath = localPath;
            Check("existing disk cache still loads", Load(cached), true);
            Check("existing local artwork still loads", Load(local), true);
            Check("local and cached artwork bytes retained", File.ReadAllBytes(cachedPath).SequenceEqual(Jpeg) &&
                File.ReadAllBytes(localPath).SequenceEqual(Jpeg), true);
            Check("disk and local references retained", cached.URLOriginal == url && local.URLOriginal == url &&
                cached.CacheOriginalPath == cachedPath && local.LocalFilePath == localPath, true);
            Check("local and cached artwork make no requests", server.Requests, 1);

            Check("other Amazon image remains available", Load(Candidate("http://m.media-amazon.com/images/M/available.jpg")), true);
            Check("different Amazon URL requested", server.Requests, 2);
            server.TemporaryUnavailable = true;
            const string temporary = "http://m.media-amazon.com/images/M/temporary.jpg";
            Check("503 returns no artwork", Load(Candidate(temporary)), false);
            server.TemporaryUnavailable = false;
            Check("503 can recover immediately", Load(Candidate(temporary)), true);
            Check("transient requests are not cached", server.Requests, 4);
            const string other = "http://other.example/images/M/missing.jpg";
            Check("404 on another host remains unchanged", Load(Candidate(other)), false);
            Check("other host may be retried", Load(Candidate(other)), false);
            Check("other host requests are not suppressed", server.Requests, 6);
            const string otherPath = "http://m.media-amazon.com/another/missing.jpg";
            Check("another Amazon path is not artwork-scoped", Load(Candidate(otherPath)), false);
            Check("another Amazon path can be retried", Load(Candidate(otherPath)), false);
            Check("unrelated path requests are not suppressed", server.Requests, 8);

            var entries = (Dictionary<string, DateTime>)typeof(HTTP).GetField("MissingAmazonArtwork",
                BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            entries[url] = DateTime.UtcNow.AddSeconds(-1);
            server.RecoverMissing = true;
            Check("expired 404 permits recovered artwork", Load(Candidate(url)), true);
            Check("expired URL requested again", server.Requests, 9);
            Check("no negative entry remains after expiry", entries.ContainsKey(url), false);

            server.RecoverMissing = false;
            for (int i = 0; i < 256; i++)
                entries["http://m.media-amazon.com/images/M/old-" + i + ".jpg"] = DateTime.UtcNow.AddMinutes(i);
            Check("new unavailable URL can be recorded when cache is full", Load(Candidate(url)), false);
            Check("negative cache remains bounded", entries.Count, 256);
            Check("oldest entry evicted and new URL retained", !entries.ContainsKey("http://m.media-amazon.com/images/M/old-0.jpg") &&
                entries.ContainsKey(url), true);

            var pickerUrl = url + "?picker=1";
            int beforePicker = server.Requests;
            Check("first picker 404 on a distinct URL is unavailable", Candidate(pickerUrl).LoadForPicker(Enums.ContentType.TVShow,
                true, true, CancellationToken.None, new Artwork.PickerLoadTiming()), false);
            Check("distinct URL makes its own request", server.Requests, beforePicker + 1);
            Check("picker 404 is reused by legacy artwork loading", Load(Candidate(pickerUrl)), false);
            Check("legacy retry remains suppressed after picker failure", server.Requests, beforePicker + 1);
        }
        WebRequest.DefaultWebProxy = null;
    }

    static void CheckMovieProgressive()
    {
        Master.eSettings.MoviePosterFrodo = true;
        Master.eSettings.MovieFanartFrodo = true;
        Master.eSettings.MovieBannerExtended = true;
        Master.eSettings.MovieKeyartExtended = true;
        Master.eSettings.GeneralImageFilterImagedialog = false;
        Master.eSettings.MovieImagesCacheEnabled = true;
        var modifiers = new Structures.ScrapeModifiers { MainPoster = true, MainFanart = true, MainBanner = true, MainKeyart = true };

        using (var server = new Server { Delay = 22 })
        {
            const int count = 320;
            var candidates = Candidates(server, count, "movie-poster");
            candidates.MainFanarts.AddRange(Candidates(server, 40, "movie-fanart").MainPosters);
            var movie = MovieWithArtwork();
            var existing = movie.ImagesContainer;
            var originalPoster = existing.Poster;
            existing.Banner = Candidates(server, 1, "movie-banner-preview").MainPosters[0];
            existing.Keyart = Candidates(server, 1, "movie-keyart-preview").MainPosters[0];
            File.WriteAllBytes(existing.Keyart.CacheThumbPath, Jpeg);
            var replacement = candidates.MainPosters[count - 1];
            replacement.URLOriginal = server.Url + "movie-selected-full.jpg";
            replacement.CacheOriginalPath = Path.Combine(cache, "movie-selected-full.jpg");
            var timer = Stopwatch.StartNew();
            var result = UseMovieArtworkDialog(movie, candidates, modifiers, async dialog =>
            {
                var panel = (Panel)Get(dialog, "pnlImgSelectMain");
                await WaitFor(() => HasCardThumbnail(panel, 0));
                Console.WriteLine("Movie with {0} candidates: first usable thumbnail in {1} ms, {2} cards.", count, timer.ElapsedMilliseconds, panel.Controls.Count);
                Check("movie builds viewport cards only", panel.Controls.Count < 100, true);
                Check("first candidate is usable while other posters are pending", server.Requests < count / 4, true);
                var chosen = (EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result");
                Check("Ctrl+I starts from existing poster", chosen.ImagesContainer.Poster, existing.Poster);
                Check("Ctrl+I starts from existing fanart", chosen.ImagesContainer.Fanart, existing.Fanart);
                var previews = (PictureBox[])Get(dialog, "pbTopImage_Image");
                await WaitFor(() => previews.All(picture => picture.Image != null));
                Check("all enabled movie top previews load automatically", previews.Length, 4);
                Check("movie uses the network for an uncached top preview", server.Paths.Any(path => path.Contains("/movie-banner-preview0.jpg")), true);
                Check("movie top preview reuses disk cache", server.Paths.Any(path => path.Contains("/movie-keyart-preview0.jpg")), false);
                Check("inactive movie fanart candidates stay on demand", server.Paths.Any(path => path.Contains("/movie-fanart")), false);

                var scroll = Stopwatch.StartNew();
                panel.AutoScrollPosition = new Point(0, panel.AutoScrollMinSize.Height);
                typeof(ScrollableControl).GetMethod("OnScroll", Instance).Invoke(panel,
                    new object[] { new ScrollEventArgs(ScrollEventType.Last, panel.VerticalScroll.Value) });
                await WaitFor(() => HasCardThumbnail(panel, count - 1));
                Console.WriteLine("Final movie thumbnail after scrolling in {0} ms.", scroll.ElapsedMilliseconds);
                Check("last movie candidate retains its identity and ordering", CardImage(panel, count - 1), replacement);
                Check("movie jump skips the intervening requests", server.Paths.Any(path => path.Contains("/movie-poster150.jpg")), false);
                Check("movie cache retains thumbnail bytes", File.ReadAllBytes(replacement.CacheThumbPath).SequenceEqual(Jpeg), true);
                var button = ((PictureBox[])Get(dialog, "pbListImage_Select"))[count - 1];
                picker.GetMethod("pbSelect_Click", Instance).Invoke(dialog, new object[] { button, EventArgs.Empty });
                Check("movie picker applies the selected poster", chosen.ImagesContainer.Poster, replacement);
                Check("unselected movie fanart remains the original", chosen.ImagesContainer.Fanart, existing.Fanart);
                Check("full-size movie selection waits for OK", server.Paths.Any(path => path.Contains("/movie-selected-full.jpg")), false);
                picker.GetMethod("btnOK_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
            });
            Check("Ctrl+I picker accepts the selection", result, DialogResult.OK);
            Check("full-size movie artwork fetched once on OK", server.Paths.Count(path => path.Contains("/movie-selected-full.jpg")), 1);
            Check("artwork-only picker leaves original movie artwork for the save comparison", movie.ImagesContainer.Poster, originalPoster);
            Check("artwork-only picker preserves movie metadata", movie.Movie.Title, "Isolated movie");
        }

        Master.eSettings.MovieImagesCacheEnabled = false;
        Master.eSettings.MoviePosterKeepExisting = false;
        Master.eSettings.MoviePosterPrefSize = Enums.MoviePosterSize.Any;
        foreach (bool preserve in new[] { true, false })
        {
            using (var server = new Server { Delay = 1600 })
            {
                var prefix = preserve ? "movie-cancel" : "movie-scrape";
                var candidates = Candidates(server, 40, prefix);
                File.WriteAllBytes(candidates.MainPosters[0].CacheThumbPath, Jpeg);
                var movie = MovieWithArtwork();
                var cancel = new Stopwatch();
                var result = UseMovieArtworkDialog(movie, candidates, modifiers, async dialog =>
                {
                    await WaitFor(() => HasCardThumbnail((Panel)Get(dialog, "pnlImgSelectMain"), 0) && server.Requests > 0);
                    Check("movie cache remains readable with writes disabled", server.Paths.Any(path => path.Contains("/" + prefix + "0.jpg")), false);
                    if (!preserve)
                    {
                        var chosen = (EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result");
                        Check("regular artwork picker retains existing poster", chosen.ImagesContainer.Poster, movie.ImagesContainer.Poster);
                    }
                    cancel.Start();
                    picker.GetMethod("btnCancel_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
                }, preserve);
                Check("movie picker returns cancellation", result, DialogResult.Cancel);
                Check("movie cancels without waiting for the active response", cancel.ElapsedMilliseconds < 900, true);
                Check("movie cancellation leaves no new cache file", File.Exists(candidates.MainPosters[1].CacheThumbPath), false);
                Console.WriteLine("Active movie cancellation in {0} ms.", cancel.ElapsedMilliseconds);
            }
        }
    }

    static Database.DBElement MovieWithArtwork()
    {
        var movie = new Database.DBElement(Enums.ContentType.Movie)
        {
            Movie = new EmberAPI.MediaContainers.Movie { Title = "Isolated movie" }
        };
        string path = Path.Combine(cache, "existing-movie-art.jpg");
        File.WriteAllBytes(path, Jpeg);
        movie.ImagesContainer.Poster = new Artwork { LocalFilePath = path };
        movie.ImagesContainer.Fanart = new Artwork { LocalFilePath = path };
        return movie;
    }

    static EmberAPI.MediaContainers.PreferredImagesContainer InitialSelections(Database.DBElement item, Results candidates,
        Structures.ScrapeModifiers modifiers, Enums.ContentType contentType)
    {
        using (var dialog = (Form)Activator.CreateInstance(picker))
        {
            picker.GetField("tDBElement", Instance).SetValue(dialog, item);
            picker.GetField("tSearchResultsContainer", Instance).SetValue(dialog, candidates);
            picker.GetField("tScrapeModifiers", Instance).SetValue(dialog, modifiers);
            picker.GetField("tContentType", Instance).SetValue(dialog, contentType);
            picker.GetMethod("GetPreferredImages", Instance).Invoke(dialog, null);
            return (EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result");
        }
    }

    static void CheckSelectionDefaults()
    {
        var settings = Master.eSettings;
        settings.GeneralImageFilter = false;
        settings.MovieUseFrodo = settings.MoviePosterFrodo = settings.MovieFanartFrodo = true;
        settings.MovieUseExtended = settings.MovieBannerExtended = true;
        settings.MovieExtrafanartsFrodo = settings.MovieExtrathumbsFrodo = true;
        settings.MovieExtrafanartsPreselect = settings.MovieExtrathumbsPreselect = false;
        settings.MoviePosterKeepExisting = settings.MovieFanartKeepExisting = settings.MovieExtrafanartsKeepExisting = settings.MovieExtrathumbsKeepExisting = false;
        settings.MoviePosterPrefSize = Enums.MoviePosterSize.Any;
        settings.MovieFanartPrefSize = Enums.MovieFanartSize.Any;
        settings.TVUseFrodo = settings.TVShowPosterFrodo = settings.TVSeasonPosterFrodo = settings.TVEpisodePosterFrodo = true;
        settings.TVShowPosterKeepExisting = settings.TVAllSeasonsPosterKeepExisting = settings.TVSeasonPosterKeepExisting = settings.TVEpisodePosterKeepExisting = false;
        settings.TVShowPosterPrefSize = settings.TVAllSeasonsPosterPrefSize = Enums.TVPosterSize.Any;
        settings.TVSeasonPosterPrefSize = Enums.TVSeasonPosterSize.Any;
        settings.TVEpisodePosterPrefSize = Enums.TVEpisodePosterSize.Any;
        settings.MovieSetPosterMSAA = true;
        settings.MovieSetPathMSAA = cache;
        settings.MovieSetPosterKeepExisting = false;

        var current = MovieWithArtwork().ImagesContainer.Poster;
        var unsaved = new Artwork { URLOriginal = "https://fixture.invalid/selected.jpg" };
        var candidate = new Artwork { URLOriginal = "https://fixture.invalid/preferred.jpg" };
        var seasonCandidate = new Artwork { URLOriginal = "https://fixture.invalid/s1.jpg", Season = 1 };
        var missingSeasonCandidate = new Artwork { URLOriginal = "https://fixture.invalid/s2.jpg", Season = 2 };
        var episodeCandidate = new Artwork { URLOriginal = "https://fixture.invalid/e1.jpg", Season = 1, Episode = 1 };
        var missingEpisodeCandidate = new Artwork { URLOriginal = "https://fixture.invalid/e2.jpg", Season = 1, Episode = 2 };
        var results = new Results();
        results.MainPosters.Add(candidate);
        results.SeasonPosters.AddRange(new[] { seasonCandidate, missingSeasonCandidate });
        results.EpisodePosters.AddRange(new[] { episodeCandidate, missingEpisodeCandidate });
        var show = new Database.DBElement(Enums.ContentType.TVShow) { TVShow = new EmberAPI.MediaContainers.TVShow() };
        show.ImagesContainer.Poster = current;
        show.Seasons.AddRange(new[] {
            new Database.DBElement(Enums.ContentType.TVSeason) { TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = 1 } },
            new Database.DBElement(Enums.ContentType.TVSeason) { TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = 2 } } });
        show.Episodes.AddRange(new[] {
            new Database.DBElement(Enums.ContentType.TVEpisode) { TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 1 } },
            new Database.DBElement(Enums.ContentType.TVEpisode) { TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 2 } } });
        show.Seasons[0].ImagesContainer.Poster = current;
        show.Episodes[0].ImagesContainer.Poster = unsaved;
        var mods = new Structures.ScrapeModifiers { MainPoster = true, SeasonPoster = true, EpisodePoster = true, withSeasons = true, withEpisodes = true };
        var selection = InitialSelections(show, results, mods, Enums.ContentType.TV);
        Check("whole-show poster retained", selection.ImagesContainer.Poster, current);
        Check("existing season retained", selection.Seasons[0].Poster, current);
        Check("missing season receives ranked default", selection.Seasons[1].Poster, missingSeasonCandidate);
        Check("unsaved episode selection retained", selection.Episodes[0].Poster, unsaved);
        Check("missing episode receives ranked default", selection.Episodes[1].Poster, missingEpisodeCandidate);
        Check("automatic show replacement preference remains in effect", Images.GetPreferredImagesContainer(show, results, mods).ImagesContainer.Poster, candidate);
        Check("standalone season retains artwork", InitialSelections(show.Seasons[0], results, mods, Enums.ContentType.TVSeason).ImagesContainer.Poster, current);
        Check("standalone episode retains artwork", InitialSelections(show.Episodes[0], results, mods, Enums.ContentType.TVEpisode).ImagesContainer.Poster, unsaved);
        var allSeasons = new Database.DBElement(Enums.ContentType.TVSeason) { TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = -1 } };
        allSeasons.ImagesContainer.Poster = current;
        Check("all-seasons poster retained", InitialSelections(allSeasons, results,
            new Structures.ScrapeModifiers { AllSeasonsPoster = true }, Enums.ContentType.TVSeason).ImagesContainer.Poster, current);
        var set = new Database.DBElement(Enums.ContentType.MovieSet);
        set.ImagesContainer.Poster = current;
        Check("movie set poster retained", InitialSelections(set, results, mods, Enums.ContentType.MovieSet).ImagesContainer.Poster, current);
        var memory = new Artwork();
        memory.ImageOriginal.LoadFromFile(current.LocalFilePath);
        set.ImagesContainer.Poster = memory;
        Check("unsaved full-size image bytes retained", InitialSelections(set, results, mods, Enums.ContentType.MovieSet).ImagesContainer.Poster, memory);
        set.ImagesContainer.Poster = new Artwork { URLThumb = "https://fixture.invalid/preview-only.jpg" };
        Check("preview-only artwork gets a missing full-size default", InitialSelections(set, results, mods, Enums.ContentType.MovieSet).ImagesContainer.Poster, candidate);

        var extras = MovieWithArtwork();
        var extra1 = new Artwork { LocalFilePath = current.LocalFilePath, Index = 0 };
        var extra2 = new Artwork { LocalFilePath = current.LocalFilePath, Index = 1 };
        extras.ImagesContainer.Extrafanarts.Add(extra1);
        extras.ImagesContainer.Extrathumbs.AddRange(new[] { extra1, extra2 });
        var extraMods = new Structures.ScrapeModifiers { MainExtrathumbs = true, MainExtrafanarts = true };
        var extraSelection = InitialSelections(extras, new Results(), extraMods, Enums.ContentType.Movie);
        Check("existing extra fanart retained with preselect off", extraSelection.ImagesContainer.Extrafanarts.Single(), extra1);
        Check("existing extra thumbnails retained with preselect off", extraSelection.ImagesContainer.Extrathumbs.SequenceEqual(new[] { extra1, extra2 }), true);
        var cancelledExtras = UseMovieArtworkDialog(extras, new Results(), extraMods, async dialog =>
        {
            await WaitFor(() => ((EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result")).ImagesContainer.Extrathumbs.Count == 2);
            picker.GetField("currSubImageSelectedType", Instance).SetValue(dialog, Enums.ModifierType.MainExtrathumbs);
            picker.GetMethod("CreateSubImages", Instance).Invoke(dialog, null);
            var panels = (Array)Get(dialog, "pnlSubImage_Panel");
            var firstTag = ((Panel)panels.GetValue(0)).Tag;
            picker.GetMethod("DoSelectSubImage", Instance).Invoke(dialog, new object[] { 0, firstTag });
            picker.GetMethod("btnSubImageDown_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
            var selected = (EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result");
            Check("explicit reorder changes picker list", selected.ImagesContainer.Extrathumbs.SequenceEqual(new[] { extra2, extra1 }), true);
            picker.GetMethod("btnCancel_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
        }, false);
        Check("extra selection cancellation", cancelledExtras, DialogResult.Cancel);
        Check("cancel preserves source order and indices", extras.ImagesContainer.Extrathumbs.SequenceEqual(new[] { extra1, extra2 }) &&
            extra1.Index == 0 && extra2.Index == 1, true);
        settings.MovieExtrafanartsPreselect = settings.MovieExtrathumbsPreselect = true;
        settings.MovieExtrafanartsPrefSize = settings.MovieExtrathumbsPrefSize = Enums.MovieFanartSize.Any;
        settings.MovieExtrafanartsLimit = settings.MovieExtrathumbsLimit = 1;
        var emptyExtras = MovieWithArtwork();
        var proposedExtras = new Results();
        proposedExtras.MainFanarts.Add(candidate);
        var missingExtras = InitialSelections(emptyExtras, proposedExtras, extraMods, Enums.ContentType.Movie);
        Check("missing extra fanart remains preselected", missingExtras.ImagesContainer.Extrafanarts.Single(), candidate);
        Check("missing extra thumbnail remains preselected", missingExtras.ImagesContainer.Extrathumbs.Single(), candidate);
        settings.MovieExtrafanartsPreselect = settings.MovieExtrathumbsPreselect = false;

        CheckMovieSelectionPersistence();
    }

    static void CheckMovieSelectionPersistence()
    {
        var root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Check("isolated database present", File.Exists(Path.Combine(Master.SettingsPath, "MyVideos48.emm")), true);
        Master.DB.Connect_MyVideos();
        try
        {
            var movie = Master.DB.Load_Movie(26197);
            Check("disposable movie path", movie.Filename, Path.Combine(root, "media", "fixture.mkv"));
            byte[] existingBytes;
            using (var bitmap = new Bitmap(640, 360))
            using (var stream = new MemoryStream())
            {
                using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(Color.DarkRed);
                bitmap.Save(stream, ImageFormat.Jpeg);
                existingBytes = stream.ToArray();
            }
            var posterPath = movie.ImagesContainer.Poster.LocalFilePath;
            var fanartPath = movie.ImagesContainer.Fanart.LocalFilePath;
            File.WriteAllBytes(posterPath, existingBytes);
            File.WriteAllBytes(fanartPath, existingBytes);
            var mods = new Structures.ScrapeModifiers { MainPoster = true, MainFanart = true, MainBanner = true };
            using (var server = new Server())
            {
                var candidates = Candidates(server, 1, "new-poster");
                var newer = candidates.MainPosters.Single();
                newer.URLOriginal = server.Url + "new-poster-full.jpg";
                candidates.MainFanarts.Add(new Artwork { URLOriginal = server.Url + "new-fanart-full.jpg" });
                candidates.MainBanners.Add(new Artwork { URLOriginal = server.Url + "missing-banner-full.jpg" });
                EmberAPI.MediaContainers.PreferredImagesContainer chosen = null;
                DialogResult Run(bool replace, bool cancel, bool remove = false)
                {
                    var originalPoster = movie.ImagesContainer.Poster;
                    return UseMovieArtworkDialog(movie, candidates, mods, async dialog =>
                    {
                        var panel = (Panel)Get(dialog, "pnlImgSelectMain");
                        await WaitFor(() => HasCardThumbnail(panel, 0));
                        chosen = (EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result");
                        Check("normal picker keeps existing poster", chosen.ImagesContainer.Poster, originalPoster);
                        Check("normal picker keeps existing fanart", chosen.ImagesContainer.Fanart, movie.ImagesContainer.Fanart);
                        if (replace)
                        {
                            picker.GetMethod("cmnuTopImageRestorePreferred_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
                            Check("explicit restore preferred still selects ranked poster", chosen.ImagesContainer.Poster, newer);
                            picker.GetMethod("cmnuTopImageRestoreOriginal_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
                            Check("explicit restore original still works", chosen.ImagesContainer.Poster, originalPoster);
                            var button = ((PictureBox[])Get(dialog, "pbListImage_Select"))[0];
                            picker.GetMethod("pbSelect_Click", Instance).Invoke(dialog, new object[] { button, EventArgs.Empty });
                            Check("explicit candidate selection works", chosen.ImagesContainer.Poster, newer);
                        }
                        if (remove)
                        {
                            picker.GetMethod("cmnuTopImageRemove_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
                            Check("explicit removal clears selection", chosen.ImagesContainer.Poster.LocalFilePathSpecified ||
                                !string.IsNullOrEmpty(chosen.ImagesContainer.Poster.URLOriginal), false);
                        }
                        picker.GetMethod(cancel ? "btnCancel_Click" : "btnOK_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
                    }, false);
                }
                Check("untouched picker accepted", Run(false, false), DialogResult.OK);
                Check("missing banner receives default", chosen.ImagesContainer.Banner, candidates.MainBanners.Single());
                Images.SetPreferredImages(ref movie, chosen);
                movie = Master.DB.Save_Movie(movie, false, false, true, false, false);
                movie = Master.DB.Load_Movie(26197);
                Check("unchanged poster and fanart saved with same references and bytes", movie.ImagesContainer.Poster.LocalFilePath == posterPath &&
                    movie.ImagesContainer.Fanart.LocalFilePath == fanartPath && File.ReadAllBytes(posterPath).SequenceEqual(existingBytes) &&
                    File.ReadAllBytes(fanartPath).SequenceEqual(existingBytes), true);
                Check("missing banner persisted", File.Exists(movie.ImagesContainer.Banner.LocalFilePath), true);
                Check("selection cancelled", Run(true, true), DialogResult.Cancel);
                Check("cancel preserves persisted poster bytes", File.ReadAllBytes(posterPath).SequenceEqual(existingBytes), true);
                Check("explicit replacement accepted", Run(true, false), DialogResult.OK);
                Images.SetPreferredImages(ref movie, chosen);
                movie = Master.DB.Save_Movie(movie, false, false, true, false, false);
                movie = Master.DB.Load_Movie(26197);
                Check("selected replacement persisted", File.ReadAllBytes(movie.ImagesContainer.Poster.LocalFilePath).SequenceEqual(Jpeg), true);
                Check("unselected fanart still original", File.ReadAllBytes(movie.ImagesContainer.Fanart.LocalFilePath).SequenceEqual(existingBytes), true);
                Check("explicit removal accepted", Run(false, false, true), DialogResult.OK);
                Images.SetPreferredImages(ref movie, chosen);
                movie = Master.DB.Save_Movie(movie, false, false, true, false, false);
                movie = Master.DB.Load_Movie(26197);
                Check("explicit removal persists", movie.ImagesContainer.Poster.LocalFilePathSpecified || File.Exists(posterPath), false);
            }
        }
        finally { Master.DB.Close_MyVideos(); }
    }

    static DialogResult UseMovieArtworkDialog(Database.DBElement movie, Results candidates,
        Structures.ScrapeModifiers modifiers, Func<Form, Task> verify, bool preserve = true)
    {
        using (var dialog = (Form)Activator.CreateInstance(picker))
        {
            Exception failure = null;
            dialog.Shown += async (sender, args) =>
            {
                try { await verify(dialog); }
                catch (Exception ex)
                {
                    failure = ex;
                    picker.GetMethod("btnCancel_Click", Instance).Invoke(dialog, new object[] { dialog, EventArgs.Empty });
                }
            };
            var show = picker.GetMethod("ShowDialog", Instance, null,
                new[] { typeof(Database.DBElement), typeof(Results), typeof(Structures.ScrapeModifiers), typeof(bool) }, null);
            var result = (DialogResult)show.Invoke(dialog, new object[] { movie, candidates, modifiers, preserve });
            if (failure != null) throw failure;
            return result;
        }
    }

    static async Task WaitFor(Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.ElapsedMilliseconds > 6000) throw new TimeoutException("Movie artwork fixture timed out");
            await Task.Delay(10);
        }
    }

    static void CheckProgressive(bool progressive)
    {
        const int count = 400;
        using (var server = new Server { Delay = 25 })
        {
            var candidates = Candidates(server, count);
            // One duplicate destination made the previous implementation serialize the entire group.
            candidates.MainPosters[count - 1].CacheThumbPath = candidates.MainPosters[count - 2].CacheThumbPath;
            candidates.MainFanarts.AddRange(Candidates(server, 50, "fanart").MainPosters);
            using (var dialog = ShowFixture(candidates))
            {
                var panel = (Panel)Get(dialog, "pnlImgSelectMain");
                var timer = Stopwatch.StartNew();
                ShowGroup(dialog, Enums.ModifierType.MainPoster, 0);
                if (!progressive)
                {
                    FinishLegacyLoading(dialog);
                    Check("all 400 cards were constructed before browsing", panel.Controls.Count, count);
                    Check("one shared path made the whole group serial", server.Peak, 1);
                }
                Pump(() => HasCardThumbnail(panel, 0));
                Console.WriteLine("400 candidates, first usable thumbnail in {0} ms, {1} cards, {2} requests started, peak {3}.",
                    timer.ElapsedMilliseconds, panel.Controls.Count, server.Requests, server.Peak);
                if (!progressive) return;

                Check("only viewport cards are constructed", panel.Controls.Count < 100, true);
                Check("thumbnail is usable while most artwork is pending", server.Requests < count / 4, true);
                Check("two independent transfers overlap despite a shared path elsewhere", server.Peak, 2);
                var firstCard = panel.Controls.Cast<Control>().Single(c => c.Name == "0");
                var button = ((PictureBox[])Get(dialog, "pbListImage_Select"))[0];
                picker.GetMethod("pbSelect_Click", Instance).Invoke(dialog, new object[] { button, EventArgs.Empty });
                var result = (EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result");
                Check("selection applies while downloads continue", result.ImagesContainer.Poster, candidates.MainPosters[0]);
                Check("cache stores the loaded bytes", File.ReadAllBytes(candidates.MainPosters[0].CacheThumbPath).SequenceEqual(Jpeg), true);
                Check("second category has no requests", server.Paths.Any(path => path.Contains("fanart")), false);

                var scroll = Stopwatch.StartNew();
                panel.AutoScrollPosition = new Point(0, panel.AutoScrollMinSize.Height);
                typeof(ScrollableControl).GetMethod("OnScroll", Instance).Invoke(panel,
                    new object[] { new ScrollEventArgs(ScrollEventType.Last, panel.VerticalScroll.Value) });
                Pump(() => HasCardThumbnail(panel, count - 1));
                Console.WriteLine("Last thumbnail after scrolling in {0} ms.", scroll.ElapsedMilliseconds);
                Check("scroll reaches candidate 400 in original order", CardImage(panel, count - 1), candidates.MainPosters[count - 1]);
                Check("old viewport controls are disposed", firstCard.IsDisposed, true);
                Check("scroll avoids intervening requests", server.Paths.Any(path => path.Contains("/main200.jpg")), false);
                Check("shared destination is reused", server.Paths.Count(path => path.Contains("/main398.jpg") || path.Contains("/main399.jpg")), 1);
                var firstRequests = server.Paths.Count(path => path.Contains("/main0.jpg"));
                panel.AutoScrollPosition = Point.Empty;
                typeof(ScrollableControl).GetMethod("OnScroll", Instance).Invoke(panel,
                    new object[] { new ScrollEventArgs(ScrollEventType.First, 0) });
                Pump(() => HasCardThumbnail(panel, 0));
                Check("returning to the first viewport reuses the loaded thumbnail", server.Paths.Count(path => path.Contains("/main0.jpg")), firstRequests);

                server.Delay = 120;
                ShowGroup(dialog, Enums.ModifierType.MainFanart, 0);
                Pump(() => HasCardThumbnail(panel, 0));
                Check("opening fanart starts its requests", server.Paths.Any(path => path.Contains("/fanart0.jpg")), true);
                Check("fanart callback populates the current list", CardImage(panel, 0), candidates.MainFanarts[0]);
                Check("unviewed fanart remains unloaded", server.Paths.Any(path => path.Contains("/fanart49.jpg")), false);

                server.Delay = 1800;
                int before = server.Requests;
                candidates.MainBanners.AddRange(Candidates(server, 30, "cancel").MainPosters);
                ShowGroup(dialog, Enums.ModifierType.MainBanner, 0);
                Pump(() => server.Requests > before);
                var cancel = Stopwatch.StartNew();
                picker.GetMethod("CancelImageWorkers", Instance).Invoke(dialog, null);
                Pump(() => !(bool)Get(dialog, "ImageWorkersBusy"));
                Console.WriteLine("Active viewport cancellation in {0} ms.", cancel.ElapsedMilliseconds);
                Check("cancel aborts before the server responds", cancel.ElapsedMilliseconds < 900, true);
                Check("no further viewport requests are queued", server.Paths.Count(path => path.Contains("/cancel")) <= 2, true);
            }
        }
    }

    static void CheckTopPreviews()
    {
        using (var server = new Server { Delay = 20, TopPreviewDelay = 450 })
        {
            var candidates = Candidates(server, 100, "preview-candidates");
            candidates.MainFanarts.AddRange(Candidates(server, 5, "inactive-fanart").MainPosters);
            candidates.MainBanners.AddRange(Candidates(server, 5, "inactive-banner").MainPosters);
            using (var dialog = ShowFixture(candidates))
            {
                Set(dialog, "DoMainFanart", true);
                Set(dialog, "DoMainBanner", true);
                var results = (EmberAPI.MediaContainers.PreferredImagesContainer)Get(dialog, "Result");
                var previews = Candidates(server, 3, "top-").MainPosters;
                results.ImagesContainer.Poster = previews[0];
                results.ImagesContainer.Fanart = previews[1];
                results.ImagesContainer.Banner = previews[2];
                File.WriteAllBytes(previews[2].CacheThumbPath, Jpeg);

                var timer = Stopwatch.StartNew();
                picker.GetMethod("CreateTopImages", Instance).Invoke(dialog, null);
                var panel = (Panel)Get(dialog, "pnlImgSelectMain");
                var pictures = (PictureBox[])Get(dialog, "pbTopImage_Image");
                Check("top cards render while slow previews are pending", pictures.Length, 3);
                Pump(() => HasCardThumbnail(panel, 0));
                var first = timer.ElapsedMilliseconds;
                Check("candidate is usable before the slow fanart preview", pictures[1].Image, null);
                Check("earliest transfer is for a visible candidate", server.Paths.First().Contains("/preview-candidates"), true);
                Pump(() => server.Paths.Any(path => path.Contains("/top-1.jpg")), 5000);
                panel.AutoScrollPosition = new Point(0, panel.AutoScrollMinSize.Height);
                typeof(ScrollableControl).GetMethod("OnScroll", Instance).Invoke(panel,
                    new object[] { new ScrollEventArgs(ScrollEventType.Last, panel.VerticalScroll.Value) });
                Pump(() => HasCardThumbnail(panel, 99));
                Check("scrolled candidates can load while fanart preview is held", pictures[1].Image, null);
                server.ReleaseFanartPreview.Set();
                Pump(() => pictures.All(picture => picture.Image != null), 5000);
                Check("poster preview kept its artwork", pictures[0].Image, previews[0].ImageThumb.Image);
                Check("fanart preview kept its artwork", pictures[1].Image, previews[1].ImageThumb.Image);
                Check("banner preview kept its artwork", pictures[2].Image, previews[2].ImageThumb.Image);
                Check("fanart preview was requested without opening fanart", server.Paths.Count(path => path.Contains("/top-1.jpg")), 1);
                Check("banner preview came from disk cache", server.Paths.Any(path => path.Contains("/top-2.jpg")), false);
                Check("inactive category candidates stayed on demand", server.Paths.Any(path => path.Contains("/inactive-")), false);
                Check("top previews share the two-request limit", server.Peak, 2);
                Console.WriteLine("First usable candidate in {0} ms. All three top previews in {1} ms.", first, timer.ElapsedMilliseconds);
                picker.GetMethod("CancelImageWorkers", Instance).Invoke(dialog, null);
                Pump(() => !(bool)Get(dialog, "ImageWorkersBusy"));
            }
        }
    }

    static void CheckWarmViewport(bool progressive)
    {
        using (var server = new Server())
        {
            var candidates = Candidates(server, 555, "warm-viewport");
            foreach (var item in candidates.MainPosters) File.WriteAllBytes(item.CacheThumbPath, Jpeg);
            Master.eSettings.TVImagesCacheEnabled = false;
            using (var dialog = ShowFixture(candidates))
            {
                var panel = (Panel)Get(dialog, "pnlImgSelectMain");
                var timer = Stopwatch.StartNew();
                ShowGroup(dialog, Enums.ModifierType.MainPoster, 0);
                if (!progressive) FinishLegacyLoading(dialog);
                Pump(() => HasCardThumbnail(panel, 0));
                Console.WriteLine("555 cached candidates, first usable thumbnail in {0} ms, {1} cards.",
                    timer.ElapsedMilliseconds, panel.Controls.Count);
                Check("warm viewport does not make requests with cache writes disabled", server.Requests, 0);
                if (progressive)
                {
                    Check("warm offscreen candidate was not decoded", candidates.MainPosters[554].ImageThumb.Image, null);
                    picker.GetMethod("CancelImageWorkers", Instance).Invoke(dialog, null);
                    Pump(() => !(bool)Get(dialog, "ImageWorkersBusy"));
                }
            }
            Master.eSettings.TVImagesCacheEnabled = true;
        }
    }

    static void CheckProgressiveFallbacks()
    {
        using (var server = new Server { Delay = 25 })
        {
            var candidates = new Results();
            candidates.SeasonFanarts.Add(new Artwork { Season = 2, URLThumb = server.Url + "missing.jpg" });
            candidates.SeasonFanarts.Add(new Artwork { Season = 1, URLThumb = server.Url + "other-season.jpg" });
            candidates.MainFanarts.Add(new Artwork { URLOriginal = server.Url + "fallback.jpg" });
            using (var dialog = ShowFixture(candidates))
            {
                var panel = (Panel)Get(dialog, "pnlImgSelectMain");
                ShowGroup(dialog, Enums.ModifierType.SeasonFanart, 2);
                Pump(() => HasCardThumbnail(panel, 1) && !(bool)Get(dialog, "ImageWorkersBusy"));
                Check("matching season stays first even when its thumbnail fails", CardImage(panel, 0), candidates.SeasonFanarts[0]);
                var fallback = panel.Controls.Cast<Control>().Single(c => c.Name == "1").Tag;
                Check("fallback is the original main fanart", CardImage(panel, 1), candidates.MainFanarts[0]);
                Check("fallback retains the selected season", fallback.GetType().GetField("iSeason", Instance).GetValue(fallback), 2);
                Check("partial failure leaves a selectable card", panel.Controls.Count, 2);
                Check("failed transfer and fallback were requested once each", server.Requests, 2);
            }
        }
    }

    static Form ShowFixture(Results candidates)
    {
        var dialog = Picker(candidates);
        dialog.Shown -= (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), dialog,
            picker.GetMethod("dlgImgSelect_Shown", Instance));
        dialog.Show();
        Application.DoEvents();
        return dialog;
    }

    static void FinishLegacyLoading(Form dialog)
    {
        var worker = Start(dialog);
        Pump(() => worker.completed != null, 40000);
        if (worker.completed.Error != null) throw worker.completed.Error;
        ShowGroup(dialog, Enums.ModifierType.MainPoster, 0);
    }

    static bool HasCardThumbnail(Panel panel, int index)
    {
        var card = panel.Controls.Cast<Control>().SingleOrDefault(c => c.Name == index.ToString());
        return card != null && card.Controls.OfType<PictureBox>().Any(picture => picture.Name == index.ToString() && picture.Image != null);
    }

    static Form Picker(Results candidates)
    {
        var dialog = (Form)Activator.CreateInstance(picker);
        Set(dialog, "tContentType", Enums.ContentType.TV);
        Set(dialog, "tSearchResultsContainer", candidates);
        Set(dialog, "DoMainPoster", true);
        var handle = dialog.Handle;
        return dialog;
    }

    static void RunPicker(Results candidates, string label)
    {
        using (var dialog = Picker(candidates))
        {
            log.Logs.Clear();
            var timer = Stopwatch.StartNew();
            var worker = Start(dialog);
            Pump(() => worker.completed != null);
            if (worker.completed.Error != null) throw worker.completed.Error;
            Check(label + " completes", worker.completed.Cancelled, false);
            Check(label + " bitmap available", candidates.MainPosters.All(image => image.ImageThumb.Image != null), true);
            Console.WriteLine(label + ": " + timer.ElapsedMilliseconds + " ms picker wall time.");
            foreach (var line in log.Logs.Where(line => line.Contains("[ImagePicker] Load"))) Console.WriteLine(line);
        }
    }
    static void CheckDiskAndDecode(IEnumerable<Artwork> candidates)
    {
        long reads = 0, decode = 0;
        foreach (var candidate in candidates)
        {
            var image = new Images();
            var time = Stopwatch.GetTimestamp();
            image.LoadFromFile(candidate.CacheThumbPath);
            reads += Stopwatch.GetTimestamp() - time;
            time = Stopwatch.GetTimestamp();
            image.LoadFromMemoryStream();
            decode += Stopwatch.GetTimestamp() - time;
            image.Image.Dispose();
        }
        Console.WriteLine("Separate disk/decode sample: {0:F1} / {1:F1} ms.", reads * 1000.0 / Stopwatch.Frequency, decode * 1000.0 / Stopwatch.Frequency);
    }
    static void CheckUi(bool baseline)
    {
        var candidates = Candidates(null, 120, "ui");
        string file = Path.Combine(cache, "render.jpg");
        File.WriteAllBytes(file, Jpeg);
        foreach (var art in candidates.MainPosters) art.ImageThumb.LoadFromFile(file, true);
        using (var dialog = Picker(candidates))
        {
            var panel = (Panel)Get(dialog, "pnlImgSelectMain");
            var handle = panel.Handle;
            Set(dialog, "LoadedMainPoster", true);
            var timer = Stopwatch.StartNew();
            ShowGroup(dialog, Enums.ModifierType.MainPoster, 0);
            Console.WriteLine("UI populated 120 cards in " + timer.ElapsedMilliseconds + " ms.");
            Check("all UI cards populated", panel.Controls.Count, 120);
            Check("first card retains candidate identity", CardImage(panel, 0), candidates.MainPosters[0]);

            candidates.SeasonFanarts.Add(new Artwork { Season = 1 });
            candidates.SeasonFanarts.Add(new Artwork { Season = 2 });
            candidates.MainFanarts.Add(new Artwork());
            Set(dialog, "LoadedSeasonFanart", true);
            Set(dialog, "LoadedMainFanart", true);
            ShowGroup(dialog, Enums.ModifierType.SeasonFanart, 1);
            Check("season list filters other seasons", panel.Controls.Count, 2);
            Check("season candidate comes first", CardImage(panel, 0), candidates.SeasonFanarts[0]);
            Check("main artwork is still offered as fallback", CardImage(panel, 1), candidates.MainFanarts[0]);
        }
        if (baseline) return;
        using (var server = new Server())
        {
            var candidatesWithFailure = Candidates(server, 2, "partial");
            candidatesWithFailure.MainPosters[0].URLThumb = server.Url + "missing.jpg";
            using (var dialog = Picker(candidatesWithFailure))
            {
                var worker = Start(dialog);
                Pump(() => worker.completed != null);
                if (worker.completed.Error != null) throw worker.completed.Error;
                Check("HTTP failure keeps the worker usable", worker.completed.Cancelled, false);
                Check("failed thumbnail remains absent", candidatesWithFailure.MainPosters[0].ImageThumb.Image, null);
                Check("other thumbnail still decodes", candidatesWithFailure.MainPosters[1].ImageThumb.Image != null, true);
                Check("both URLs were requested", server.Requests, 2);

                ShowGroup(dialog, Enums.ModifierType.MainPoster, 0);
                var panel = (Panel)Get(dialog, "pnlImgSelectMain");
                Check("UI creates a card for a failed thumbnail", panel.Controls.Count, 2);
                Check("successful candidate stays at its index", CardImage(panel, 1), candidatesWithFailure.MainPosters[1]);
                Check("UI population never retries HTTP", server.Requests, 2);
            }
        }
    }
    static Artwork CardImage(Panel panel, int index)
    {
        var tag = panel.Controls.Cast<Control>().Single(c => c.Name == index.ToString()).Tag;
        return (Artwork)tag.GetType().GetField("Image", Instance).GetValue(tag);
    }

    static void CheckSharedCache()
    {
        Master.eSettings.TVImagesCacheEnabled = true;
        using (var server = new Server { Delay = 80 })
        {
            var images = Candidates(server, 2, "duplicates");
            images.MainPosters[1].CacheThumbPath = images.MainPosters[0].CacheThumbPath;
            RunPicker(images, "shared cache destination");
            Check("shared destination keeps sequential cache reuse", server.Requests, 1);
            var alternate = Candidates(server, 1, "gif");
            alternate.MainPosters[0].URLThumb = server.Url + "alternate.gif";
            RunPicker(alternate, "alternate image format");
            var jpeg = File.ReadAllBytes(alternate.MainPosters[0].CacheThumbPath);
            Check("alternate image format still cached as JPEG", jpeg[0] == 0xff && jpeg[1] == 0xd8, true);
        }
    }
    static void CheckCancellation()
    {
        using (var server = new Server { Delay = 1800 })
        using (var dialog = Picker(Candidates(server, 8, "cancel")))
        {
            var worker = Start(dialog);
            Pump(() => server.Requests >= 1);
            var timer = Stopwatch.StartNew();
            picker.GetMethod("CancelImageWorkers", Instance).Invoke(dialog, null);
            Pump(() => worker.completed != null);
            var ms = timer.ElapsedMilliseconds;
            if (worker.completed.Error != null) throw worker.completed.Error;
            Check("cancel is a worker cancellation", worker.completed.Cancelled, true);
            Check("active image request cancelled before server returns", ms < 900, true);
            Check("no later candidate started", server.Requests <= 2, true);
            Console.WriteLine("Cancel with active network transfer: " + ms + " ms.");
        }
    }
    static void ShowGroup(Form dialog, Enums.ModifierType type, int season)
    {
        var flag = picker.GetNestedType("iTag", BindingFlags.NonPublic);
        object tag = Activator.CreateInstance(flag);
        flag.GetField("ImageType", Instance).SetValue(tag, type);
        flag.GetField("iSeason", Instance).SetValue(tag, season);
        picker.GetMethod("CreateListImages", Instance).Invoke(dialog, new[] { tag });
    }
    sealed class WorkerResult { public RunWorkerCompletedEventArgs completed; }
    static WorkerResult Start(Form dialog)
    {
        var worker = (BackgroundWorker)Get(dialog, "bwImgDownload");
        worker.WorkerReportsProgress = true;
        worker.WorkerSupportsCancellation = true;
        var result = new WorkerResult();
        worker.RunWorkerCompleted += (source, e) => result.completed = e;
        worker.RunWorkerAsync();
        return result;
    }
    static void Pump(Func<bool> ready, int timeout = 12000)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.ElapsedMilliseconds > timeout) throw new TimeoutException("Artwork fixture timed out");
            Application.DoEvents();
            Thread.Sleep(1);
        }
    }
    static void Set(object value, string name, object content) { value.GetType().GetField(name, Instance).SetValue(value, content); }
    static object Get(object value, string name)
    {
        var type = value.GetType();
        var property = type.GetProperty(name, Instance);
        return property != null ? property.GetValue(value) : type.GetField(name, Instance).GetValue(value);
    }
    static byte[] Fixture(ImageFormat format)
    {
        using (var bitmap = new Bitmap(640, 360))
        using (var stream = new MemoryStream())
        {
            using (var g = Graphics.FromImage(bitmap)) g.Clear(Color.DarkCyan);
            bitmap.Save(stream, format);
            return stream.ToArray();
        }
    }
    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected)) throw new Exception(label + ": expected " + expected + ", got " + actual);
        checks++;
    }
    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        readonly object sync = new object();
        int active;
        long ticks;
        public int Delay;
        public int TopPreviewDelay;
        public volatile bool RecoverMissing, TemporaryUnavailable;
        public readonly ManualResetEventSlim ReleaseFanartPreview = new ManualResetEventSlim();
        public volatile int Requests, Peak;
        public readonly ConcurrentQueue<string> Paths = new ConcurrentQueue<string>();
        public long NetworkMs { get { return Interlocked.Read(ref ticks) * 1000 / Stopwatch.Frequency; } }
        public string Url { get { return "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/"; } }
        public Server()
        {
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
            try
            {
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                {
                    var request = reader.ReadLine() ?? "";
                    Paths.Enqueue(request);
                    for (var header = reader.ReadLine(); !String.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                    var start = Stopwatch.GetTimestamp();
                    lock (sync) { Requests++; active++; Peak = Math.Max(Peak, active); }
                    try
                    {
                        if (TopPreviewDelay > 0 && request.Contains("/top-1.jpg"))
                            ReleaseFanartPreview.Wait(5000);
                        else
                            Thread.Sleep(TopPreviewDelay > 0 && request.Contains("/top-") ? TopPreviewDelay : Delay);
                        if (request.Contains("/temporary.jpg") && TemporaryUnavailable)
                        {
                            var failure = Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            stream.Write(failure, 0, failure.Length);
                            return;
                        }
                        if (request.Contains("/missing.jpg") && !RecoverMissing)
                        {
                            var missing = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            stream.Write(missing, 0, missing.Length);
                            return;
                        }
                        bool gif = request.Contains(".gif");
                        var bytes = gif ? Gif : Jpeg;
                        var headers = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: image/" +
                            (gif ? "gif" : "jpeg") + "\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(headers, 0, headers.Length);
                        stream.Write(bytes, 0, bytes.Length);
                    }
                    finally
                    {
                        Interlocked.Add(ref ticks, Stopwatch.GetTimestamp() - start);
                        lock (sync) { active--; }
                    }
                }
            }
            catch (IOException) { }
        }
        public void Dispose()
        {
            ReleaseFanartPreview.Set();
            listener.Stop();
            accept.Join();
        }
    }
}
