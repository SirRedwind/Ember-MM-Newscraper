using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using EmberAPI;
using EmberAPI.MediaContainers;
using Newtonsoft.Json.Linq;

// Every language in the list has a code, from the editor, from MediaInfo and for streams saved without one.
static class LanguageCodes
{
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string FromMediaInfo(string code)
    {
        var values = new object[] { "", "", JObject.FromObject(new Dictionary<string, string> { { "Language", code } }) };
        typeof(MediaInfo).GetMethod("SetJSONLanguage", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, values);
        return values[0] + "/" + values[1];
    }

    static void Execute(string sql)
    {
        using (var command = new SQLiteCommand(sql, Master.DB.MyVideosDBConn)) command.ExecuteNonQuery();
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings();
        AdvancedSettings.Start();

        var languages = Localization.Languages;
        var without = languages.Get_Languages_List().Where(name => string.IsNullOrEmpty(languages.Get_Alpha3_T_By_Name(name))).ToList();
        Check(without.Count == 0, without.Count + " languages in the list have no code");
        foreach (var pair in new Dictionary<string, string> { { "English", "eng" }, { "Spanish", "spa" }, { "Portuguese", "por" }, { "Dutch", "nld" }, { "French", "fra" }, { "German", "deu" } })
            Check(languages.Get_Alpha3_T_By_Name(pair.Key) == pair.Value, pair.Key + " gives " + pair.Value);
        Check(languages.Get_Alpha2_By_Alpha3("eng") == "en", "eng finds the English flag");
        Check(languages.Get_Alpha3_T_By_Name("No Such Language") == null && languages.Get_Alpha3_T_By_Alpha2("") == null, "unknown names stay without a code");
        Check(FromMediaInfo("en") == "eng/English", "MediaInfo en: " + FromMediaInfo("en"));
        Check(FromMediaInfo("nl") == "nld/Dutch", "MediaInfo nl: " + FromMediaInfo("nl"));
        Check(FromMediaInfo("eng") == "eng/English", "MediaInfo eng: " + FromMediaInfo("eng"));

        // codes with a region or a script
        foreach (var pair in new Dictionary<string, string> { { "en-US", "eng/English" }, { "pt-BR", "por/Portuguese" }, { "es-419", "spa/" }, { "zh-Hans", "zho/Chinese" }, { "fil-PH", "fil/Filipino" }, { "EN", "eng/English" } })
            Check(FromMediaInfo(pair.Key).StartsWith(pair.Value), "MediaInfo " + pair.Key + ": " + FromMediaInfo(pair.Key));
        Check(FromMediaInfo("").Trim('/') == "", "no code stays empty: " + FromMediaInfo(""));

        string folder = Directory.CreateDirectory("Show").FullName, file = Path.Combine(folder, "Video.mkv");
        File.WriteAllText(file, "video");
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = "Show" } };
            Master.DB.Save_TVShow(ref show, false, false, false, false);
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = file, ShowID = show.ID, ShowPath = folder, TVEpisode = new EpisodeDetails { Season = 1, Episode = 1, Title = "Title" } };
            var streams = episode.TVEpisode.FileInfo.StreamDetails;
            streams.Audio.Add(new Audio { Language = "eng", LongLanguage = "English" });
            streams.Audio.Add(new Audio { Language = "dut", LongLanguage = "Dutch" });
            streams.Audio.Add(new Audio());
            Master.DB.Save_TVEpisode(episode, false, false, false, false, false, false);
            Execute("UPDATE TVAStreams SET Audio_Language=NULL WHERE Audio_LongLanguage='English'");
            var loaded = Master.DB.Load_TVEpisode(episode.ID, true).TVEpisode.FileInfo.StreamDetails.Audio;
            Check(string.Join(",", loaded.Select(a => a.Language)) == "eng,dut,", "stored streams load as " + string.Join(",", loaded.Select(a => a.Language)));
        }
        finally { Master.DB.Close_MyVideos(); }

        Console.WriteLine("{0} language code assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
