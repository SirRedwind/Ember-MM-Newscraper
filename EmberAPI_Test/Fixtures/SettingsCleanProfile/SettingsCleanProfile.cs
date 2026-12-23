using System;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using EmberAPI;

// Run in an empty disposable working directory using the selected runtime.
static class SettingsCleanProfile
{
    static int checks;

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
    }

    static string Profile(string root, string name)
    {
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        return Path.Combine(Master.SettingsPath, "Settings.xml");
    }

    static Settings ReadSettings(string path)
    {
        using (var reader = File.OpenRead(path))
            return (Settings)new XmlSerializer(typeof(Settings)).Deserialize(reader);
    }

    static bool OptInsDisabled(Settings settings) =>
        !settings.MovieScraperParallel && !settings.TVScraperParallel &&
        !settings.MovieScraperApplyVerifiedMerge && !settings.TVShowScraperApplyVerifiedMerge &&
        !settings.TVChildScraperApplyVerifiedMerge;

    static void LoadFreshInstance()
    {
        Master.eSettings = new Settings { GeneralLanguage = "es-ES", MovieScraperParallel = true };
        Master.eSettings.Load();
    }

    [STAThread]
    static void Main(string[] args)
    {
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        string root = Directory.GetCurrentDirectory();

        string path = Profile(root, "fresh");
        Check(!File.Exists(path), "genuinely missing settings");
        LoadFreshInstance();
        Check(Master.eSettings.GeneralLanguage == "en-US" && OptInsDisabled(Master.eSettings), "new profile uses normal defaults");
        Check(Master.eSettings.MovieUseFrodo && Master.eSettings.TVUseFrodo, "normal file naming defaults");
        Check(Master.eSettings.GeneralMainTabSorting.Count == 3, "main tab defaults initialized");
        var saved = ReadSettings(path);
        Check(saved.Version == 1 && saved.MovieUseFrodo && saved.TVUseFrodo && OptInsDisabled(saved), "complete defaults persisted on first load");
        var firstBytes = File.ReadAllBytes(path);
        LoadFreshInstance();
        Check(Master.eSettings.MovieUseFrodo && Master.eSettings.TVUseFrodo && OptInsDisabled(Master.eSettings), "subsequent load retains defaults");
        Check(firstBytes.SequenceEqual(File.ReadAllBytes(path)), "restart does not rewrite current settings");

        path = Profile(root, "existing");
        Master.eSettings = new Settings
        {
            GeneralLanguage = "de-DE",
            MovieUseExpert = true,
            TVUseExpert = true,
            MoviePosterExpertSingle = "fixture-poster.jpg",
            MovieScraperParallel = true,
            TVScraperParallel = true,
            MovieScraperApplyVerifiedMerge = true,
            TVChildScraperApplyVerifiedMerge = true
        };
        Master.eSettings.MovieGeneralMediaListSorting.Add(new Settings.ListSorting { Column = "Title", LabelID = -1, LabelText = "Custom title" });
        Master.eSettings.Save();
        var existingBytes = File.ReadAllBytes(path);
        LoadFreshInstance();
        Check(Master.eSettings.GeneralLanguage == "de-DE" && Master.eSettings.MoviePosterExpertSingle == "fixture-poster.jpg", "existing language and artwork naming");
        Check(Master.eSettings.MovieUseExpert && Master.eSettings.TVUseExpert && !Master.eSettings.MovieUseFrodo && !Master.eSettings.TVUseFrodo, "existing expert naming preserved");
        Check(Master.eSettings.MovieScraperParallel && Master.eSettings.TVScraperParallel && Master.eSettings.MovieScraperApplyVerifiedMerge && Master.eSettings.TVChildScraperApplyVerifiedMerge, "existing opt-ins preserved");
        Check(Master.eSettings.MovieGeneralMediaListSorting.Single().LabelID == -1, "negative legacy column label retained");
        Check(existingBytes.SequenceEqual(File.ReadAllBytes(path)), "valid current-version XML is unchanged");
        Master.eSettings.MoviePosterExpertSingle = "replacement-poster.jpg";
        Master.eSettings.MovieScraperParallel = false;
        Master.eSettings.Save();
        LoadFreshInstance();
        Check(Master.eSettings.MoviePosterExpertSingle == "replacement-poster.jpg" && !Master.eSettings.MovieScraperParallel, "changed settings persist across load");

        path = Profile(root, "legacy");
        File.WriteAllText(path, "<Settings version=\"0\"><GeneralLanguage>English_(en_US)</GeneralLanguage>" +
            "<MovieUseExpert>true</MovieUseExpert><MoviePosterExpertSingle>legacy-poster.jpg</MoviePosterExpertSingle>" +
            "<MoviePosterPrefSize>Xlrg</MoviePosterPrefSize><MovieScraperParallel>true</MovieScraperParallel>" +
            "<MovieGeneralMediaListSorting><ListSorting><Column>Title</Column><LabelID>-1</LabelID></ListSorting></MovieGeneralMediaListSorting></Settings>");
        LoadFreshInstance();
        Check(Master.eSettings.Version == 1 && Master.eSettings.GeneralLanguage == "en-US", "legacy version and language migration");
        Check(Master.eSettings.MoviePosterPrefSize == Enums.MoviePosterSize.Any, "legacy size enum repaired");
        Check(Master.eSettings.MovieUseExpert && Master.eSettings.MoviePosterExpertSingle == "legacy-poster.jpg" && Master.eSettings.MovieScraperParallel, "legacy custom settings survive repair");
        Check(Master.eSettings.MovieGeneralMediaListSorting.Single().LabelID == -1, "legacy signed label survives repair");
        Check(!File.Exists(path + "_backup") && ReadSettings(path).MoviePosterExpertSingle == "legacy-poster.jpg", "repair persisted without destructive fallback");

        foreach (var scenario in new[] { "malformed", "empty" })
        {
            path = Profile(root, scenario);
            File.WriteAllText(path, scenario == "malformed" ? "<Settings><GeneralLanguage>de-DE" : "");
            var corruptBytes = File.ReadAllBytes(path);
            LoadFreshInstance();
            Check(File.Exists(path + "_backup") && corruptBytes.SequenceEqual(File.ReadAllBytes(path + "_backup")), scenario + " original backed up");
            Check(ReadSettings(path).Version == 1 && OptInsDisabled(Master.eSettings), scenario + " distinct recovery defaults persisted");
        }

        path = Profile(root, "locked");
        File.WriteAllText(path, "<Settings version=\"1\"><GeneralLanguage>de-DE</GeneralLanguage></Settings>");
        var lockedBytes = File.ReadAllBytes(path);
        var sentinel = new Settings { GeneralLanguage = "fr-FR", MovieScraperParallel = true };
        Master.eSettings = sentinel;
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { Master.eSettings.Load(); throw new InvalidOperationException("expected sharing violation"); }
            catch (IOException ex) when (!(ex is FileNotFoundException)) { checks++; }
            Check(ReferenceEquals(Master.eSettings, sentinel), "inaccessible settings do not replace current settings");
        }
        Check(lockedBytes.SequenceEqual(File.ReadAllBytes(path)) && !File.Exists(path + "_backup"), "locked file untouched");

        path = Profile(root, "directory");
        Directory.CreateDirectory(path);
        Master.eSettings = sentinel;
        try { Master.eSettings.Load(); throw new InvalidOperationException("expected inaccessible settings path"); }
        catch (UnauthorizedAccessException) { checks++; }
        Check(ReferenceEquals(Master.eSettings, sentinel) && Directory.Exists(path) && !File.Exists(path + "_backup"), "invalid file path is not missing settings");

        Console.WriteLine("Passed {0} focused settings initialization and compatibility assertions.", checks);
    }
}
