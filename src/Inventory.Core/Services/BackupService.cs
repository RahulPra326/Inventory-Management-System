using System.Globalization;
using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.Data.Sqlite;

namespace Inventory.Core.Services;

/// <param name="Path">Today's backup file, or null when none could be made.</param>
/// <param name="Problem">What to tell the user when the backup failed or did not go to the chosen folder; null when all is well.</param>
public record DailyBackupResult(string? Path, string? Problem);

/// <summary>What is in a backup file, shown before it is restored.</summary>
public record BackupInfo(string Path, DateTime MadeAt, int SchemaVersion, IReadOnlyList<string> Businesses, DateTime? LatestBill);

/// <summary>Daily backups to a chosen folder, and restoring a backup.</summary>
public class BackupService
{
    private readonly Database _db;
    public BackupService(Database db) => _db = db;

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or SqliteException or NotSupportedException or System.Security.SecurityException;

    // ---- daily backups ----

    /// <summary>Why backups cannot be kept in this folder, or null when they can. Writes a small file and removes it again.</summary>
    public static string? FolderProblem(string folder)
    {
        try
        {
            // The folder is not created: a missing one means a USB drive or cloud folder that is not there now.
            if (!Directory.Exists(folder)) return "The folder was not found.";
            var test = Path.Combine(folder, $"write-test-{Guid.NewGuid():N}.tmp");
            using (var f = new FileStream(test, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose)) f.WriteByte(1);
            return null;
        }
        catch (Exception ex) when (IsFileError(ex)) { return $"The app cannot save files there. ({ex.Message})"; }
    }

    /// <summary>Makes today's backup in the chosen folder, or in the default one when that is not possible. Never throws for a file problem.</summary>
    public DailyBackupResult TakeDaily(DateTime today, string? chosenFolder, int keep = 10)
    {
        string? problem = null;
        if (!string.IsNullOrWhiteSpace(chosenFolder))
        {
            problem = FolderProblem(chosenFolder);
            if (problem == null)
                try
                {
                    _db.DailyBackup(today, keep, chosenFolder);
                    return new(Database.DailyPath(chosenFolder, today), null);
                }
                catch (Exception ex) when (IsFileError(ex)) { problem = ex.Message; }
        }
        try
        {
            _db.DailyBackup(today, keep);
            var path = Database.DailyPath(_db.BackupFolder, today);
            return new(path, problem == null ? null
                : $"Today's backup could not be saved in {chosenFolder}. {problem} It was saved in {_db.BackupFolder} instead.");
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return new(null, problem == null ? $"Today's backup could not be made. {ex.Message}"
                : $"Today's backup could not be made. {chosenFolder}: {problem} {_db.BackupFolder}: {ex.Message}");
        }
    }

    // ---- restore ----

    /// <summary>Checks a backup file and says what is in it. Works on a copy; neither the file nor the live data is touched.</summary>
    public BackupInfo Inspect(string file)
    {
        var copy = CopyForCheck(file);
        try { return Check(copy, file); }
        finally { DeleteDatabase(copy); }
    }

    /// <summary>
    /// Replaces all data on this computer with a backup. The current data is first saved and checked as before-restore-….db in the
    /// default backups folder; its path is returned. If anything goes wrong the original data stays or is put back.
    /// </summary>
    public string Restore(string file, int ownerUserId, string password)
    {
        if (!new AuthService(_db).IsOwnerPassword(ownerUserId, password)) throw new InvalidOperationException("The password is not right.");
        var copy = CopyForCheck(file);
        try
        {
            Check(copy, file);
            // Bring an older backup up to date before it replaces anything, so a failed upgrade cannot harm the live data.
            var staged = new Database(copy);
            staged.EnsureCreated();
            UseWriteAheadLog(copy);
            SqliteConnection.ClearAllPools();

            string safety = "";
            _db.RunExclusively(() =>
            {
                safety = SaveCurrentData();
                Swap(copy);
            });
            return safety;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            throw new InvalidOperationException($"The backup could not be restored. Your data was not changed. ({ex.Message})", ex);
        }
        finally { DeleteDatabase(copy); }
    }

