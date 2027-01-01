using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;
using EmberAPI;
using EmberAPI.MediaContainers;
using NLog;
using NLog.Config;
using NLog.Targets;

static class MediaInfoReuse
{
    static int assertions;
    static int scans;
    static int hits;

    sealed class CountingTarget : Target
    {
        protected override void Write(LogEventInfo entry)
        {
            if (entry.FormattedMessage.StartsWith("[MediaInfo] [Success]")) scans++;
            if (entry.FormattedMessage.StartsWith("[MediaInfo] [Reused]")) hits++;
            if (entry.Level >= NLog.LogLevel.Error && entry.Exception != null)
                Console.Error.WriteLine(entry.Exception.GetBaseException().GetType().Name + ": " + entry.Exception.GetBaseException().Message);
        }
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        assertions++;
    }

    static Database.DBElement Episode(string path)
    {
        return new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = path, TVEpisode = new EpisodeDetails() };
    }

    static string Snapshot(Database.DBElement item)
    {
        var streams = item.TVEpisode.FileInfo.StreamDetails;
        return string.Join("|", streams.Video.Select(v => v.Codec + ":" + v.Width + ":" + v.Height + ":" + v.Duration + ":" + v.Language)
            .Concat(streams.Audio.Select(a => a.Codec + ":" + a.Channels + ":" + a.Language))
            .Concat(streams.Subtitle.Select(s => s.Language + ":" + s.Forced)));
    }

    static void Bench(string list)
    {
        var files = File.ReadAllLines(list);
        var serializer = new XmlSerializer(typeof(Fileinfo));
        string[] expected = null;
        for (var pass = 1; pass <= 3; pass++)
        {
            var items = files.Select(Episode).ToArray();
            scans = hits = 0;
            var context = new MediaInfoOperationContext();
            var timer = Stopwatch.StartNew();
            for (var i = 0; i < items.Length; i++) MediaInfo.UpdateTVMediaInfo(ref items[i], context);
            timer.Stop();
            Check(scans + hits == files.Length && context.FailureCount == 0, "The benchmark must resolve every file");
            var actual = items.Select(item =>
            {
                using (var writer = new StringWriter())
                {
                    serializer.Serialize(writer, item.TVEpisode.FileInfo);
                    return writer.ToString();
                }
            }).ToArray();
            if (expected == null) expected = actual;
            else Check(expected.SequenceEqual(actual), "Repeated scans must return identical stream metadata");
            Console.WriteLine("Pass {0}: {1} files, {2} scans, {3} reused, {4:F1} ms", pass, files.Length, scans, hits, timer.Elapsed.TotalMilliseconds);
        }
        using (var digest = SHA256.Create())
            Console.WriteLine("Stream XML SHA-256 " + BitConverter.ToString(digest.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", expected)))).Replace("-", ""));
    }

    static void Regression(string sample)
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        var path = Path.Combine(folder, "episode.mkv");
        File.Copy(sample, path);
        var item = Episode(path);
        var context = new MediaInfoOperationContext();
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        var expected = Snapshot(item);
        Check(context.ScanCount == 1 && expected.Length > 0,
            string.Format("Cold scan must return actual streams (scans {0}, failures {1})", context.ScanCount, context.FailureCount));
        item.TVEpisode.FileInfo.StreamDetails.Video[0].Width = "1";
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 1 && context.ReuseCount == 1 && Snapshot(item) == expected, "Reused scan must return fresh, equivalent stream objects");

        var movie = new Database.DBElement(Enums.ContentType.Movie) { Filename = path, Movie = new Movie() };
        MediaInfo.UpdateMediaInfo(ref movie, context);
        Check(context.ReuseCount == 2 && movie.Movie.FileInfo.StreamDetails.Video.Count > 0, "Movie path must support cached scan data");
        MediaInfo.UpdateMediaInfo(ref movie, context, true);
        Check(context.ScanCount == 2, "Forced refresh must invoke the parser at an otherwise valid hit");

        Master.eSettings.TVLockEpisodeLanguageV = true;
        item.TVEpisode.FileInfo.StreamDetails.Video[0].Language = "eng";
        item.TVEpisode.FileInfo.StreamDetails.Video[0].LongLanguage = "English";
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(item.TVEpisode.FileInfo.StreamDetails.Video[0].LongLanguage == "English", "A reuse must keep the configured language lock");

        var originalWrite = File.GetLastWriteTimeUtc(path);
        using (var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite))
        {
            var first = stream.ReadByte();
            stream.Position = 0;
            stream.WriteByte((byte)first);
        }
        File.SetLastWriteTimeUtc(path, originalWrite);
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 3, "A same-length write with restored modification time must invalidate reuse");

        var replacement = Path.Combine(folder, "replacement.mkv");
        File.Copy(sample, replacement);
        File.SetLastWriteTimeUtc(replacement, originalWrite);
        File.Replace(replacement, path, null);
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 4, "A same-length replacement with matching modification time must invalidate reuse");

        var hidden = Path.Combine(folder, "hidden.mkv");
        var preserved = item.TVEpisode.FileInfo;
        File.Move(path, hidden);
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 4 && ReferenceEquals(item.TVEpisode.FileInfo, preserved), "Missing files must preserve stream data and never reuse an old cache entry");
        File.Move(hidden, path);
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 5, "A file that was missing must be scanned after it returns");

        var pending = new MediaInfoOperationContext(() => true);
        preserved = item.TVEpisode.FileInfo;
        MediaInfo.UpdateTVMediaInfo(ref item, pending);
        Check(pending.ScanCount == 0 && pending.ReuseCount == 0 && ReferenceEquals(item.TVEpisode.FileInfo, preserved),
            "Pre-cancellation must preserve data without scanning or applying a cache hit");

        MediaInfoOperationContext active = null;
        active = new MediaInfoOperationContext(() => active.ScanCount > 0);
        MediaInfo.UpdateTVMediaInfo(ref item, active, true);
        Check(active.ScanCount == 1 && active.FailureCount == 0 && ReferenceEquals(item.TVEpisode.FileInfo, preserved),
            "Cancellation after parser launch must preserve data without counting a failure");
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 6, "A cancelled scan must leave the file retryable");

        MediaInfoOperationContext unstable = null;
        var altered = false;
        unstable = new MediaInfoOperationContext(() =>
        {
            if (!altered && unstable.ScanCount > 0)
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-3));
                altered = true;
            }
            return false;
        });
        preserved = item.TVEpisode.FileInfo;
        MediaInfo.UpdateTVMediaInfo(ref item, unstable, true);
        Check(altered && unstable.FailureCount == 1 && ReferenceEquals(item.TVEpisode.FileInfo, preserved),
            "A file changed during the scan must keep prior streams and reject the new result");

        File.WriteAllText(path, "invalid media");
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 8 && context.FailureCount == 2 && ReferenceEquals(item.TVEpisode.FileInfo, preserved),
            "Failed results must preserve stream data and remain retryable");
        File.Copy(sample, path, true);
        MediaInfo.UpdateTVMediaInfo(ref item, context);
        Check(context.ScanCount == 9 && !ReferenceEquals(item.TVEpisode.FileInfo, preserved), "A valid replacement must recover after failures");
        Console.WriteLine("Passed {0} MediaInfo assertions.", assertions);
    }

    static void CancelSlow(string path)
    {
        var item = Episode(path);
        var preserved = item.TVEpisode.FileInfo;
        MediaInfoOperationContext context = null;
        var activeTimer = new Stopwatch();
        context = new MediaInfoOperationContext(() =>
        {
            if (context.ScanCount == 0) return false;
            activeTimer.Start();
            return activeTimer.ElapsedMilliseconds >= 300;
        });
        MediaInfo.UpdateTVMediaInfo(ref item, context, true);
        Check(context.ScanCount == 1 && context.FailureCount == 0 && activeTimer.ElapsedMilliseconds >= 300 &&
            activeTimer.ElapsedMilliseconds < 3000 && ReferenceEquals(item.TVEpisode.FileInfo, preserved),
            string.Format("An active parser must stop promptly (scans {0}, failures {1}, {2} ms)",
                context.ScanCount, context.FailureCount, activeTimer.ElapsedMilliseconds));
        Console.WriteLine("Cancelled a blocking test parser in {0} ms.", activeTimer.ElapsedMilliseconds);
    }

    [STAThread]
    static void Main(string[] args)
    {
        Check(Environment.Is64BitProcess == args.Contains("--x64"), "requested fixture architecture");
        foreach (var sample in new[] { "2 / 22 / 22=2", "2 / 14 / 14=2", "7 / 6=7", "Object Based / 8 / 6=8", "15 objects / 6=6", "24=24", "6=6", "=" })
            Check(EmberAPI.MediaInfo.FormatAudioChannel(sample.Split('=')[0]) == sample.Split('=')[1], "audio channels of " + sample);
        var channels = typeof(EmberAPI.MediaInfo).GetMethod("GetAudioChannels", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        foreach (var sample in new[] { "17|2|2", "6|2|6", "|6|6", "17||17", "|2 / 20 / 20|2" })
            Check((string)channels.Invoke(null, new object[] { sample.Split('|')[0], sample.Split('|')[1] }) == sample.Split('|')[2], "original and current audio channels " + sample);
        var config = new LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Trace, new CountingTarget(), "EmberAPI.MediaInfo");
        config.AddRule(NLog.LogLevel.Error, NLog.LogLevel.Fatal, new CountingTarget(), "EmberAPI.*");
        LogManager.Configuration = config;
        if (args[0] == "--benchmark") Bench(args[1]);
        else if (args[0] == "--cancel-slow") CancelSlow(args[1]);
        else Regression(args[1]);
    }
}
