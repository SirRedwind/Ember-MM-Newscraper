using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using EmberAPI;
using EmberAPI.MediaContainers;
using Row = EmberAPI.ModulesManager._XMLEmberModuleClass;

static class RetiredTrailerProviders
{
    static readonly string[] Legacy =
    {
        "scraper.Trailer.Apple", "scraper.Trailer.Davestrailerpage", "scraper.Trailer.VideobusterDE"
    };
    const string TMDb = "scraper.Trailer.TMDB";
    const string YouTube = "scraper.Trailer.YouTube";
    static int assertions;

    [STAThread]
    static void Main()
    {
        Master.SettingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FixtureProfile");
        Directory.CreateDirectory(Master.SettingsPath);

        var initial = Legacy.Select((name, order) => Module(name, true, order + 7)).ToArray();
        Master.eSettings = new Settings { EmberModules = initial.ToList() };
        var retiredOnly = Load();
        Check(retiredOnly.externalScrapersModules_Trailer_Movie.All(item => !item.ProcessorModule.ScraperEnabled),
            "a profile with only retired providers does not silently enable a replacement");
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == Legacy[0] || a.GetName().Name == Legacy[1]),
            "the legacy package DLLs were skipped before loading");
        var movie = new Database.DBElement(Enums.ContentType.Movie) { Movie = new Movie { Title = "Fixture movie" } };
        var trailers = new List<MediaFile>();
        Check(!retiredOnly.ScrapeTrailer_Movie(ref movie, Enums.ModifierType.MainTrailer, ref trailers, () => false) && trailers.Count == 0,
            "a trailer scrape with only retired settings issues no provider work");

        Master.eSettings = new Settings
        {
            EmberModules = initial.Concat(new[] { Module(TMDb, true, 6), Module(YouTube, false, 3) }).ToList()
        };
        var mixed = Load();
        var active = mixed.externalScrapersModules_Trailer_Movie;
        Check(active.Single(item => item.AssemblyName == TMDb).ProcessorModule.ScraperEnabled &&
              !active.Single(item => item.AssemblyName == YouTube).ProcessorModule.ScraperEnabled,
              "remaining provider preferences still apply");
        Check(active.OrderBy(item => item.ModuleOrder).Select(item => item.AssemblyName).SequenceEqual(new[] { YouTube, TMDb }),
            "remaining relative order is preserved");
        Check(mixed.ScraperWithCapabilityAnyEnabled_Trailer_Movie(Enums.ModifierType.MainTrailer), "remaining provider supplies capability");
        mixed.SaveSettings();
        Settings saved;
        using (var input = File.OpenRead(Path.Combine(Master.SettingsPath, "Settings.xml")))
            saved = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(input);
        Check(saved.EmberModules.Count(item => Legacy.Concat(new[] { TMDb, YouTube }).Contains(item.AssemblyName)) == 5, "settings file includes active and legacy provider records");
        foreach (var row in initial)
        {
            var persisted = saved.EmberModules.Single(item => item.AssemblyName == row.AssemblyName);
            Check(persisted.ModuleEnabled == row.ModuleEnabled && persisted.ModuleOrder == row.ModuleOrder &&
                  persisted.AssemblyFileName == row.AssemblyFileName && persisted.ContentType == row.ContentType,
                  "legacy record survives settings save for rollback");
        }

        Master.eSettings = new Settings();
        var fresh = Load();
        Check(fresh.externalScrapersModules_Trailer_Movie.Single(item => item.AssemblyName == TMDb).ProcessorModule.ScraperEnabled,
            "fresh profiles keep the TMDb default");
        VerifySavedTrailers(movie);
        Console.WriteLine("Passed {0} assertions.", assertions);
    }

    static ModulesManager Load()
    {
        // Each fixture case represents a separate application startup.
        ModulesManager.AssemblyList.Clear();
        var manager = new ModulesManager();
        manager.LoadModules();
        var providers = manager.externalScrapersModules_Trailer_Movie.Select(item => item.AssemblyName).OrderBy(x => x).ToArray();
        Check(providers.SequenceEqual(new[] { TMDb, YouTube }),
            "only TMDb and YouTube register, including with a renamed stale DLL: " + string.Join(", ", providers));
        return manager;
    }

    static Row Module(string name, bool enabled, int order) => new Row
    {
        AssemblyName = name,
        AssemblyFileName = name + ".dll",
        ContentType = Enums.ContentType.Movie,
        ModuleEnabled = enabled,
        ModuleOrder = order
    };

    static void VerifySavedTrailers(Database.DBElement item)
    {
        const string legacyUrl = "https://trailers.apple.com/movies/archived-trailer.mov";
        item.Movie.Trailer = legacyUrl;
        string local = Path.Combine(Master.SettingsPath, "fixture-trailer.mov");
        File.WriteAllText(local, "fixture");
        item.Trailer.LocalFilePath = local;
        var clone = (Database.DBElement)item.CloneDeep();
        Check(clone.Trailer.LocalFilePath == local && File.ReadAllText(local) == "fixture",
            "the saved local trailer reference and file survive");
        var serializer = new XmlSerializer(typeof(Movie));
        using (var stream = new MemoryStream())
        {
            serializer.Serialize(stream, clone.Movie);
            stream.Position = 0;
            Check(((Movie)serializer.Deserialize(stream)).Trailer == legacyUrl, "the original trailer URL survives the NFO round trip");
        }
    }

    static void Check(bool value, string description)
    {
        if (!value) throw new InvalidOperationException(description);
        assertions++;
    }
}
