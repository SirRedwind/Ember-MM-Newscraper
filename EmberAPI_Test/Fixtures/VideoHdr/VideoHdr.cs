using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Xml.Linq;
using EmberAPI;
using EmberAPI.MediaContainers;
using Fileinfo = EmberAPI.MediaContainers.Fileinfo;

// The HDR type of a video: read by MediaInfo, kept in the database and the NFO, shown as a badge and in the editor.
static class VideoHdr
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string MakeVideo(string name, string transfer)
    {
        string file = Path.GetFullPath(name + ".mkv");
        var info = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Bin\ffmpeg.exe"),
            "-loglevel error -y -f lavfi -i testsrc=size=320x240:duration=1 -vf setparams=color_trc=" + transfer + ":color_primaries=bt2020:colorspace=bt2020nc -c:v mpeg4 \"" + file + "\"")
            { UseShellExecute = false, CreateNoWindow = true };
        using (var process = Process.Start(info)) process.WaitForExit();
        return file;
    }

    static Fileinfo Info(string type)
    {
        var info = new Fileinfo();
        info.StreamDetails.Video.Add(new Video { Width = "3840", Height = "2160", Codec = "hevc", Scantype = "Progressive", HdrType = type });
        return info;
    }

    static T Find<T>(Control parent, string name) where T : Control { return (T)parent.Controls.Find(name, true).Single(); }

    [STAThread]
    static int Main(string[] args)
    {
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings { MovieUseFrodo = true, MovieNFOFrodo = true, TVUseFrodo = true, TVEpisodeNFOFrodo = true };
        AdvancedSettings.Start();

        // texts of MediaInfo: HDR_Format, HDR_Format_Compatibility, transfer_characteristics
        foreach (var row in new[]
        {
            new[] { "Dolby Vision / SMPTE ST 2086", "Blu-ray / HDR10", "PQ", "dolbyvision" },
            new[] { "Dolby Vision", "", "", "dolbyvision" },
            new[] { "Dolby Vision", "SDR", "BT.709", "dolbyvision" },
            new[] { "Dolby Vision / SMPTE ST 2094 App 4", "HDR10 / HDR10+ Profile B", "PQ", "dolbyvision" },
            new[] { "SMPTE ST 2094 App 4", "HDR10+ Profile A", "PQ", "hdr10plus" },
            new[] { "SMPTE ST 2094 App 4 / SMPTE ST 2086", "HDR10+ Profile B / HDR10", "PQ", "hdr10plus" },
            new[] { "SMPTE ST 2086", "HDR10", "PQ", "hdr10" },
            new[] { "", "", "PQ", "hdr10" },
            new[] { "", "", "HLG", "hlg" },
            new[] { "SMPTE ST 2086", "", "HLG", "hlg" },
            new[] { "", "", "BT.709", "" },
            new[] { "", "", "BT.2020 (10-bit)", "" },
            new string[] { null, null, null, "" }
        }) Check(MediaInfo.GetHdrType(row[0], row[1], row[2]) == row[3], string.Join(" | ", row) + ": " + MediaInfo.GetHdrType(row[0], row[1], row[2]));

        // real files through MediaInfo.exe
        foreach (var pair in new Dictionary<string, string> { { "smpte2084", "hdr10" }, { "arib-std-b67", "hlg" }, { "bt709", "" } })
        {
            var item = new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = MakeVideo("video-" + pair.Key, pair.Key), TVEpisode = new EpisodeDetails() };
            MediaInfo.UpdateTVMediaInfo(ref item, new MediaInfoOperationContext());
            string found = string.Join(",", item.TVEpisode.FileInfo.StreamDetails.Video.Select(v => v.HdrType));
            Check(item.TVEpisode.FileInfo.StreamDetails.Video.Count == 1 && found == pair.Value, "scan of " + pair.Key + ": " + found);
        }

        Check(Master.DB.Connect_MyVideos(), "isolated database opened");
        try
        {
            string film = Path.Combine(Directory.CreateDirectory("Film").FullName, "Film.mkv"), show = Directory.CreateDirectory("Show").FullName;
            File.WriteAllText(film, "video");
            File.WriteAllText(Path.Combine(show, "Show S01E01.mkv"), "video");
            foreach (string type in new[] { "hdr10plus", "" })
            {
                var movie = new Database.DBElement(Enums.ContentType.Movie) { Filename = film, IsSingle = true, Movie = new Movie { Title = "Film", FileInfo = Info(type) } };
                movie = Master.DB.Save_Movie(movie, false, true, false, false, false);
                Check(Master.DB.Load_Movie(movie.ID).Movie.FileInfo.StreamDetails.Video[0].HdrType == type, "movie in the database: " + type);
                var tag = XElement.Load(movie.NfoPath).Descendants("video").Single().Element("hdrtype");
                Check(type == "" ? tag == null : (string)tag == type, "movie NFO: " + type);
                Check(NFO.LoadFromNFO_Movie(movie.NfoPath, true).FileInfo.StreamDetails.Video[0].HdrType == type, "movie read from the NFO: " + type);
                Execute("DELETE FROM movie");
            }
            var element = new Database.DBElement(Enums.ContentType.TVShow) { ShowPath = show, TVShow = new TVShow { Title = "Show" } };
            Master.DB.Save_TVShow(ref element, false, false, false, false);
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = Path.Combine(show, "Show S01E01.mkv"), ShowID = element.ID, ShowPath = show, TVEpisode = new EpisodeDetails { Season = 1, Episode = 1, Title = "One", FileInfo = Info("dolbyvision") } };
            Master.DB.Save_TVEpisode(episode, false, true, false, false, false, false);
            Check(Master.DB.Load_TVEpisode(episode.ID, false).TVEpisode.FileInfo.StreamDetails.Video[0].HdrType == "dolbyvision", "episode in the database");
            Check(File.ReadAllText(episode.NfoPath).Contains("<hdrtype>dolbyvision</hdrtype>"), "episode NFO");
        }
        finally { Master.DB.Close_MyVideos(); }

        Check(NFO.FIToString(Info("hdr10plus"), false).Contains("- HDR: HDR10+") && !NFO.FIToString(Info(""), false).Contains("HDR"), "meta data text");

        APIXML.CacheAllXml();
        foreach (string type in MediaInfo.HdrTypes.Keys)
            Check(APIXML.GetAVImages(Info(type), "", false, "")[20] != null, "badge of " + type);
        Check(APIXML.GetAVImages(Info(""), "", false, "")[20] == null && APIXML.GetAVImages(Info("later"), "", false, "")[20] == null, "no badge without a known type");

        Application.EnableVisualStyles();
        var program = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        using (var window = (Form)Activator.CreateInstance(program.GetType("Ember_Media_Manager.frmMain", true)))
        using (var host = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ClientSize = new Size(900, 320), BackColor = Color.SlateGray })
        using (var picture = new Bitmap(900, 320))
        {
            var icons = Find<Panel>(window, "pnlInfoIcons");
            host.Controls.Add(icons);
            host.Show();
            var badge = Find<PictureBox>(icons, "pbVideoHdr");
            var set = window.GetType().GetMethod("InfoScreen_SetAVImages", Members);
            int plain = 0, row = 0;
            foreach (string type in new[] { "", "hdr10", "dolbyvision" })
            {
                set.Invoke(window, new object[] { APIXML.GetAVImages(Info(type), "", false, "bluray") });
                host.PerformLayout(); Application.DoEvents();
                if (type == "") plain = icons.PreferredSize.Width;
                Check(badge.Visible == (type != "") && icons.PreferredSize.Width == plain + (type == "" ? 0 : 80), "width of the icons with '" + type + "': " + icons.PreferredSize.Width + " instead of " + plain);
                Check(type == "" || badge.Left == Find<PictureBox>(icons, "pbVideoResolution").Right && badge.Right == Find<PictureBox>(icons, "pbAudioCodec").Left, "the badge is between resolution and audio");
                host.DrawToBitmap(picture, new Rectangle(0, 0, 900, 320));
                using (var strip = picture.Clone(new Rectangle(0, 0, 900, 100), picture.PixelFormat)) strip.Save(Path.ChangeExtension(args[1], ++row + ".png"));
            }
        }

        // the editor keeps the value, also one it does not know
        foreach (string type in new[] { "", "hlg", "later" })
            using (var editor = (Form)Activator.CreateInstance(program.GetType("Ember_Media_Manager.dlgFIStreamEditor", true)))
            {
                editor.StartPosition = FormStartPosition.Manual; editor.Location = new Point(-5000, -5000);
                editor.Shown += (sender, e) =>
                {
                    editor.Location = new Point(-5000, -5000);
                    using (var picture = new Bitmap(editor.Width, editor.Height)) { editor.DrawToBitmap(picture, new Rectangle(Point.Empty, editor.Size)); picture.Save(Path.ChangeExtension(args[1], "editor.png")); }
                    editor.DialogResult = DialogResult.OK;
                };
                var result = (Video)editor.GetType().GetMethod("ShowDialog", new[] { typeof(string), typeof(Fileinfo), typeof(int) }).Invoke(editor, new object[] { Master.eLang.GetString(595, "Video Streams"), Info(type), 0 });
                Check(result != null && result.HdrType == type, "editor returns " + (result == null ? "nothing" : result.HdrType) + " for " + type);
            }

        Console.WriteLine("{0} HDR assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }

    static void Execute(string sql)
    {
        using (var command = Master.DB.MyVideosDBConn.CreateCommand()) { command.CommandText = sql; command.ExecuteNonQuery(); }
    }
}
