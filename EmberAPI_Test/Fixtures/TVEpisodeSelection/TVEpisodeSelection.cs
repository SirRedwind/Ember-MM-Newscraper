using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EmberAPI;

// Run against an isolated Release x86 runtime and a working directory containing
// Profiles/Default/MyVideos48.emm and episodes.txt. The latter contains three
// pipe-separated episode ID, file ID and disposable media path rows. The database
// must contain those file-backed episodes titled Fixture episode 0, 1 and 2.
// Pass --baseline when reproducing the fault with the checkpoint 51 executable.
static class TVEpisodeSelection
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks;

    static object Member(object owner, string name)
    {
        var type = owner.GetType();
        var property = type.GetProperty(name, Instance);
        return property != null ? property.GetValue(owner) : type.GetField(name, Instance).GetValue(owner);
    }

    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }

    static void Select(DataGridView grid, params int[] rows)
    {
        grid.ClearSelection();
        foreach (int row in rows) grid.Rows[row].Selected = true;
    }

    static void PrepareGrid(Form form, DataGridView grid, string name, params string[] columns)
    {
        var type = form.GetType();
        grid.SelectionChanged -= (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), form,
            type.GetMethod(name + "_SelectionChanged", Instance));
        grid.CellEnter -= (DataGridViewCellEventHandler)Delegate.CreateDelegate(typeof(DataGridViewCellEventHandler), form,
            type.GetMethod(name + "_CellEnter", Instance));
        grid.DataSource = null;
        grid.AllowUserToAddRows = false;
        grid.Columns.Clear();
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = true;
        foreach (string column in columns) grid.Columns.Add(column, column);
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(!Environment.Is64BitProcess, "x86 fixture");
        string root = Directory.GetCurrentDirectory();
        Master.SettingsPath = Path.Combine(root, "Profiles", "Default");
        Master.eSettings = new Settings { TVScraperMetaDataScan = false };
        AdvancedSettings.Start();
        Master.DB.Connect_MyVideos();
        try
        {
            var rows = File.ReadAllLines(Path.Combine(root, "episodes.txt"))
                .Select(line => line.Split('|')).ToArray();
            Check(rows.Length == 3, "three isolated episode rows");
            var formType = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe"))
                .GetType("Ember_Media_Manager.frmMain", true);
            using (var form = (Form)Activator.CreateInstance(formType))
            {
                var shows = (DataGridView)Member(form, "dgvTVShows");
                var episodes = (DataGridView)Member(form, "dgvTVEpisodes");
                PrepareGrid(form, shows, "dgvTVShows", "idShow", "ListTitle");
                PrepareGrid(form, episodes, "dgvTVEpisodes", "idFile", "idEpisode", "strFilePath");
                formType.GetField("currThemeType", Instance).SetValue(form, Enums.ContentType.TVEpisode);
                for (int i = 0; i < 5; i++) shows.Rows.Add(i + 100, "Fixture show " + i);
                foreach (var row in rows) episodes.Rows.Add(long.Parse(row[1]), long.Parse(row[0]), row[2]);
                foreach (var name in new[] { "tmrKeyBuffer", "tmrWait_TVEpisode", "tmrWait_TVShow", "tmrLoad_TVEpisode", "tmrLoad_TVShow" })
                    ((Timer)Member(form, name)).Stop();

                var completed = formType.GetMethod("Scraper_RunWorkerCompleted_TVEpisode", Instance);
                var resultType = formType.GetNestedType("Results", BindingFlags.NonPublic);
                var title = (Label)Member(form, "lblTitle");
                var result = Activator.CreateInstance(resultType);
                resultType.GetField("ScrapeType", Instance).SetValue(result, Enums.ScrapeType.SelectedAuto);
                var worker = new BackgroundWorker();
                void Complete() => completed.Invoke(form, new object[] { worker, new RunWorkerCompletedEventArgs(result, null, false) });
                long CurrentEpisode() => ((Database.DBElement)Member(form, "currTV")).ID;
                void VerifySelection(string label, int wrongIndex = -1)
                {
                    var chosen = episodes.SelectedRows[0];
                    long id = Convert.ToInt64(chosen.Cells["idEpisode"].Value);
                    var selected = episodes.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).OrderBy(i => i).ToArray();
                    title.Text = "Stale details";
                    Complete();
                    if (baseline && wrongIndex >= 0)
                    {
                        if (wrongIndex >= episodes.Rows.Count)
                            Check(title.Text == "", label + " reproduces cleared details");
                        else
                            Check(CurrentEpisode() == long.Parse(rows[wrongIndex][0]) && CurrentEpisode() != id,
                                label + " reproduces incorrect episode");
                    }
                    else
                    {
                        Check(CurrentEpisode() == id && title.Text == "Fixture episode " + chosen.Index,
                            label + " loaded current episode");
                    }
                    Check(selected.SequenceEqual(episodes.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).OrderBy(i => i)),
                        label + " preserves row selection");
                }

                Select(shows, 0);
                Select(episodes);
                title.Text = "Stale details";
                Complete();
                Check(title.Text == "", "empty episode selection clears details");

                Select(shows);
                Select(episodes, 1);
                if (baseline)
                {
                    try { Complete(); throw new InvalidOperationException("expected wrong-grid exception"); }
                    catch (TargetInvocationException ex) when (ex.InnerException is ArgumentOutOfRangeException)
                    { checks++; }
                }
                else VerifySelection("episode selected with no show selection");

                Select(shows, 0);
                Select(episodes, 1);
                VerifySelection("single episode with different show index", baseline ? 0 : -1);

                Select(shows, 1);
                Select(episodes, 0);
                Select(episodes, 2);
                VerifySelection("selection changed during scraper work", baseline ? 1 : -1);

                Select(episodes, 0, 2);
                int selectedIndex = episodes.SelectedRows[0].Index;
                Select(shows, selectedIndex == 0 ? 2 : 0);
                VerifySelection("multiple selected episodes", baseline ? shows.SelectedRows[0].Index : -1);

                Select(shows, 4);
                Select(episodes, 1);
                VerifySelection("show index beyond episode grid", baseline ? 4 : -1);
            }
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} focused {1} episode completion assertions passed.", checks, baseline ? "baseline reproduction" : "regression");
    }
}
