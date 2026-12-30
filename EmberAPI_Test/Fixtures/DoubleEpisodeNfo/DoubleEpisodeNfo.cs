using System;
using System.IO;
using System.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;

// A file with two episodes whose NFO does not know the second one, for example after "S01E18 E19" was renamed to "S01E18-E19".
static class DoubleEpisodeNfo
{
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string Block(int number) { return "<episodedetails><title>Part " + number + "</title><season>1</season><episode>" + number + "</episode></episodedetails>"; }

    static Database.DBElement Show(string name)
    {
        string folder = Directory.CreateDirectory(Path.Combine("media", name)).FullName;
        var show = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = folder, TVShow = new TVShow { Title = name } };
        return Master.DB.Save_TVShow(ref show, false, false, false, false);
    }

    static Database.DBElement Element(Database.DBElement show, string file, EpisodeDetails details)
    {
        string path = Path.Combine(show.ShowPath, file + ".mkv");
        if (!File.Exists(path)) File.WriteAllText(path, "video");
        return new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = path, ShowID = show.ID, ShowPath = show.ShowPath, TVShow = show.TVShow, TVEpisode = details };
    }

    static string List(long file)
    {
        return string.Join(" | ", Master.DB.LoadAll_TVEpisodes_ByFileId(file, false).OrderBy(e => e.TVEpisode.Episode).Select(e => e.TVEpisode.Season + "x" + e.TVEpisode.Episode + " " + e.TVEpisode.Title));
    }

    static string Scan(string name, string nfo)
    {
        var show = Show(name);
        File.WriteAllText(Path.Combine(show.ShowPath, name + " S01E18-E19 Story.nfo"), nfo);
        var found = new Scanner().Load_TVEpisode(Element(show, name + " S01E18-E19 Story", new EpisodeDetails()), true, false, false);
        return List(found.Episodes.First().FilenameID);
    }

    static int Main()
    {
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { TVUseFrodo = true, TVEpisodeNFOFrodo = true };
        Master.eSettings.SetDefaultsForLists(Enums.DefaultType.All, true);
        AdvancedSettings.Start();
        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            string list = Scan("Both", Block(18) + Block(19));
            Check(list == "1x18 Part 18 | 1x19 Part 19", "an NFO with both: " + list);
            list = Scan("First", Block(18));
            Check(list.StartsWith("1x18 Part 18 | 1x19 ") && !list.EndsWith("Part 18"), "an NFO with the first one only: " + list);
            list = Scan("Other", Block(7));
            Check(list.StartsWith("1x7 Part 7 | 1x19 ") || list.StartsWith("1x18 "), "an NFO with another number is not used twice: " + list);

            // names that bobrap reported
            foreach (string name in new[] { "Buck Rogers in the 25th Century - S01E01E02 - Awakening (Bluray-1080p x265 - EAC3 2.0)", "Buck Rogers in the 25th Century - S01E03E04 - Planet of the Slave Girls (Bluray-1080p x265 - EAC3 2.0)" })
            {
                int number = name.Contains("E01E02") ? 1 : 3;
                var buck = Show("Buck " + number);
                File.WriteAllText(Path.Combine(buck.ShowPath, name + ".nfo"), Block(number) + Block(number + 1));
                list = List(new Scanner().Load_TVEpisode(Element(buck, name, new EpisodeDetails()), true, false, false).Episodes.First().FilenameID);
                Check(list == string.Format("1x{0} Part {0} | 1x{1} Part {1}", number, number + 1), "both numbers are read from the name: " + list);
            }

            // a library where both already have the same number and the NFO was written with it
            var show = Show("Twice");
            string file = "Twice S01E18-E19 Story";
            var one = Master.DB.Save_TVEpisode(Element(show, file, new EpisodeDetails { Season = 1, Episode = 18, Title = "Part 18" }), false, false, false, false, false, false);
            Master.DB.Save_TVEpisode(Element(show, file, new EpisodeDetails { Season = 1, Episode = 18, Title = "Part 18" }), false, false, false, false, false, false);
            Check(List(one.FilenameID) == "1x18 Part 18 | 1x18 Part 18", "prepared: " + List(one.FilenameID));
            File.WriteAllText(Path.Combine(show.ShowPath, file + ".nfo"), Block(18) + "\r\n" + Block(18));
            new Scanner().Load_TVEpisode(Master.DB.Load_TVEpisode(one.ID, true), false, false, false);
            list = List(one.FilenameID);
            Check(list.StartsWith("1x18 Part 18 | 1x19 ") && !list.EndsWith("Part 18"), "Reload repairs them: " + list);
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} double episode assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
