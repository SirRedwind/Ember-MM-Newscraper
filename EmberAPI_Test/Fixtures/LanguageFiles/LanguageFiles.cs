// The NFO of a movie set without a folder, and language files that cannot be used.
// No window is shown. Pass --x64 for the x64 build.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;

static class LanguageFiles
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }
    static clsXmlTranslations Read(string folder) => (clsXmlTranslations)Activator.CreateInstance(typeof(clsXmlTranslations), Any, null, new object[] { folder }, null);
    static T Get<T>(Form form, string name) where T : class
    {
        var property = form.GetType().GetProperty(name, Any);
        return (property != null ? property.GetValue(form, null) : form.GetType().GetField(name, Any).GetValue(form)) as T;
    }
    static void Settings(Action<ComboBox, Label> check)
    {
        var type = Assembly.LoadFrom(Path.Combine(Functions.AppPath(), "Ember Media Manager.exe")).GetTypes().Single(t => t.Name == "dlgSettings");
        using (var form = (Form)Activator.CreateInstance(type, true))
        {
            GC.KeepAlive(Get<TreeView>(form, "tvSettingsList").Handle);
            type.GetMethod("frmSettings_Load", Any).Invoke(form, new object[] { form, EventArgs.Empty });
            check(Get<ComboBox>(form, "cbGeneralLanguage"), Get<Label>(form, "lblGeneralLanguageFiles"));
        }
    }
    static bool Shown(Control control) => (bool)typeof(Control).GetMethod("GetState", Any).Invoke(control, new object[] { 2 });

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        string sets = Path.GetFullPath("sets");
        var s = Master.eSettings = new Settings { MovieSetUseExpert = true, MovieSetPathExpertSingle = sets, MovieSetNFOExpertSingle = @"<settitle>\<settitle>.nfo" };
        AdvancedSettings.Start();

        // The folder of the set does not exist, then it does
        string nfo = Path.Combine(sets, "Zootopia Collection", "Zootopia Collection.nfo");
        foreach (string plot in new[] { "First", "Second" })
        {
            var set = new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new Movieset { Title = "Zootopia Collection", Plot = plot } };
            NFO.SaveToNFO_MovieSet(ref set);
            Check(File.Exists(nfo) && File.ReadAllText(nfo).Contains(plot) && set.NfoPath == nfo, "the NFO of a movie set is saved: " + plot);
        }

        string folder = Directory.CreateDirectory("Translations test").FullName;
        Action<string, string> write = (name, text) => File.WriteAllText(Path.Combine(folder, name), text);
        write("en-US.xml", "<resources><string name=\"2\">Exit</string></resources>");
        write("db-DB.xml", "<resources><string name=\"2\">2</string></resources>");
        write("de-DE.xml", "<resources><string name=\"2\">Beenden</string></resources>");
        write("German_(de_DE).xml", "<strings><string id=\"2\">Beenden</string></strings>");
        write("a.xml", "<resources />"); write("notes.txt", "text");
        var read = Read(folder);
        Check(read.Translations.Select(t => t.Description).SequenceEqual(new[] { "German (Germany) (de-DE)", "English (United States of America) (en-US)" }), "only languages that work are offered: " + string.Join("; ", read.Translations.Select(t => t.Description)));
        Check(read.UnreadableFiles.OrderBy(f => f).SequenceEqual(new[] { "a.xml", "German_(de_DE).xml" }), "the others are known: " + string.Join("; ", read.UnreadableFiles));
        foreach (string[] pair in new[] { new[] { "de-DE", "Beenden" }, new[] { "en-US", "Exit" }, new[] { "db-DB", "default" }, new[] { "German_(de_DE)", "default" } })
        {
            s.GeneralLanguage = pair[0];
            Check(read.GetString(2, "default") == pair[1], pair[0] + " gives: " + read.GetString(2, "default"));
        }
        var none = Read(Path.Combine(folder, "missing"));
        Check(none.Translations.Single().Language == "en-US" && none.UnreadableFiles.Count == 0, "without the folder there is English");

        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            Settings((list, files) => Check(list.Items.Count == 1 && list.Text.EndsWith("(en-US)") && !Shown(files), "the languages of this version: " + string.Join("; ", list.Items.Cast<object>())));
            Master.eLang = read; s.GeneralLanguage = "db-DB";
            Settings((list, files) =>
            {
                Check(list.Items.Count == 2 && list.Text.EndsWith("(en-US)"), "the numbers are replaced with English: " + list.Text);
                Check(Shown(files) && files.Text.Contains("German_(de_DE).xml") && !files.Text.Contains("db-DB"), "the settings name the files: " + files.Text);
            });
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine(failed == 0 ? "Passed {0} language file assertions." : "FAILED {1} of {0} assertions.", checks, failed);
        return failed;
    }
}
