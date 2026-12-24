using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;
using Picture = EmberAPI.MediaContainers.Image;

// The image selection of a movie set shows its first images at once and only loads what is visible, like movies and TV shows.
// Runs on its own hidden desktop with a local server that needs 100 ms for each image.
static class MovieSetPicker
{
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr s);
    [DllImport("user32", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static int checks, failed, active, peak, port;
    static readonly List<string> requests = new List<string>();
    static byte[] jpeg;
    static Type type;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static void Serve(HttpListener server)
    {
        while (true)
        {
            var context = server.GetContext();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (requests) { requests.Add(context.Request.Url.AbsolutePath); peak = Math.Max(peak, ++active); }
                Thread.Sleep(100);
                lock (requests) active--;
                try { context.Response.ContentType = "image/jpeg"; context.Response.OutputStream.Write(jpeg, 0, jpeg.Length); context.Response.Close(); } catch { }
            });
        }
    }

    static SearchResultsContainer Candidates(Database.DBElement set)
    {
        Func<string, int, List<Picture>> images = (name, count) => Enumerable.Range(1, count).Select(i => new Picture
        {
            URLOriginal = "http://localhost:" + port + "/original/" + name + i + ".jpg", URLThumb = "http://localhost:" + port + "/thumb/" + name + i + ".jpg",
            Width = "1000", Height = "1500", Scraper = "Fixture", ShortLang = "en", LongLang = "English"
        }).ToList();
        var result = new SearchResultsContainer { MainPosters = images("poster", 50), MainFanarts = images("fanart", 6), MainBanners = images("banner", 5), MainLandscapes = images("landscape", 4) };
        result.MainKeyarts = images("keyart", 2);
        result.MainKeyarts.Add(result.MainPosters[49]);
        result.CreateCachePaths(ref set);
        Check(result.MainKeyarts.All(k => k.CacheThumbPath.Length > 0 && k.CacheOriginalPath.Length > 0), "keyart has a place in the image cache");
        Check(result.MainPosters[49].CacheThumbPath.Contains("mainposters"), "an image that is also a keyart keeps its poster path");
        return result;
    }

    static List<PictureBox> Pictures(Form form, string panel) => form.Controls.Find(panel, true).Single().Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<PictureBox>()).Where(p => p.Image != null && p.Width > 40).ToList();

    // Opens the dialog, records the times, selects the last card, and closes it.
    static ImagesContainer Open(Database.DBElement set, string name, out long first, out long previews, out int thumbs)
    {
        lock (requests) { requests.Clear(); peak = 0; }
        var candidates = Candidates(set);
        var modifiers = new Structures.ScrapeModifiers { MainPoster = true, MainFanart = true, MainBanner = true, MainLandscape = true, MainKeyart = true };
        long firstAt = -1, previewsAt = -1; int count = 0, stage = 0;
        using (var form = (Form)Activator.CreateInstance(type))
        using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
        {
            var clock = Stopwatch.StartNew();
            long idle = 0;
            timer.Tick += (s, e) =>
            {
                if (firstAt < 0 && Pictures(form, "pnlImgSelectMain").Count > 0) firstAt = clock.ElapsedMilliseconds;
                if (previewsAt < 0 && Pictures(form, "pnlTopImages").Count == 5) previewsAt = clock.ElapsedMilliseconds;
                bool busy = (bool)type.GetProperty("ImageWorkersBusy", Any).GetValue(form);
                if (busy || firstAt < 0) idle = clock.ElapsedMilliseconds;
                if (clock.ElapsedMilliseconds > 25000) { timer.Stop(); Check(false, name + ": images did not arrive"); form.Close(); return; }
                if (stage == 0 && clock.ElapsedMilliseconds - idle > 300)
                {
                    stage = 1;
                    lock (requests) count = requests.Count(r => r.StartsWith("/thumb/"));
                    timer.Stop();
                    type.GetMethods(Any).First(m => m.Name == "btnOK_Click").Invoke(form, new object[] { form, EventArgs.Empty });
                }
            };
            // counts from the visible window, because Windows can need two seconds to focus it on a hidden desktop
            form.Shown += (s, e) => { clock.Restart(); idle = 0; timer.Start(); };
            var show = type.GetMethods(Any).First(m => m.Name == "ShowDialog" && m.DeclaringType == type && m.GetParameters().Length == 3);
            var answer = (DialogResult)show.Invoke(form, new object[] { set, candidates, modifiers });
            Check(answer == DialogResult.OK, name + ": closed with OK, was " + answer);
            first = firstAt; previews = previewsAt; thumbs = count;
            var result = type.GetProperty("Result", Any)?.GetValue(form) ?? type.GetField("Result", Any).GetValue(form);
            return (ImagesContainer)result.GetType().GetProperty("ImagesContainer").GetValue(result);
        }
    }

    static void Run()
    {
        var settings = Master.eSettings;
        settings.MovieSetUseMatrix = settings.MovieSetPosterMatrix = settings.MovieSetFanartMatrix = settings.MovieSetBannerMatrix = settings.MovieSetLandscapeMatrix = settings.MovieSetKeyartMatrix = true;
        settings.MovieSetPathMatrix = Directory.CreateDirectory("sets").FullName;
        Master.TempPath = Directory.CreateDirectory("temp").FullName;
        settings.GeneralImageFilter = false;
        type = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe")).GetType("Ember_Media_Manager.dlgImgSelect", true);
        var set = new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new Movieset { Title = "Fixture Collection" } };
        set.MovieSet.UniqueIDs.TMDbId = 4711;

        foreach (bool cache in new[] { false, true, true })
        {
            settings.MovieSetImagesCacheEnabled = cache;
            bool again = cache && Directory.Exists(Path.Combine(Master.TempPath, "MovieSets"));
            string name = again ? "second time with cache" : cache ? "first time with cache" : "without cache";
            var result = Open(set, name, out long first, out long previews, out int thumbs);
            Console.WriteLine("{0}: first image {1} ms, all top images {2} ms, {3} of 66 thumbnails loaded, {4} at a time", name, first, previews, thumbs, peak);
            Check(first >= 0 && first < 1500, name + ": first image after " + first + " ms");
            Check(previews >= 0 && previews < 4000, name + ": top images after " + previews + " ms");
            Check(peak <= 2, name + ": not more than two transfers, was " + peak);
            Check(thumbs < 50, name + ": only visible images are loaded, was " + thumbs);
            if (again) Check(thumbs == 0, name + ": thumbnails come from the cache, loaded " + thumbs);
            Check(new[] { result.Poster, result.Fanart, result.Banner, result.Landscape, result.Keyart }.All(i => i.ImageOriginal.HasMemoryStream), name + ": the chosen images are loaded in full size");
        }
    }

    static int Main()
    {
        AppDomain.CurrentDomain.UnhandledException += (s, e) => { Console.WriteLine("Unhandled " + e.ExceptionObject); Environment.Exit(2); };
        // an error box would wait on the hidden desktop for ever
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, false);
        new Thread(() => { Thread.Sleep(50000); Console.WriteLine("FAILED no result after 50 seconds"); Environment.Exit(3); }) { IsBackground = true }.Start();
        using (var bitmap = new Bitmap(200, 300)) using (var memory = new MemoryStream()) { bitmap.Save(memory, ImageFormat.Jpeg); jpeg = memory.ToArray(); }
        WebRequest.DefaultWebProxy = null;
        ServicePointManager.DefaultConnectionLimit = 20;
        var server = new HttpListener();
        for (var random = new Random(Guid.NewGuid().GetHashCode()); ;)
        {
            port = random.Next(20000, 60000);
            server = new HttpListener();
            server.Prefixes.Add("http://localhost:" + port + "/");
            try { server.Start(); break; } catch (HttpListenerException) { }
        }
        new Thread(() => Serve(server)) { IsBackground = true }.Start();
        var thread = new Thread(() =>
        {
            var desktop = CreateDesktop("EmberPickerFixture" + Process.GetCurrentProcess().Id, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
            if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) throw new Exception("no hidden desktop");
            Run();
        });
        thread.SetApartmentState(ApartmentState.MTA); // like the scraper thread, which opens this dialog
        thread.Start();
        thread.Join();
        Console.WriteLine("    {0} movie set picker assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