    private string CopyForCheck(string file)
    {
        if (!File.Exists(file)) throw new InvalidOperationException("The backup file was not found.");
        if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(_db.FilePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This is the data file the app is using now. Choose a backup file instead.");
        // Next to the data file, so that putting it in place later is a rename on the same disk.
        var copy = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_db.FilePath))!, $"restore-check-{Guid.NewGuid():N}.db");
        try
        {
            var head = new byte[16];
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                if (f.ReadAtLeast(head, 16, throwOnEndOfStream: false) < 16 || !head.AsSpan().SequenceEqual("SQLite format 3\0"u8))
                    throw new InvalidOperationException("This file is not a backup of this app.");
            File.Copy(file, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            // A data file copied by hand can have its latest entries in a file next to it.
            if (File.Exists(file + "-wal"))
            {
                File.Copy(file + "-wal", copy + "-wal");
                File.SetAttributes(copy + "-wal", FileAttributes.Normal);
            }
            return copy;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            DeleteDatabase(copy);
            throw new InvalidOperationException($"The backup file could not be read. ({ex.Message})", ex);
        }
    }

    private static BackupInfo Check(string copy, string original)
    {
        const string damaged = "This backup file is damaged and cannot be restored. Choose another backup.";
        const string foreign = "This file is not a backup of this app.";
        try
        {
            using var conn = OpenReadOnly(copy);
            if (!IntegrityOk(conn)) throw new InvalidOperationException(damaged);
            foreach (var table in new[] { "SchemaInfo", "Shops", "Users", "Txns" })
                if (Convert.ToInt64(Scalar(conn, $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}'")) == 0)
                    throw new InvalidOperationException(foreign);
            if (Scalar(conn, "SELECT \"Version\" FROM \"SchemaInfo\" WHERE \"Id\" = 1") is not long version) throw new InvalidOperationException(foreign);
            if (version > Database.LatestVersion)
                throw new InvalidOperationException("This backup was made by a newer version of the app. Install that version first, then restore it.");

            var names = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT \"Name\" FROM \"Shops\" ORDER BY \"Name\"";
                using var r = cmd.ExecuteReader();
                while (r.Read()) names.Add(r.GetString(0));
            }
            if (names.Count == 0) throw new InvalidOperationException("There is no business in this backup.");
            if (Convert.ToInt64(Scalar(conn, $"SELECT COUNT(*) FROM \"Users\" u JOIN \"Shops\" s ON s.\"Id\" = u.\"ShopId\" WHERE u.\"Role\" = {(int)UserRole.Owner} AND u.\"IsActive\" = 1")) == 0)
                throw new InvalidOperationException("There is no active owner in this backup, so nobody could sign in as owner after restoring it.");

            DateTime? latest = Scalar(conn, "SELECT MAX(\"Date\") FROM \"Txns\"") is string s &&
                               DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            return new BackupInfo(original, File.GetLastWriteTime(original), (int)version, names, latest);
        }
        catch (SqliteException) { throw new InvalidOperationException(damaged); }
    }

    /// <summary>Saves the live data as a before-restore backup and makes sure that copy is complete.</summary>
    private string SaveCurrentData()
    {
        const string failed = "The current data could not be saved first, so nothing was restored.";
        try
        {
            Directory.CreateDirectory(_db.BackupFolder);
            var stamp = Path.Combine(_db.BackupFolder, $"before-restore-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}");
            var path = stamp + ".db";
            for (var n = 2; File.Exists(path); n++) path = $"{stamp}-{n}.db";
            SaveSafetyCopy(path);
            using (var copy = OpenReadOnly(path))
            using (var live = OpenReadOnly(_db.FilePath))
                if (!IntegrityOk(copy) || Counts(copy) != Counts(live)) throw new InvalidOperationException(failed);
            return path;
        }
        catch (Exception ex) when (IsFileError(ex)) { throw new InvalidOperationException($"{failed} ({ex.Message})", ex); }
    }

    /// <summary>A separate step so that tests can make it fail.</summary>
    protected virtual void SaveSafetyCopy(string path) => _db.Backup(path);

    private static string Counts(SqliteConnection conn) => string.Join(",", new[] { "Shops", "Users", "Products", "Parties", "Txns", "TxnLines", "Payments", "PaymentAllocations" }
        .Select(t => Scalar(conn, $"SELECT COUNT(*) FROM \"{t}\"")));

    /// <summary>Puts the checked copy in the place of the data file, and the original back if any step fails.</summary>
    private void Swap(string copy)
    {
        SqliteConnection.ClearAllPools();
        // Closing the last connection writes everything into the data file and removes the files next to it. When they are still
        // there, or the file cannot be moved, another program has it open.
        using (var live = Open(_db.FilePath, SqliteOpenMode.ReadWrite)) Scalar(live, "PRAGMA wal_checkpoint(TRUNCATE)");
        if (Companions(_db.FilePath).Any(File.Exists)) throw new InvalidOperationException(Database.OpenElsewhere);

        var old = _db.ReplacedPath;
        File.Delete(old); // left over from an earlier restore that was already complete
        try { MoveFile(_db.FilePath, old); }
        catch (Exception ex) when (IsFileError(ex)) { throw new InvalidOperationException(Database.OpenElsewhere, ex); }
        try
        {
            MoveFile(copy, _db.FilePath);
            using (var restored = OpenReadOnly(_db.FilePath)) Counts(restored);
        }
        catch (Exception ex)
        {
            SqliteConnection.ClearAllPools();
            DeleteDatabase(_db.FilePath);
            File.Move(old, _db.FilePath);
            throw new InvalidOperationException($"The backup could not be restored. Your data was put back as it was. ({ex.Message})", ex);
        }
        // The original is also in the before-restore backup, which has been checked.
        try { File.Delete(old); } catch (Exception ex) when (IsFileError(ex)) { }
    }

    /// <summary>A separate step so that tests can make it fail.</summary>
    protected virtual void MoveFile(string from, string to) => File.Move(from, to);

    private static IEnumerable<string> Companions(string file) => new[] { file + "-wal", file + "-shm", file + "-journal" };

    private static void DeleteDatabase(string file)
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in Companions(file).Append(file))
            try { File.Delete(f); } catch (Exception ex) when (IsFileError(ex)) { }
    }

    /// <summary>Backup copies do not have it; the app's own data file does.</summary>
    private static void UseWriteAheadLog(string file)
    {
        using var conn = Open(file, SqliteOpenMode.ReadWrite);
        Scalar(conn, "PRAGMA journal_mode = WAL");
    }

    private static SqliteConnection OpenReadOnly(string file) => Open(file, SqliteOpenMode.ReadOnly);

    private static SqliteConnection Open(string file, SqliteOpenMode mode)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = mode, Pooling = false }.ToString());
        try { conn.Open(); return conn; }
        catch { conn.Dispose(); throw; }
    }

    private static object? Scalar(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static bool IntegrityOk(SqliteConnection conn) => Scalar(conn, "PRAGMA integrity_check") as string == "ok";
}
