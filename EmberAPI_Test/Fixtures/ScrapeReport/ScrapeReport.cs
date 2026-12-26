using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using EmberAPI;
using MediaContainers = EmberAPI.MediaContainers;
using NLog;
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;

// Nothing a scrape skips or fails may stay silent: every reason ends up in the text the user sees.
static class ScrapeReportFixture
{
    static int checks, failed;
    static readonly Assembly app = Assembly.LoadFrom(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Ember Media Manager.exe"));
    static readonly Type reportType = app.GetTypes().Single(t => t.Name == "ScrapeReport"), collector = app.GetTypes().Single(t => t.Name == "ErrorCollector");

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static dynamic New(Enums.ContentType content, Enums.ScrapeType type) { return Activator.CreateInstance(reportType, content, type); }

    [STAThread]
    static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => null;
        var texts = new System.Collections.Generic.HashSet<string>();

        // nothing to do: each reason has its own text
        foreach (var content in new[] { Enums.ContentType.Movie, Enums.ContentType.MovieSet, Enums.ContentType.TVEpisode, Enums.ContentType.TVSeason, Enums.ContentType.TVShow })
        {
            var one = New(content, Enums.ScrapeType.SelectedAuto); one.Requested = 1; one.Locked.Add("Locked One");
            string text = one.GetNothingToDoText();
            Check(text.Contains("Locked One") && text.Contains("is locked") && text.Contains("Unlock"), content + " one locked: " + text);
            var many = New(content, Enums.ScrapeType.AllAuto); many.Requested = 4045; for (int i = 0; i < 4045; i++) many.Locked.Add("Title " + i);
            text = many.GetNothingToDoText();
            Check(text.Contains((4045).ToString("N0")) && text.Contains("are locked") && text.Length < 400, content + " all locked: " + text);
            texts.Add(text);
        }
        Check(texts.Count == 5, "each kind of item has its own name");

        texts.Clear();
        foreach (Enums.ScrapeType type in Enum.GetValues(typeof(Enums.ScrapeType)))
        {
            var none = New(Enums.ContentType.Movie, type); string text = none.GetNothingToDoText();
            Check(text.StartsWith("Nothing was scraped."), type + " without items: " + text); texts.Add(text);
            var off = New(Enums.ContentType.Movie, type); off.Requested = 3; text = off.GetNothingToDoText();
            Check(text.Contains(type.ToString().StartsWith("Missing") ? "Nothing is missing" : "turned off in the settings"), type + " with nothing enabled: " + text);
        }
        Check(texts.Count == 5, "new, marked, filter, selected and all have their own text: " + texts.Count);

        // a good scrape needs no message, only the status line
        var good = New(Enums.ContentType.Movie, Enums.ScrapeType.SelectedAuto); good.Requested = good.Total = 13;
        for (int i = 0; i < 13; i++) { good.BeginItem("Movie " + i); good.ItemSaved(); }
        Check(good.GetProblemText() == "", "no message after a good scrape"); Check(good.GetStatusText() == "13 of 13 movies scraped.", "status: " + good.GetStatusText());

        // every outcome except success is explained with the names
        foreach (var type in new[] { Enums.ScrapeType.AllAuto, Enums.ScrapeType.AllAsk, Enums.ScrapeType.AllSkip, Enums.ScrapeType.SingleScrape })
        {
            var reasons = new System.Collections.Generic.HashSet<string>();
            foreach (Outcome outcome in Enum.GetValues(typeof(Outcome)))
            {
                if (outcome == Outcome.Success) continue;
                var bad = New(Enums.ContentType.TVShow, type); bad.Total = 1; bad.BeginItem("A & B Show"); bad.Fail(outcome);
                string text = bad.GetProblemText();
                Check(bad.HasFailures && text.Contains("A & B Show") && !text.Contains(outcome.ToString()), type + " " + outcome + ": " + text);
                reasons.Add(text);
            }
            Check(reasons.Count == 5, type + ": five reasons, five texts");
        }

        // mixed: failed, no images, locked
        var mixed = New(Enums.ContentType.Movie, Enums.ScrapeType.AllAuto); mixed.Total = 30; mixed.Requested = 34;
        for (int i = 0; i < 30; i++) { mixed.BeginItem("M" + i.ToString("00")); if (i < 12) mixed.Fail(Outcome.NoResult); else { if (i < 14) mixed.Fail("No images were found"); mixed.ItemSaved(); } }
        for (int i = 0; i < 4; i++) mixed.Locked.Add("L" + i);
        string summary = mixed.GetProblemText();
        Check(mixed.Finished == 16, "an item with a problem is not counted as scraped: " + mixed.Finished);
        Check(summary.StartsWith("16 of 30 movies scraped."), "summary begins with the count: " + summary);
        Check(summary.Contains("M07") && !summary.Contains("M08") && summary.Contains("... and 4 more"), "long lists are shortened");
        Check(summary.Contains("M12") && summary.Contains("M13") && !summary.Contains("M14"), "the other reason has its own list");
        Check(summary.Contains("4 movies were skipped, because they are locked.") && summary.Contains("L3"), "locked ones are listed");
        mixed.CancelledByUser = true;
        Check(mixed.GetStatusText().StartsWith("Stopped.") && !mixed.GetProblemText().Contains("skipped"), "after Cancel the locked ones are not mentioned");
        var locked = New(Enums.ContentType.Movie, Enums.ScrapeType.AllAuto); locked.Total = 13; for (int i = 0; i < 13; i++) { locked.BeginItem("x"); locked.ItemSaved(); } for (int i = 0; i < 4032; i++) locked.Locked.Add("L" + i);
        summary = locked.GetProblemText();
        Check(summary.Contains((4032).ToString("N0") + " movies were skipped") && !summary.Contains("L0"), "many locked ones are only counted: " + summary);

        // images
        var images = new MediaContainers.SearchResultsContainer(); var isEmpty = reportType.GetMethod("HasNoImages");
        Check((bool)isEmpty.Invoke(null, new object[] { images }), "no images");
        foreach (var list in images.GetType().GetProperties().Where(p => p.PropertyType == typeof(System.Collections.Generic.List<MediaContainers.Image>)))
        {
            var filled = new MediaContainers.SearchResultsContainer(); ((System.Collections.Generic.List<MediaContainers.Image>)list.GetValue(filled)).Add(new MediaContainers.Image());
            Check(!(bool)isEmpty.Invoke(null, new object[] { filled }), "images in " + list.Name);
        }

        // errors that are only logged are collected
        int changed = 0; collector.GetEvent("Changed").AddEventHandler(null, Delegate.CreateDelegate(collector.GetEvent("Changed").EventHandlerType, new Action(() => Interlocked.Increment(ref changed)).Target, new Action(() => Interlocked.Increment(ref changed)).Method));
        var early = LogManager.GetLogger("early"); collector.GetMethod("Start").Invoke(null, null); collector.GetMethod("Start").Invoke(null, null);
        Func<dynamic> all = () => collector.GetMethod("GetAll").Invoke(null, null);
        early.Warn("a warning"); early.Info("info"); Check(all().Count == 0, "only errors are collected");
        early.Error("No connection to Host!"); early.Error(new InvalidOperationException("The disk is full"), "SaveMovie"); early.Error(new AggregateException(new TimeoutException("Too slow")), "Loading failed: x");
        LogManager.GetLogger("LanguageString").Error("missing translation");
        Check(all().Count == 3 && changed == 3, "three errors, translations ignored: " + all().Count + "/" + changed);
        Check(all()[0].Message == "No connection to Host!" && all()[1].Message == "The disk is full" && all()[2].Message == "Loading failed: x | Too slow", "readable text: " + all()[1].Message + " / " + all()[2].Message);
        Check(all()[1].Details.Contains("InvalidOperationException") && all()[1].Details.Contains("SaveMovie"), "details");
        var threads = Enumerable.Range(0, 8).Select(n => new Thread(() => { for (int i = 0; i < 200; i++) early.Error("Error " + i); })).ToList(); threads.ForEach(t => t.Start()); threads.ForEach(t => t.Join());
        Check(all().Count == 500, "the list is limited: " + all().Count);
        using (var window = (System.Windows.Forms.Form)Activator.CreateInstance(app.GetTypes().Single(t => t.Name == "dlgErrorViewer"))) Check(window.Controls.Count == 1, "the window opens");
        collector.GetMethod("Clear").Invoke(null, null); Check(all().Count == 0, "the list can be cleared");

        // files that could not be saved are reported with the item, other errors are not
        var api = LogManager.GetLogger("EmberAPI.NFO");
        var saving = New(Enums.ContentType.Movie, Enums.ScrapeType.AllAuto); saving.Total = 3; saving.Requested = 3;
        saving.BeginItem("Good"); LogManager.GetLogger("EmberAPI.HTTP").Error("DownloadImage"); LogManager.GetLogger("Other").Error("SaveSomething"); saving.ItemSaved();
        saving.BeginItem("Bad"); api.Error(new UnauthorizedAccessException("denied"), "SaveToNFO_Movie"); api.Error(new UnauthorizedAccessException("denied"), "SaveToFile"); saving.ItemSaved();
        saving.BeginItem("Good again"); saving.ItemSaved();
        summary = saving.GetProblemText();
        Check(saving.Finished == 2 && summary.StartsWith("2 of 3 movies scraped."), "a file that was not saved is counted: " + summary);
        Check(summary.Contains("could not be saved") && summary.Contains("    Bad") && !summary.Contains("    Good"), "only the affected item is named: " + summary);

        Console.WriteLine((failed == 0 ? "Passed " : "FAILED ") + checks + " checks");
        return failed == 0 ? 0 : 1;
    }
}
