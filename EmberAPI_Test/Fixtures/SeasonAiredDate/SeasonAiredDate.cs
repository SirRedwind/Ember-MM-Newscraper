using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;
using EmberAPI.MediaContainers;
using Item = EmberAPI.Database.DBElement;

static class SeasonAiredDate
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Incoming = "2015-12-10";
    const string Previous = "2014-03-21";
    static int checks;
    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        checks++;
    }

    static Item Season(string date)
    {
        var item = new Item(Enums.ContentType.TVSeason) { ID = 2, ShowID = 1, TVSeason = new SeasonDetails { Season = 2, Aired = date }, TVShow = new TVShow() };
        item.TVShow.UniqueIDs.TMDbId = 42;
        item.TVSeason.UniqueIDs.TMDbId = 43;
        return item;
    }

    static string Merge(string stored, string incoming, bool requested = true)
    {
        var item = Season(stored);
        var candidates = new List<SeasonDetails> { Season(incoming).TVSeason };
        NFO.MergeDataScraperResults_TVSeason(ref item, candidates, new Structures.ScrapeOptions { bSeasonAired = requested });
        return item.TVSeason.Aired;
    }

    static string DescribeAired()
    {
        var stored = Season(Previous);
        var candidate = Season(Incoming).TVSeason;
        candidate.ScrapedParentIds = stored.TVShow.UniqueIDs;
        var preview = typeof(NFO).Assembly.GetType("EmberAPI.TVSeasonMergePreview", true);
        var sources = new List<(string, int, SeasonDetails)> { ("Fixture", 1, candidate) };
        var lines = (string[])preview.GetMethod("Describe", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null,
            new object[] { stored, Season(Merge(Previous, Incoming)).TVSeason, new Structures.ScrapeOptions { bSeasonAired = true }, Master.eSettings, sources });
        return lines.Single(line => line.Contains("field=Aired"));
    }

    static void VerifyMerge(bool baseline)
    {
        var settings = Master.eSettings;
        settings.TVScraperSeasonAired = true;
        settings.TVScraperEpisodeAired = false;
        Check(Merge("", Incoming) == (baseline ? "" : Incoming), "season-only air date retrieval follows season setting");
        Check(DescribeAired().Contains("reason=disabled") == baseline, "preview uses the same independent setting");
        settings.TVScraperSeasonAired = false;
        settings.TVScraperEpisodeAired = true;
        Check(Merge(Previous, Incoming) == (baseline ? Incoming : Previous), "episode-only air date retrieval does not alter season");
        Check(DescribeAired().Contains("reason=disabled") != baseline, "preview reports disabled season air date");
        settings.TVScraperCleanFields = true;
        Check(Merge(Previous, Incoming) == (baseline ? Incoming : ""), "disabled season clean-field behavior");
        settings.TVScraperSeasonAired = true;
        settings.TVScraperEpisodeAired = false;
        Check(Merge(Previous, "") == (baseline ? "" : Previous), "disabled episode cleaning does not erase season date");
        settings.TVScraperCleanFields = false;
        settings.TVScraperEpisodeAired = true;
        settings.TVLockEpisodeAired = true;
        Check(Merge(Previous, Incoming) == Previous, "existing shared air-date lock retained");
        settings.TVLockEpisodeAired = false;
        Check(Merge(Previous, Incoming, false) == Previous, "unrequested season date preserved");
        Check(Merge(Previous, "") == Previous, "missing provider date retains existing value");
    }

    static void VerifyEditor(bool baseline)
    {
        var app = Assembly.LoadFrom(Path.Combine(Functions.AppPath(), "Ember Media Manager.exe"));
        Type type = app.GetType("Ember_Media_Manager.dlgEdit_TVSeason", true);
        var field = type.GetField("tmpDBElement", Members);
        var fill = type.GetMethod("Data_Fill", Members);
        var save = type.GetMethod("Data_Save", Members);
        foreach (string name in new[] { "en-US", "de-DE" })
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(name);
            using (var dialog = (Form)Activator.CreateInstance(type))
            {
                var item = Season(Incoming);
                field.SetValue(dialog, item);
                fill.Invoke(dialog, new object[] { false });
                var picker = (DateTimePicker)type.GetProperty("dtpAired", Members).GetValue(dialog, null);
                Check(picker.CustomFormat == (baseline ? "yyyy-dd-MM" : "yyyy-MM-dd"), "season date format is chronological ISO order");
                Check(picker.Checked && picker.Value.Date == new DateTime(2015, 12, 10), "stored ISO date parsed without month/day swap");
                save.Invoke(dialog, null);
                Check(item.TVSeason.Aired == Incoming, "unchanged date round trip");
                item.TVSeason.Aired = "";
                fill.Invoke(dialog, new object[] { false });
                Check(picker.Checked == baseline, "blank rescraped date clears the editor checkbox");
                save.Invoke(dialog, null);
                Check(item.TVSeason.Aired == (baseline ? Incoming : ""), "blank date cannot reintroduce stale value");
                if (!baseline)
                {
                    item.TVSeason.Aired = "unparseable legacy date";
                    fill.Invoke(dialog, new object[] { false });
                    Check(!picker.Checked, "malformed legacy date does not throw or show a misleading value");
                    save.Invoke(dialog, null);
                    Check(item.TVSeason.Aired == "unparseable legacy date", "unchecked malformed legacy date retained");
                    item.TVSeason.Aired = "0001-01-01";
                    fill.Invoke(dialog, new object[] { false });
                    Check(!picker.Checked, "out-of-range legacy date does not crash the editor");
                    save.Invoke(dialog, null);
                    Check(item.TVSeason.Aired == "0001-01-01", "out-of-range legacy date retained");
                    item.TVSeason.Aired = name == "en-US" ? "12/10/2015" : "10.12.2015";
                    fill.Invoke(dialog, new object[] { false });
                    Check(picker.Checked && picker.Value.Date == new DateTime(2015, 12, 10), "recognized legacy culture-specific date loaded");
                    save.Invoke(dialog, null);
                    Check(item.TVSeason.Aired == Incoming, "legacy date normalized on save");
                    picker.Value = new DateTime(2020, 4, 19);
                    picker.Checked = true;
                    save.Invoke(dialog, null);
                    Check(item.TVSeason.Aired == "2020-04-19", "explicit valid date replaces malformed legacy data");
                    picker.Checked = false;
                    save.Invoke(dialog, null);
                    Check(item.TVSeason.Aired == "", "explicit uncheck clears a valid date");
                }
            }
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool baseline = args.Contains("--baseline");
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested architecture");
        Master.eSettings = new Settings { GeneralLanguage = "en-US" };
        VerifyMerge(baseline);
        VerifyEditor(baseline);
        Console.WriteLine("{0}: {1} season air-date assertions", baseline ? "Baseline reproduced existing defects" : "Corrected", checks);
    }
}
