// Verifies how the edit window and the settings window handle a missing folder for movie set images.
// No window is shown. Pass --x64 for the x64 build. Pass --labels to list the texts of the Kodi settings page.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;

static class MovieSetArtworkFolder
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks;

    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }
    static object Create(string name) => Activator.CreateInstance(Assembly.LoadFrom(Path.Combine(Functions.AppPath(), "Ember Media Manager.exe")).GetTypes().Single(t => t.Name == name), true);
    static void Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Any).Invoke(target, args);
    static T Get<T>(object target, string name) where T : class
    {
        var property = target.GetType().GetProperty(name, Any);
        return (property != null ? property.GetValue(target, null) : target.GetType().GetField(name, Any).GetValue(target)) as T;
    }

    static void Print(Control control, int level)
    {
        Console.WriteLine(new string(' ', level * 2) + control.GetType().Name + " " + control.Name + " \"" + control.Text + "\"");
        foreach (Control child in control.Controls) Print(child, level + 1);
    }

    static Form Edit()
    {
        var dialog = (Form)Create("dlgEdit_Movieset");
        dialog.GetType().GetField("tmpDBElement", Any).SetValue(dialog, new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new Movieset { Title = "Set" } });
        Call(dialog, "Setup");
        Call(dialog, "Data_Fill", true);
        return dialog;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        var s = Master.eSettings = new Settings { MovieUseFrodo = true, MoviePosterFrodo = true, MovieFanartFrodo = true };
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            using (var dialog = Edit())
            {
                var images = Get<TabPage>(dialog, "tpImages");
                Check(images.Controls.Count == 1 && images.Controls[0].Text.Contains("Files and Sources"), "edit window explains the missing folder");
            }
            s.MovieSetUseMatrix = s.MovieSetPosterMatrix = true;
            s.MovieSetPathMatrix = Directory.CreateDirectory("sets").FullName;
            s.MovieSetPathExtended = s.MovieSetPathMatrix;
            using (var dialog = Edit())
            {
                var hidden = typeof(Control).GetMethod("GetState", Any);
                Func<string, bool> visible = name => (bool)hidden.Invoke(Get<Control>(dialog, name), new object[] { 2 });
                Check(visible("pnlPoster") && !visible("pnlFanart"), "edit window follows the movie set settings instead of the movie settings");
            }
            using (var settings = (Form)Create("dlgSettings"))
            {
                settings.GetType().GetProperty("InitialPanel", Any).SetValue(settings, "pnlMovieSetSources", null);
                var tree = Get<TreeView>(settings, "tvSettingsList");
                GC.KeepAlive(tree.Handle);
                Call(settings, "frmSettings_Load", settings, EventArgs.Empty);
                Check(!Get<CheckBox>(settings, "chkMovieSetUseExtended").Checked, "opening the settings does not enable a disabled scheme");
                Check(tree.SelectedNode != null && tree.SelectedNode.Name == "pnlMovieSetSources", "settings open on the movie set folder page");
                Check(Get<Label>(settings, "lblSettingsCurrent").Text == "MovieSets - Files and Sources", "settings page title");
                var page = Get<Panel>(settings, "pnlMovieSetSources");
                Check(page.Controls.Find("txtMovieSetPathMatrix", true).Length == 1, "settings page contains the Kodi folder");
                foreach (string kind in new[] { "Matrix", "Extended", "MSAA" })
                {
                    var enabled = Get<CheckBox>(settings, "chkMovieSetUse" + kind);
                    var folder = Get<TextBox>(settings, "txtMovieSetPath" + kind);
                    enabled.Checked = false;
                    Check(folder.Enabled && Get<Button>(settings, "btnMovieSetPath" + kind + "Browse").Enabled, kind + " folder can be chosen before the scheme is enabled");
                    folder.Text = "";
                    Check(!enabled.Checked, kind + " stays disabled without a folder");
                    folder.Text = Path.GetTempPath();
                    Check(enabled.Checked && Get<CheckBox>(settings, "chkMovieSetPoster" + kind).Checked, kind + " is enabled by choosing a folder");
                }
                if (args.Contains("--labels")) Print(Get<Control>(settings, "tpMovieSetFileNamingKodi"), 0);
            }
            Console.WriteLine("Passed {0} movie set artwork folder assertions.", checks);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
}
