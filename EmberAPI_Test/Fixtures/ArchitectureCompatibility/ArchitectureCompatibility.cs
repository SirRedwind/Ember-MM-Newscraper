using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using EmberAPI;
using NLog;
using NLog.Targets;

// Run from a disposable full Release runtime containing an isolated profile.
static class ArchitectureCompatibility
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks;

    [DllImport(@"Bin\MediaInfo.DLL")]
    static extern IntPtr MediaInfo_New();
    [DllImport(@"Bin\MediaInfo.DLL", CharSet = CharSet.Unicode)]
    static extern UIntPtr MediaInfo_Open(IntPtr handle, string filename);
    [DllImport(@"Bin\MediaInfo.DLL")]
    static extern void MediaInfo_Delete(IntPtr handle);

    static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException(label);
        checks++;
    }

    static void VerifyForkIdentity(Assembly app)
    {
        const string repository = "https://github.com/SirRedwind/Ember-MM-Newscraper";
        var resources = app.GetType("Ember_Media_Manager.My.Resources.Resources", true);
        string Link(string name) => (string)resources.GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetValue(null, null);
        Check(Link("urlReleaseThread") == repository + "/releases", "version click opens fork releases");
        Check(Link("urlEmberMediaManager") == repository, "About opens fork repository");
        Check(Link("urlEmberBugTracker") == repository + "/discussions", "feedback opens enabled fork discussions");
        Check(app.GetCustomAttribute<AssemblyDescriptionAttribute>().Description == repository, "application metadata identifies fork");
        Check(typeof(Master).Assembly.GetCustomAttribute<AssemblyDescriptionAttribute>().Description == repository, "API metadata identifies fork");
        var aboutType = app.GetType("Ember_Media_Manager.dlgAbout", true);
        using (var about = (Form)Activator.CreateInstance(aboutType))
        {
            aboutType.GetMethod("frmAbout_Load", Members).Invoke(about, new object[] { about, EventArgs.Empty });
            var credits = ((IEnumerable)aboutType.GetField("CredList", Members).GetValue(about)).Cast<object>().ToArray();
            string Text(object line) => (string)line.GetType().GetProperty("Text").GetValue(line, null);
            Check(credits.Any(line => Text(line).Contains("SirRedwind's development fork")), "fork maintenance visible in About");
            Check(credits.Any(line => Text(line).Contains("DanCooper's Ember 1.x")), "upstream maintenance visible in About");
            Check(credits.Any(line => Text(line).Contains("Jason Schnitzler")), "original creator credit retained");
            string copyright = app.GetCustomAttribute<AssemblyCopyrightAttribute>().Copyright;
            // The About dialog reads My.Application.Info, which identifies the entry assembly
            // when the form is hosted by this fixture. Check the real application's metadata.
            Check(copyright.Contains("2021"), "original application copyright notice retained");
            var picture = (PictureBox)aboutType.GetProperty("picDisplay", Members).GetValue(about, null);
            using (var image = new Bitmap(1, 1))
            using (var graphics = Graphics.FromImage(image))
                foreach (var line in credits.Where(line => Text(line).Contains("development fork") || Text(line).Contains("DanCooper's Ember 1.x")))
                    Check(graphics.MeasureString(Text(line), (Font)line.GetType().GetProperty("Font").GetValue(line, null)).Width <= picture.ClientSize.Width, "new attribution line fits About dialog");
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool x64 = args.Contains("--x64");
        Check(Environment.Is64BitProcess == x64, "requested process architecture");
        Check(Master.Version.EndsWith(x64 ? " x64" : " x86"), "application version display architecture");
        string sample = Path.GetFullPath(args[0]);
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "Profiles", "Default")).FullName;
        Master.TempPath = Directory.CreateDirectory(Path.Combine(Functions.AppPath(), "Temp")).FullName;
        Master.eSettings = new Settings();
        Master.eSettings.Load();
        APIXML.CacheAllXml();
        AdvancedSettings.Start();
        Functions.CreateDefaultOptions();
        var errors = new MemoryTarget { Layout = "${logger}: ${message} ${exception:format=type,message}" };
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(LogLevel.Error, LogLevel.Fatal, errors);
        LogManager.Configuration = config;
        Master.DB.Connect_MyVideos();
        try
        {
            Check(Master.DB.MyVideosDBConn.State == System.Data.ConnectionState.Open, "SQLite opened profile database");
            Master.DB.LoadAll_Certifications();
            Master.DB.LoadAll_Countries();
            Master.DB.LoadAll_Genres();
            Master.DB.LoadAll_Studios();
            using (var command = Master.DB.MyVideosDBConn.CreateCommand())
            {
                command.CommandText = "PRAGMA integrity_check";
                Check(Convert.ToString(command.ExecuteScalar()) == "ok", "SQLite integrity");
            }

            var app = Assembly.LoadFrom(Path.Combine(Functions.AppPath(), "Ember Media Manager.exe"));
            var expectedArchitecture = x64 ? ProcessorArchitecture.Amd64 : ProcessorArchitecture.X86;
            Check(app.GetName().ProcessorArchitecture == expectedArchitecture, "actual executable architecture");
            Check(typeof(Master).Assembly.GetName().ProcessorArchitecture == expectedArchitecture, "actual API architecture");
            VerifyForkIdentity(app);
            var mainType = app.GetType("Ember_Media_Manager.frmMain", true);
            using (var owner = (Form)Activator.CreateInstance(mainType))
            {
                var manager = ModulesManager.Instance;
                var pairs = new Dictionary<string, string>
                {
                    {"MainMenu", "mnuMain"}, {"MainToolStrip", "tsMain"},
                    {"MediaListMovies", "dgvMovies"}, {"MediaListMovieSets", "dgvMovieSets"},
                    {"MediaListTVEpisodes", "dgvTVEpisodes"}, {"MediaListTVSeasons", "dgvTVSeasons"},
                    {"MediaListTVShows", "dgvTVShows"}, {"ContextMenuMovieList", "cmnuMovie"},
                    {"ContextMenuMovieSetList", "cmnuMovieSet"}, {"ContextMenuTVEpisodeList", "cmnuEpisode"},
                    {"ContextMenuTVSeasonList", "cmnuSeason"}, {"ContextMenuTVShowList", "cmnuShow"},
                    {"TrayMenu", "cmnuTray"}
                };
                foreach (var pair in pairs)
                {
                    object control = mainType.GetProperty(pair.Value, Members).GetValue(owner, null);
                    manager.RuntimeObjects.GetType().GetProperty(pair.Key).SetValue(manager.RuntimeObjects, control, null);
                }
                var resolver = (ResolveEventHandler)Delegate.CreateDelegate(typeof(ResolveEventHandler), owner,
                    mainType.GetMethod("MyResolveEventHandler", Members));
                AppDomain.CurrentDomain.AssemblyResolve += resolver;
                try
                {
                    manager.LoadModules();
                    var expected = Directory.GetFiles(Path.Combine(Functions.AppPath(), "Modules"), "*.dll", SearchOption.AllDirectories)
                        .Select(Path.GetFileNameWithoutExtension).Where(n => n.StartsWith("generic.", StringComparison.OrdinalIgnoreCase) || n.StartsWith("scraper.", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var field in typeof(ModulesManager).GetFields().Where(f => f.Name.StartsWith("external")))
                        if (field.GetValue(manager) is IEnumerable modules)
                            foreach (var module in modules)
                                registered.Add((string)module.GetType().GetField("AssemblyName").GetValue(module));
                    Check(registered.SetEquals(expected), "initialized every application module: missing " + string.Join(", ", expected.Except(registered)));
                    Console.WriteLine("Initialized {0} Ember modules", registered.Count);
                }
                finally { AppDomain.CurrentDomain.AssemblyResolve -= resolver; }
            }

            IntPtr handle = MediaInfo_New();
            Check(handle != IntPtr.Zero, "legacy MediaInfo native library loaded");
            try { Check(MediaInfo_Open(handle, sample).ToUInt64() > 0, "legacy MediaInfo opened fixture video"); }
            finally { MediaInfo_Delete(handle); }
            var frame = EmberAPI.FFmpeg.FFmpeg.ExtractImageFromVideo(sample, 2, true);
            Check(frame != null && frame.Image.ImageOriginal.Image.Width > 0, "actual FFmpeg frame extraction");
            Check(errors.Logs.Count == 0, "no application errors: " + string.Join("; ", errors.Logs));
            Console.WriteLine("Passed {0} architecture compatibility assertions", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
