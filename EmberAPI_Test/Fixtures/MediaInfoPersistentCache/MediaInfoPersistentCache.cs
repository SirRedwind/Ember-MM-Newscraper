using System;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;
using EmberAPI;
using EmberAPI.MediaContainers;

static class MediaInfoPersistentCache
{
    const string CacheName = "MediaInfoCache-v1.db";
    static int checks;

    sealed class Result
    {
        public int Scans, Reused, Failures;
        public string Digest;
        public double Milliseconds;
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
    }

    static string Digest(Database.DBElement[] items)
    {
        var serializer = new XmlSerializer(typeof(Fileinfo));
        string[] xml = items.Select(item =>
        {
            using (var writer = new StringWriter())
            {
                serializer.Serialize(writer, item.TVEpisode.FileInfo);
                return writer.ToString();
            }
        }).ToArray();
        using (var sha256 = SHA256.Create())
            return BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", xml)))).Replace("-", "");
    }

    static void Child(string profile, string media, string mode)
    {
        Master.SettingsPath = profile;
        MediaInfoOperationContext context = null;
        context = new MediaInfoOperationContext(() => mode == "cancel-force" && context.ScanCount > 0);
        string[] files = mode == "batch" ? Directory.GetFiles(media, "*.mkv").OrderBy(path => path, StringComparer.Ordinal).ToArray() : new[] { media };
        var items = files.Select(path => new Database.DBElement(Enums.ContentType.TVEpisode) { Filename = path, TVEpisode = new EpisodeDetails() }).ToArray();
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < items.Length; i++) MediaInfo.UpdateTVMediaInfo(ref items[i], context, mode == "force" || mode == "cancel-force");
        if (mode == "twice") MediaInfo.UpdateTVMediaInfo(ref items[0], context);
        timer.Stop();
        Console.WriteLine("RESULT|{0}|{1}|{2}|{3}|{4:F1}", context.ScanCount, context.ReuseCount, context.FailureCount, Digest(items), timer.Elapsed.TotalMilliseconds);
    }

    static Result Run(string profile, string media, string mode = "normal")
    {
        string executable = Assembly.GetExecutingAssembly().Location;
        var start = new ProcessStartInfo(executable, string.Format("--child \"{0}\" \"{1}\" {2}", profile, media, mode))
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
        };
        using (var child = Process.Start(start))
        {
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            if (!child.WaitForExit(60000)) { child.Kill(); throw new TimeoutException("MediaInfo fixture child timed out"); }
            if (child.ExitCode != 0) throw new InvalidOperationException("MediaInfo fixture child failed: " + stderr.Result);
            string line = stdout.Result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Single(s => s.StartsWith("RESULT|"));
            string[] values = line.Split('|');
            return new Result { Scans = int.Parse(values[1]), Reused = int.Parse(values[2]), Failures = int.Parse(values[3]), Digest = values[4], Milliseconds = double.Parse(values[5]) };
        }
    }

    static void Expect(Result result, int scans, int reused, string description)
    {
        Check(result.Scans == scans && result.Reused == reused && result.Failures == 0,
            string.Format("{0}: scans={1}, reused={2}, failures={3}", description, result.Scans, result.Reused, result.Failures));
    }

    static SQLiteConnection Open(string profile)
    {
        var settings = new SQLiteConnectionStringBuilder { DataSource = Path.Combine(profile, CacheName), Pooling = false, FailIfMissing = true };
        var connection = new SQLiteConnection(settings.ConnectionString);
        connection.Open();
        return connection;
    }

    static void Exec(string profile, string sql, params object[] values)
    {
        using (var connection = Open(profile))
        using (var command = new SQLiteCommand(sql, connection))
        {
            for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("@p" + i, values[i]);
            command.ExecuteNonQuery();
        }
    }

    static long Count(string profile)
    {
        using (var connection = Open(profile))
        using (var command = new SQLiteCommand("SELECT count(*) FROM entries", connection))
            return Convert.ToInt64(command.ExecuteScalar());
    }

    static void Regression(string sample, bool baseline, bool x64)
    {
        Check(Environment.Is64BitProcess == x64, "requested fixture architecture");
        string root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runs", Guid.NewGuid().ToString("N").Replace('d', 'x'))).FullName;
        string profile = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        string media = Path.Combine(root, "episode.mkv");
        File.Copy(sample, media);
        var first = Run(profile, media);
        Expect(first, 1, 0, "cold process scans");
        var repeat = Run(profile, media);
        Expect(repeat, baseline ? 1 : 0, baseline ? 0 : 1, "separate process reuse");
        Check(first.Digest == repeat.Digest, "serialized stream metadata matches across process restart");
        Console.WriteLine("Cross-process single file: {0} scans, {1} reused; stream digest {2}", repeat.Scans, repeat.Reused, repeat.Digest);
        if (baseline)
        {
            Check(!File.Exists(Path.Combine(profile, CacheName)), "baseline has no persistent cache");
            Console.WriteLine("Baseline passed {0} assertions.", checks);
            return;
        }

        Check(Count(profile) == 1, "successful scan creates a single persistent entry");
        string other = Directory.CreateDirectory(Path.Combine(root, "other-profile")).FullName;
        Expect(Run(other, media), 1, 0, "another profile scans independently");
        Expect(Run(profile, media), 0, 1, "original profile still reuses its entry");
        Expect(Run(profile, media, "force"), 1, 0, "forced refresh ignores persistent hit");
        Expect(Run(profile, media), 0, 1, "successful forced refresh replaces cached output");
        Expect(Run(profile, media, "cancel-force"), 1, 0, "cancelled forced refresh launches parser");
        Check(Count(profile) == 0, "cancelled forced refresh removes stale persistent entry");
        Expect(Run(profile, media), 1, 0, "cancelled scan remains retryable across restart");

        Exec(profile, "UPDATE entries SET saved_utc=@p0", DateTime.UtcNow.AddDays(-31).Ticks);
        Expect(Run(profile, media), 1, 0, "expired persisted output is rescanned");
        Exec(profile, "UPDATE entries SET saved_utc=@p0", DateTime.UtcNow.AddDays(1).Ticks);
        Expect(Run(profile, media), 1, 0, "future-dated cache entry is rejected");

        var originalWrite = File.GetLastWriteTimeUtc(media);
        using (var stream = File.Open(media, FileMode.Open, FileAccess.ReadWrite))
        {
            int firstByte = stream.ReadByte();
            stream.Position = 0;
            stream.WriteByte((byte)firstByte);
        }
        File.SetLastWriteTimeUtc(media, originalWrite);
        Expect(Run(profile, media), 1, 0, "same-size write with restored timestamp invalidates persisted output");
        string replacement = Path.Combine(root, "replacement.mkv");
        File.Copy(sample, replacement);
        File.SetLastWriteTimeUtc(replacement, originalWrite);
        File.Replace(replacement, media, null);
        Expect(Run(profile, media), 1, 0, "same-size replacement invalidates file identity");
        string missing = Path.Combine(root, "hidden.mkv");
        File.Move(media, missing);
        Expect(Run(profile, media), 0, 0, "missing path is never a persistent hit");
        Check(Count(profile) == 0, "missing path removes disk entry");
        File.Move(missing, media);
        Expect(Run(profile, media), 1, 0, "returned file is scanned after missing path");

        Exec(profile, "UPDATE entries SET output='invalid JSON'");
        var recovered = Run(profile, media);
        Expect(recovered, 1, 0, "malformed cached output falls back to a fresh scan in the same request");
        Check(recovered.Digest == first.Digest, "malformed cache recovery returns original stream metadata");
        Expect(Run(profile, media), 0, 1, "recovered entry is reusable");

        var parser = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Bin", "MediaInfo.exe");
        byte[] originalParser = File.ReadAllBytes(parser);
        try
        {
            using (var writer = new FileStream(parser, FileMode.Append, FileAccess.Write)) writer.WriteByte(0);
            var upgraded = Run(profile, media);
            Expect(upgraded, 1, 0, "changed parser content invalidates persistent entry");
            Check(upgraded.Digest == first.Digest, "parser fingerprint change preserves actual stream data");
        }
        finally { File.WriteAllBytes(parser, originalParser); }
        Expect(Run(profile, media), 1, 0, "restored parser must also scan with its own identity");

        File.WriteAllText(Path.Combine(other, CacheName), "invalid SQLite cache");
        Expect(Run(other, media), 1, 0, "corrupt cache falls back to normal scan");
        Check(File.Exists(Path.Combine(other, CacheName + ".invalid")), "corrupt cache preserved outside active store");
        Expect(Run(other, media), 0, 1, "cache is rebuilt after corruption");

        string blocked = Path.Combine(root, "blocked-profile");
        File.WriteAllText(blocked, "regular file instead of profile directory");
        Expect(Run(blocked, media, "twice"), 1, 1, "unwritable cache keeps in-memory reuse and normal scanning");

        Exec(profile, @"WITH RECURSIVE n(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM n WHERE i<4097)
INSERT INTO entries (media_path, parser, stamp, saved_utc, output)
SELECT 'fixture-' || n.i, template.parser, template.stamp, @p0, '{}' FROM n CROSS JOIN (SELECT parser, stamp FROM entries LIMIT 1) AS template;", DateTime.UtcNow.AddDays(-1).Ticks);
        Expect(Run(profile, media, "force"), 1, 0, "cache full refresh still scans");
        Check(Count(profile) == 4096, "persistent cache evicts entries beyond bounded capacity");
        Expect(Run(profile, media), 0, 1, "newest successful entry survives cache pruning");

        string batchProfile = Directory.CreateDirectory(Path.Combine(root, "batch-profile")).FullName;
        string batchMedia = Directory.CreateDirectory(Path.Combine(root, "batch-media")).FullName;
        for (int i = 0; i < 73; i++) File.Copy(sample, Path.Combine(batchMedia, "episode-" + i + ".mkv"));
        var batchCold = Run(batchProfile, batchMedia, "batch");
        Expect(batchCold, 73, 0, "73 cold files scanned");
        var batchWarm = Run(batchProfile, batchMedia, "batch");
        Expect(batchWarm, 0, 73, "73 files reused following a complete process restart");
        Check(batchCold.Digest == batchWarm.Digest, "all 73 serialized stream records match across restart");
        Console.WriteLine("73-file local fixture: cold {0:F1} ms; restarted cache {1:F1} ms; {2} parser launches avoided; digest {3}.", batchCold.Milliseconds, batchWarm.Milliseconds, batchWarm.Reused, batchWarm.Digest);
        Console.WriteLine("Passed {0} persistent MediaInfo assertions.", checks);
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args[0] == "--child") Child(args[1], args[2], args[3]);
        else Regression(args[1], args[0] == "--baseline", args.Contains("--x64"));
    }
}
