using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using EmberAPI;

// The database is copied daily and before cleaning, and a copy can replace a damaged, missing or unwanted database.
static class DatabaseBackupFixture
{
    static int checks, failed;
    static string profile, database, backups;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static void Execute(string sql, params object[] values)
    {
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = sql;
            foreach (object value in values) command.Parameters.AddWithValue(null, value);
            command.ExecuteNonQuery();
        }
    }

    static string Movies()
    {
        var titles = new List<string>();
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = "SELECT Title FROM movie ORDER BY Title;";
            using (var reader = command.ExecuteReader()) while (reader.Read()) titles.Add(reader.GetString(0));
        }
        return string.Join(",", titles);
    }

    static void AddMovie(string title)
    {
        Execute("INSERT INTO movie (idSource, MoviePath, Type, Title) VALUES (1,?,0,?);", Path.Combine(profile, "gone", title + ".mkv"), title);
        FillFlags("movie");
    }

    static void FillFlags(string table)
    {
        var flags = new List<string>();
        using (var command = Master.DB.MyVideosDBConn.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(" + table + ");";
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                    if (reader["type"].ToString().ToUpperInvariant().StartsWith("BOOL") || reader["type"].ToString().ToUpperInvariant().StartsWith("INTEGER")) flags.Add(reader["name"].ToString());
        }
        foreach (string flag in flags) Execute("UPDATE " + table + " SET \"" + flag + "\" = 0 WHERE \"" + flag + "\" IS NULL;");
    }

    static string[] Copies(string reason)
    {
        return Directory.Exists(backups) ? Directory.GetFiles(backups, "*_" + reason + ".emm").OrderBy(f => f, StringComparer.Ordinal).ToArray() : new string[0];
    }

    static void Reopen()
    {
        Master.DB.Close_MyVideos();
        Master.DB.Connect_MyVideos();
    }

    static bool Refused(Action action)
    {
        try { action(); return false; }
        catch (DatabaseBackupException) { return true; }
    }

    static void Damage(string file)
    {
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Write))
        {
            byte[] noise = Enumerable.Repeat((byte)0x5A, 4096).ToArray();
            for (long position = 4096; position < stream.Length; position += 8192) { stream.Position = position; stream.Write(noise, 0, noise.Length); }
        }
    }

    static void ClearCopies()
    {
        foreach (string file in Directory.GetFiles(backups)) File.Delete(file);
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        profile = Directory.CreateDirectory("profile").FullName;
        database = Path.Combine(profile, "MyVideos48.emm");
        backups = Path.Combine(profile, "Backups");
        Master.SettingsPath = profile;
        Master.eSettings = new Settings();
        AdvancedSettings.Start();
        try
        {
            Creation();
            Rotation();
            Cleaning();
            Restoring();
            DamagedAndMissing();
        }
        finally { Master.DB.Close_MyVideos(); }
        Console.WriteLine("{0} database backup assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }

    static void Creation()
    {
        Check(Master.DB.Connect_MyVideos(), "new database");
        Check(!Master.DB.NeedsRestore && !Master.DB.IsRestored && Master.DB.BackupProblem == "", "a new database without backups needs nothing");
        Reopen();
        Check(Copies("*").Length == 0, "an empty library is not copied");
        Execute("INSERT INTO moviesource (idSource, strName, strPath, bRecursive, bFoldername, bSingle, strLastScan) VALUES (1,'m',?,1,0,0,'');", Directory.CreateDirectory(Path.Combine(profile, "source")).FullName);
        AddMovie("A");
        Reopen();
        Check(Copies("Daily").Length == 1 && Copies("*").Length == 1, "daily copy on opening");
        Check(Directory.GetFiles(backups).Length == 1, "no temporary files are left");
        AddMovie("B");
        Reopen();
        Check(Copies("*").Length == 1, "one copy a day");
        var list = DatabaseBackup.List(database);
        Check(list.Count == 1 && list[0].Movies == 1 && list[0].TVShows == 0 && list[0].Reason == DatabaseBackup.Reason.Daily, "contents of the copy are listed");
    }

    static void Rotation()
    {
        string copy = Copies("Daily")[0];
        var dates = new List<DateTime>();
        for (int i = 1; i <= 12; i++) dates.Add(DateTime.Today.AddDays(-i));
        for (int month = 1; month <= 5; month++) foreach (int day in new[] { 3, 9, 20 }) dates.Add(new DateTime(DateTime.Today.Year, DateTime.Today.Month, day).AddMonths(-month - 1));
        dates = dates.Distinct().ToList();
        foreach (DateTime date in dates) File.Copy(copy, Path.Combine(backups, "MyVideos48_" + date.ToString("yyyyMMdd") + "-120000_Daily.emm"));
        string foreign = Path.Combine(backups, "my own copy.emm"), otherVersion = Path.Combine(backups, "MyVideos47_20200101-120000_Daily.emm");
        File.Copy(copy, foreign); File.Copy(copy, otherVersion);
        File.Delete(copy);
        Reopen();
        var all = dates.Concat(new[] { DateTime.Today }).OrderByDescending(d => d).ToList();
        var expected = all.Take(7).Concat(all.GroupBy(d => d.ToString("yyyyMM")).Take(3).Select(g => g.Last())).Distinct().Select(d => d.ToString("yyyyMMdd")).OrderBy(d => d);
        var actual = Copies("Daily").Where(f => f != otherVersion).Select(f => Path.GetFileName(f).Substring(11, 8));
        Check(actual.SequenceEqual(expected), "seven days and the start of three months are kept: " + string.Join(",", actual));
        Check(File.Exists(foreign) && File.Exists(otherVersion), "other files are left alone");
        Check(DatabaseBackup.List(database).All(e => e.Path != foreign && e.Path != otherVersion), "other files are not offered");
        ClearCopies();
    }

    static void Cleaning()
    {
        // Nothing can be copied while a file has the name of the folder.
        Directory.Delete(backups);
        File.WriteAllText(backups, "");
        Reopen();
        Check(Master.DB.BackupProblem != "" && Movies() == "A,B", "a failed daily copy is reported and Ember continues");
        File.WriteAllText(Path.Combine(profile, "source", "present.mkv"), "");
        Check(Refused(() => Master.DB.Clean(true, true, true)) && Movies() == "A,B", "nothing is cleaned without a copy");
        Scan();
        Check(Movies().StartsWith("A,B") && events.Contains(Enums.ScannerEventType.DatabaseNotCleaned), "library update reports that nothing was cleaned: " + Movies());
        Execute("DELETE FROM movie WHERE Title NOT IN ('A','B');");
        File.Delete(Path.Combine(profile, "source", "present.mkv"));
        File.WriteAllText(Path.Combine(profile, "source", "note.txt"), "");
        File.Delete(backups);
        Reopen();
        Check(Master.DB.BackupProblem == "" && Copies("Daily").Length == 1, "daily copy is made up for");
        Master.DB.Clean(true, true, true);
        Check(Movies() == "", "missing movies are cleaned");
        Check(Copies("BeforeClean").Length == 1 && DatabaseBackup.List(database).First(e => e.Reason == DatabaseBackup.Reason.BeforeClean).Movies == 2, "the copy holds the cleaned movies");
        Master.DB.Clean(true, true, true);
        Check(Copies("BeforeClean").Length == 1, "cleaning an empty library does not replace copies");
        for (int i = 0; i < 4; i++) { AddMovie("C" + i); Master.DB.Clean(true, true, true); }
        Check(Copies("BeforeClean").Length == 3, "three copies from before cleaning are kept");
    }

    static readonly List<Enums.ScannerEventType> events = new List<Enums.ScannerEventType>();

    static void Scan()
    {
        Master.eSettings.MovieCleanDB = true;
        Master.eSettings.GeneralNotificationAddedMovie = false;
        Master.eSettings.MovieScraperMetaDataScan = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var scanner = new Scanner();
        bool ended = false;
        scanner.ProgressUpdate += value => { events.Add(value.EventType); if (value.EventType == Enums.ScannerEventType.ScannerEnded) ended = true; };
        scanner.Start(new Structures.ScanOrClean { Movies = true }, new List<long>(), "");
        var limit = DateTime.Now.AddSeconds(20);
        while ((!ended || scanner.IsBusy()) && DateTime.Now < limit) { Application.DoEvents(); Thread.Sleep(10); }
        Application.DoEvents();
        Check(ended, "library update ended");
    }

    static void Restoring()
    {
        ClearCopies();
        Execute("DELETE FROM movie;");
        AddMovie("Old");
        Reopen();
        string old = Copies("Daily").Single();
        Execute("DELETE FROM movie;");
        AddMovie("New");
        DatabaseBackup.RequestRestore(old, database);
        Check(Movies() == "New", "the open database does not change");
        Reopen();
        Check(Master.DB.IsRestored && Movies() == "Old", "the chosen copy is used after reopening: " + Movies());
        Check(DatabaseBackup.List(database).Any(e => e.Reason == DatabaseBackup.Reason.BeforeRestore), "the replaced database is kept");
        DatabaseBackup.RequestRestore(Copies("BeforeRestore").Single(), database);
        Reopen();
        Check(Movies() == "New", "restoring can be undone: " + Movies());
        Reopen();
        Check(!Master.DB.IsRestored && Movies() == "New", "a copy is restored only once");

        string damaged = Path.Combine(backups, "MyVideos48_20200101-120000_Daily.emm");
        File.Copy(old, damaged); Damage(damaged);
        Check(Refused(() => DatabaseBackup.RequestRestore(damaged, database)), "a damaged copy is refused");
        Check(Refused(() => DatabaseBackup.RequestRestore(Path.Combine(backups, "absent.emm"), database)), "a missing copy is refused");
        Reopen();
        Check(Movies() == "New" && !Master.DB.IsRestored, "refused copies change nothing");
        File.Delete(damaged);

        // A journal that a crash left behind belongs to the replaced database.
        DatabaseBackup.RequestRestore(old, database);
        Master.DB.Close_MyVideos();
        File.WriteAllText(database + "-journal", "left behind");
        Master.DB.Connect_MyVideos();
        Check(Movies() == "Old" && !File.Exists(database + "-journal"), "a left journal does not reach the restored database");

        // Another program holds the database open.
        AddMovie("Current");
        DatabaseBackup.RequestRestore(old, database);
        Master.DB.Close_MyVideos();
        using (new FileStream(database, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Master.DB.Connect_MyVideos();
        Check(Master.DB.BackupProblem != "" && !Master.DB.IsRestored && Movies() == "Current,Old", "a database in use is kept: " + Movies());
        Reopen();
        Check(Movies() == "Current,Old" && Master.DB.BackupProblem == "", "a failed restore is not repeated");
    }

    static void DamagedAndMissing()
    {
        Execute("BEGIN;"); // one write to the disk instead of thousands
        for (int i = 0; i < 400; i++) AddMovie("Filler " + i.ToString("D3"));
        Execute("COMMIT;");
        ClearCopies();
        Reopen();
        string good = Copies("Daily").Single();
        Master.DB.Close_MyVideos();
        Damage(database);
        Master.DB.Connect_MyVideos();
        Check(Master.DB.NeedsRestore, "damage is noticed on opening");
        Check(Copies("*").SequenceEqual(new[] { good }), "a damaged database is not copied");
        Check(Refused(() => DatabaseBackup.Create(Master.DB.MyVideosDBConn, database, DatabaseBackup.Reason.BeforeClean)) && Directory.GetFiles(backups).Length == 1, "a damaged copy is not kept");
        DatabaseBackup.RequestRestore(good, database);
        Reopen();
        Check(!Master.DB.NeedsRestore && Master.DB.IsRestored && Movies().StartsWith("Current,Filler 000"), "damaged database replaced");

        Master.DB.Close_MyVideos();
        File.WriteAllText(database, "This is not a database at all. " + new string('x', 5000));
        Master.DB.Connect_MyVideos();
        Check(Master.DB.NeedsRestore, "a file that is no database is noticed");
        DatabaseBackup.RequestRestore(good, database);
        Reopen();
        Check(!Master.DB.NeedsRestore && Movies().StartsWith("Current,Filler 000"), "unreadable file replaced");

        Master.DB.Close_MyVideos();
        File.Delete(database);
        Check(Master.DB.Connect_MyVideos() && Master.DB.NeedsRestore, "a missing database is noticed if copies exist");
        DatabaseBackup.RequestRestore(good, database);
        Reopen();
        Check(!Master.DB.NeedsRestore && Movies().StartsWith("Current,Filler 000"), "missing database replaced");
    }
}
