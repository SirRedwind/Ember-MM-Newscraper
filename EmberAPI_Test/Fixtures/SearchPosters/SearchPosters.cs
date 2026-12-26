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

// The search windows show the poster of the selected result, also if the user selects the next result before the poster has arrived.
// Runs on its own hidden desktop with a local server.
static class SearchPosters
{
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr s);
    [DllImport("user32", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly Color[] colors = { Color.Black, Color.Red, Color.Lime, Color.Blue };
    static int checks, failed, port;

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
                // /<result>/<milliseconds>.jpg
                var parts = context.Request.Url.AbsolutePath.Trim('/').Split('/', '.');
                Thread.Sleep(int.Parse(parts[1]));
                try
                {
                    if (parts[0] == "9") { context.Response.StatusCode = 404; context.Response.Close(); return; }
                    using (var bitmap = new Bitmap(200, 300))
                    using (var memory = new MemoryStream())
                    {
                        using (var g = Graphics.FromImage(bitmap)) g.Clear(colors[int.Parse(parts[0])]);
                        bitmap.Save(memory, ImageFormat.Jpeg);
                        context.Response.ContentType = "image/jpeg";
                        memory.WriteTo(context.Response.OutputStream);
                        context.Response.Close();
                    }
                }
                catch { }
            });
        }
    }

    static void Window(string module, string assembly, string name, string id)
    {
        var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Modules", module);
        var library = Assembly.LoadFrom(Path.Combine(folder, assembly));
        var type = library.GetTypes().Single(t => t.Name == name);
        var types = type.GetConstructors().Single().GetParameters().Select(p => p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType).ToArray();
        var settings = Activator.CreateInstance(types[0]);
        var key = types[0].GetField("APIKey", Any);
        if (key != null) key.SetValue(settings, "fixture");
        var scraper = types[1].GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(types[1]) : Activator.CreateInstance(types[1], settings);
        using (var form = (Form)Activator.CreateInstance(type, settings, scraper))
        {
            var poster = (PictureBox)form.Controls.Find("pbPoster", true).Single();
            var ok = (Button)form.Controls.Find("OK_Button", true).Single();
            var arrived = type.GetMethods(Any).Single(m => m.Name.EndsWith("InfoDownloaded"));
            Action clear = () => { type.GetMethod("ClearInfo", Any).Invoke(form, null); ok.Enabled = false; };
            // the details of a result arrive, its poster follows after some time
            Action<int, int> details = (result, delay) =>
            {
                var item = Activator.CreateInstance(arrived.GetParameters()[1].ParameterType);
                item.GetType().GetProperty("Title").SetValue(item, "Result " + result);
                var ids = item.GetType().GetProperty("UniqueIDs").GetValue(item);
                var property = ids.GetType().GetProperty(id);
                property.SetValue(ids, property.PropertyType == typeof(string) ? (object)("tt000000" + result) : result);
                // the TMDb windows only accept details of the requested ID
                if (id == "TMDbId") form.Controls.Find("txtTMDBID", true).Single().Text = result.ToString();
                arrived.Invoke(form, new object[] { delay < 0 ? "" : "http://localhost:" + port + "/" + result + "/" + delay + ".jpg", item });
            };
            Action<int> pump = ms => { var clock = Stopwatch.StartNew(); while (clock.ElapsedMilliseconds < ms) { Application.DoEvents(); if (poster.Visible) poster.Refresh(); Thread.Sleep(5); } };
            Func<string> shown = () =>
            {
                if (poster.Image == null) return "nothing";
                using (var copy = new Bitmap(poster.Image)) { var c = copy.GetPixel(50, 50); return "poster " + Enumerable.Range(1, 3).OrderBy(i => Math.Abs(c.R - colors[i].R) + Math.Abs(c.G - colors[i].G) + Math.Abs(c.B - colors[i].B)).First(); }
            };
            string step = "";
            try
            {
                form.Show();
                if (id == "TMDbId") ((CheckBox)form.Controls.Find("chkManual", true).Single()).Checked = true;
                step = "one result"; details(1, 0); pump(400);
                Check(shown() == "poster 1", name + ": the poster of the first result, was " + shown());

                step = "next result before the poster"; clear(); details(2, 300); pump(50); clear(); pump(500);
                Check(shown() == "nothing", name + ": no old poster while the next result is loading, was " + shown());
                details(3, 200); pump(500);
                Check(shown() == "poster 3", name + ": the poster of the next result, was " + shown());

                step = "two posters at once"; clear(); type.GetField("_PosterCache", Any).GetValue(form).GetType().GetMethod("Clear").Invoke(type.GetField("_PosterCache", Any).GetValue(form), null);
                details(1, 300); pump(50); clear(); details(2, 0); pump(600);
                Check(shown() == "poster 2", name + ": the slower poster of the previous result is not shown, was " + shown());

                step = "seen before"; clear(); details(2, -1); GC.Collect(); GC.WaitForPendingFinalizers(); pump(100);
                Check(shown() == "poster 2", name + ": a poster that was shown before, was " + shown());

                step = "missing poster"; clear(); details(9, 0); pump(400);
                Check(shown() == "nothing" && !form.Controls.Find("pnlPicStatus", true).Single().Visible, name + ": a poster that does not exist, was " + shown());

                step = "closed"; clear(); details(3, 200); pump(20); form.Close(); form.Dispose(); pump(400);
                Check(true, name);
            }
            catch (Exception ex) { Check(false, name + ": " + step + ": " + ex.GetBaseException().GetType().Name + " " + ex.GetBaseException().Message); }
        }
    }

    static void Run()
    {
        Master.TempPath = Directory.CreateDirectory("temp").FullName;
        Window("scraper.data.tvdb", "scraper.Data.TVDB.dll", "dlgTVDBSearchResults", "TVDbId");
        Window("scraper.data.imdb", "scraper.Data.IMDB.dll", "dlgIMDBSearchResults_Movie", "IMDbId");
        Window("scraper.data.imdb", "scraper.Data.IMDB.dll", "dlgIMDBSearchResults_TV", "IMDbId");
        Window("scraper.data.tmdb", "scraper.Data.TMDB.dll", "dlgTMDBSearchResults_Movie", "TMDbId");
        Window("scraper.data.tmdb", "scraper.Data.TMDB.dll", "dlgTMDBSearchResults_MovieSet", "TMDbId");
        Window("scraper.data.tmdb", "scraper.Data.TMDB.dll", "dlgTMDBSearchResults_TV", "TMDbId");
    }

    static int Main()
    {
        AppDomain.CurrentDomain.UnhandledException += (s, e) => { Console.WriteLine("Unhandled " + e.ExceptionObject); Environment.Exit(2); };
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var path = e.RequestingAssembly == null ? null : Path.Combine(Path.GetDirectoryName(e.RequestingAssembly.Location), new AssemblyName(e.Name).Name + ".dll"); return path != null && File.Exists(path) ? Assembly.LoadFrom(path) : null; };
        // an error box would wait on the hidden desktop for ever
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, false);
        new Thread(() => { Thread.Sleep(50000); Console.WriteLine("FAILED no result after 50 seconds"); Environment.Exit(3); }) { IsBackground = true }.Start();
        WebRequest.DefaultWebProxy = null;
        ServicePointManager.DefaultConnectionLimit = 20;
        HttpListener server;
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
            var desktop = CreateDesktop("EmberPosterFixture" + Process.GetCurrentProcess().Id, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
            if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) throw new Exception("no hidden desktop");
            Run();
        });
        thread.SetApartmentState(ApartmentState.MTA); // like the scraper thread, which opens these windows
        thread.Start();
        thread.Join();
        Console.WriteLine("    {0} search poster assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
