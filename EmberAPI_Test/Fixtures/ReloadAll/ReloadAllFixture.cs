using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EmberAPI;

// A full reload asks first and does not send everything to Kodi again. Changing a folder reloads only if it matters.
static class ReloadAllFixture
{
    static int checks, failed;
    static void Check(bool condition, string message) { checks++; if (condition) return; failed++; Console.WriteLine("FAILED " + message); }

    sealed class Recorder : Interfaces.GenericModule
    {
        public readonly List<Enums.ModuleEventType> Events = new List<Enums.ModuleEventType>();
        public event Interfaces.GenericModule.GenericEventEventHandler GenericEvent { add { } remove { } }
        public event Interfaces.GenericModule.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.GenericModule.ModuleSetupChangedEventHandler ModuleSetupChanged { add { } remove { } }
        public event Interfaces.GenericModule.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public bool Enabled { get; set; }
        public bool IsBusy { get { return false; } }
        public string ModuleName { get { return "Recorder"; } }
        public List<Enums.ModuleEventType> ModuleType { get { return Enum.GetValues(typeof(Enums.ModuleEventType)).Cast<Enums.ModuleEventType>().ToList(); } }
        public string ModuleVersion { get { return "1"; } }
        public void Init(string a, string b) { }
        public Containers.SettingsPanel InjectSetup() { return null; }
        public void SaveSetup(bool d) { }
        public Interfaces.ModuleResult RunGeneric(Enums.ModuleEventType type, ref List<object> p, ref object s, ref Database.DBElement e) { Events.Add(type); return new Interfaces.ModuleResult(); }
    }

    static void Run(Enums.ModuleEventType type) { Database.DBElement element = null; List<object> values = null; ModulesManager.Instance.RunGeneric(type, ref values, null, false, ref element); }

    static void Sync()
    {
        var modules = ModulesManager.Instance;
        var recorder = new Recorder();
        Check(!modules.AnySyncEnabled, "without a module nothing is sent");
        modules.externalGenericModules.Add(new ModulesManager._externalGenericModuleClass { ProcessorModule = recorder });
        Check(!modules.AnySyncEnabled, "a module that is off gets nothing");
        recorder.Enabled = true;
        Check(modules.AnySyncEnabled, "a module that is on gets the changes");
        var sync = new[] { Enums.ModuleEventType.Sync_Movie, Enums.ModuleEventType.Sync_MovieSet, Enums.ModuleEventType.Sync_TVEpisode, Enums.ModuleEventType.Sync_TVSeason, Enums.ModuleEventType.Sync_TVShow };
        Check(!modules.SkipSync, "changes are sent by default");
        foreach (var type in sync) Run(type);
        Check(recorder.Events.SequenceEqual(sync), "each change is sent");
        recorder.Events.Clear();
        modules.SkipSync = true;
        foreach (var type in sync) Run(type);
        Check(recorder.Events.Count == 0, "during a reload they are not");
        foreach (var type in new[] { Enums.ModuleEventType.Remove_Movie, Enums.ModuleEventType.Remove_TVEpisode, Enums.ModuleEventType.AfterEdit_Movie }) Run(type);
        Check(recorder.Events.Count == 3, "everything else still is, also removals");
        modules.SkipSync = false;
        Run(Enums.ModuleEventType.Sync_Movie);
        Check(recorder.Events.Count == 4, "after the reload changes are sent again");
    }

    static string Texts(Control control) { return string.Join("|", new[] { control.Text }.Concat(control.Controls.Cast<Control>().Select(Texts))); }
    static IEnumerable<Control> All(Control control) { return new[] { control }.Concat(control.Controls.Cast<Control>().SelectMany(All)); }

    static void Window()
    {
        var type = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe")).GetTypes().Single(t => t.Name == "dlgReloadAll");
        using (var window = (Form)Activator.CreateInstance(type, "4,133 Movies", true, true))
        {
            Check(Texts(window).Contains("4,133 Movies") && Texts(window).Contains("Not Now"), "the window says what is reloaded");
            Check(((Button)window.AcceptButton).DialogResult == DialogResult.Cancel, "Enter does not start a reload");
            Check(!(bool)type.GetProperty("WithSync").GetValue(window), "Kodi does not get everything by default");
            All(window).OfType<CheckBox>().Single().Checked = true;
            Check((bool)type.GetProperty("WithSync").GetValue(window), "but on request");
        }
        using (var window = (Form)Activator.CreateInstance(type, "3 TV Shows", false, false)) Check(!Texts(window).Contains("settings are saved") && !Texts(window).Contains("Not Now"), "from the menu it is a plain question");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings();
        AdvancedSettings.Start();
        Sync();
        Window();
        Console.WriteLine("Passed {0} reload checks, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
