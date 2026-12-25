using Inventory.Core.Data;
using Inventory.Core.Models;
using Inventory.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Tests;

/// <summary>Daily backups in a chosen folder, and restoring a backup.</summary>
public sealed class BackupRestoreTests : IDisposable
{
    private const string Password = "secret123";
    private readonly TestDb _t = new(ShopTemplates.General);
    private readonly string _other = Directory.CreateTempSubdirectory("inv-backup-").FullName;
    private readonly BackupService _backups;
    private static readonly DateTime Day = new(2026, 12, 25);

    public BackupRestoreTests() => _backups = new BackupService(_t.Db);

    public void Dispose()
    {
        _t.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_other, true); } catch { }
    }

    private string DataFolder => Path.GetDirectoryName(_t.Db.FilePath)!;
    private void AddCustomer(string name) => new PartyService(_t.Db).Save(new Party { ShopId = _t.Shop.Id, Name = name });
    private string[] Customers => new PartyService(_t.Db).List(_t.Shop.Id).Select(p => p.Name).ToArray();

    /// <summary>A backup with the customer Before; the live data then also has After.</summary>
    private string BackupThenChange()
    {
        AddCustomer("Before");
        var file = Path.Combine(_other, "my-backup.db");
        _t.Db.Backup(file);
        AddCustomer("After");
        return file;
    }

    private static void Sql(string file, string sql)
    {
        using var c = new SqliteConnection($"Data Source={file};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>The live data is as it was and no working files are left behind.</summary>
    private void AssertLiveDataUnchanged()
    {
        Assert.Equal(new[] { "After", "Before" }, Customers);
        AssertNoLeftovers();
    }

    private void AssertNoLeftovers() => Assert.DoesNotContain(Directory.GetFiles(DataFolder).Select(f => Path.GetFileName(f)!),
        f => f.StartsWith("restore-check") || f.EndsWith(".restore-old"));

    // ---- daily backups ----

    [Fact]
    public void Daily_backup_goes_to_the_chosen_folder()
    {
        var r = _backups.TakeDaily(Day, _other);
        Assert.Null(r.Problem);
        Assert.Equal(Path.Combine(_other, "daily-2026-12-25.db"), r.Path);
        Assert.Equal("Test Jewellers", Assert.Single(_backups.Inspect(r.Path!).Businesses));
        Assert.False(Directory.Exists(_t.Db.BackupFolder));
        Assert.Equal(new[] { "daily-2026-12-25.db" }, Directory.GetFiles(_other).Select(Path.GetFileName)); // no test or temporary files
    }

    [Fact]
    public void Missing_folder_falls_back_to_the_default_one_and_says_so()
    {
        var missing = Path.Combine(_other, "usb");
        var r = _backups.TakeDaily(Day, missing);
        Assert.Equal(Path.Combine(_t.Db.BackupFolder, "daily-2026-12-25.db"), r.Path);
        Assert.True(File.Exists(r.Path));
        Assert.Contains(missing, r.Problem);
        Assert.Contains("instead", r.Problem);
        Assert.False(Directory.Exists(missing));

        // Plugged in again: the backup goes there on the same day.
        Directory.CreateDirectory(missing);
        Assert.Equal((Path.Combine(missing, "daily-2026-12-25.db"), null), (_backups.TakeDaily(Day, missing).Path, _backups.TakeDaily(Day, missing).Problem));
    }

    [Fact]
    public void Failure_everywhere_is_reported_and_does_not_throw()
    {
        File.WriteAllText(_t.Db.BackupFolder, "a file where the folder should be");
        var r = _backups.TakeDaily(Day, Path.Combine(_other, "gone"));
        Assert.Null(r.Path);
        Assert.Contains("could not be made", r.Problem);
    }

    [Fact]
    public void Pruning_keeps_ten_and_deletes_only_the_apps_own_daily_files()
    {
        for (var d = 1; d <= 12; d++) File.WriteAllText(Path.Combine(_other, $"daily-2026-11-{d:00}.db"), "x");
        var foreign = new[] { "daily-2026.db", "daily-2020-01-01 copy.db", "daily-notes.db", "Daily report.db", "before-restore-20200101-000000.db", "photos.zip" };
        foreach (var f in foreign) File.WriteAllText(Path.Combine(_other, f), "x");

        _backups.TakeDaily(Day, _other);

        var left = Directory.GetFiles(_other).Select(f => Path.GetFileName(f)!).ToList();
        Assert.All(foreign, f => Assert.Contains(f, left));
        var daily = left.Except(foreign).OrderBy(f => f).ToList();
        Assert.Equal(10, daily.Count);
        Assert.Equal(("daily-2026-11-04.db", "daily-2026-12-25.db"), (daily[0], daily[^1]));
    }

    [Fact]
    public void Folder_check()
    {
        Assert.Null(BackupService.FolderProblem(_other));
        Assert.Empty(Directory.GetFiles(_other));
        Assert.Contains("not found", BackupService.FolderProblem(Path.Combine(_other, "nope")));
    }

    [Fact]
    public void Failed_backup_keeps_the_earlier_file_and_leaves_no_half_copy()
    {
        var file = BackupThenChange();
        var before = File.ReadAllBytes(file);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) // cannot be replaced while open
            Assert.ThrowsAny<Exception>(() => _t.Db.Backup(file));
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(_other));
        Assert.Throws<InvalidOperationException>(() => _t.Db.Backup(_t.Db.FilePath));
    }

    // ---- restore ----

    [Fact]
    public void Restore_brings_back_the_backup_and_saves_the_current_data_first()
    {
        var file = BackupThenChange();
        var settings = Path.Combine(DataFolder, "settings.json");
        File.WriteAllText(settings, "{\"BackupFolder\":\"D:\\\\Backups\"}");
        var original = File.ReadAllBytes(file);

        var safety = _backups.Restore(file, _t.Owner.Id, Password);

        Assert.Equal(new[] { "Before" }, Customers);
        Assert.Equal(_t.Db.BackupFolder, Path.GetDirectoryName(safety));
        Assert.StartsWith("before-restore-", Path.GetFileName(safety));
        Assert.Equal("{\"BackupFolder\":\"D:\\\\Backups\"}", File.ReadAllText(settings));
        Assert.Equal(original, File.ReadAllBytes(file));
        AssertNoLeftovers();
        AddCustomer("New entry"); // and the restored data can be worked with

        // The safety backup is itself a good backup of the data from before.
        _backups.Restore(safety, _t.Owner.Id, Password);
        Assert.Equal(new[] { "After", "Before" }, Customers);
        Assert.Equal(2, Directory.GetFiles(_t.Db.BackupFolder, "before-restore-*.db").Length);
        _backups.TakeDaily(Day, null, keep: 1);
        Assert.Equal(2, Directory.GetFiles(_t.Db.BackupFolder, "before-restore-*.db").Length);
    }

    [Fact]
    public void Inspect_tells_what_is_in_the_backup()
    {
        new AuthService(_t.Db).CreateShop(new Shop { Name = "Another shop" }, "two", "Two", Password, ShopTemplates.General);
        new TxnService(_t.Db).Save(_t.Shop.Id, _t.Owner.Id, new TxnInput
        {
            Type = TxnType.OldItemPurchase, Date = new DateTime(2026, 12, 20, 15, 30, 0), PaidAmount = 5, OldItems = { new() { Description = "Ring", Value = 5 } }
        });
        var file = Path.Combine(_other, "b.db");
        _t.Db.Backup(file);
        File.SetLastWriteTime(file, new DateTime(2026, 12, 21, 9, 0, 0));
        var info = _backups.Inspect(file);
        Assert.Equal(new[] { "Another shop", "Test Jewellers" }, info.Businesses);
        Assert.Equal((new DateTime(2026, 12, 20, 15, 30, 0), new DateTime(2026, 12, 21, 9, 0, 0), Database.LatestVersion),
            (info.LatestBill!.Value, info.MadeAt, info.SchemaVersion));
        AssertNoLeftovers();
    }

    [Fact]
    public void Backup_from_an_older_version_is_upgraded()
    {
        var file = BackupThenChange();
        Sql(file, "DROP TABLE OldItems; DROP TABLE MetalRates; DROP TABLE RateChanges; ALTER TABLE Shops DROP COLUMN RatesNoticePending; " +
                  "ALTER TABLE TxnLines DROP COLUMN RatePerGram; UPDATE SchemaInfo SET Version = 4");
        Assert.Equal(4, _backups.Inspect(file).SchemaVersion);
        _backups.Restore(file, _t.Owner.Id, Password);
        Assert.Equal(Database.LatestVersion, _t.Db.GetSchemaVersion());
        Assert.Equal(new[] { "Before" }, Customers);
        using var db = _t.Db.Create();
        Assert.Empty(db.OldItems.ToList());
        AssertNoLeftovers();
    }

    public static TheoryData<string, string> BadFiles => new()
    {
        { "text", "not a backup of this app" }, { "empty", "not a backup of this app" }, { "foreign", "not a backup of this app" },
        { "truncated", "damaged" }, { "corrupt", "damaged" }, { "newer", "newer version" }, { "no shop", "no business" },
        { "no owner", "no active owner" }, { "live", "data file the app is using" }, { "missing", "not found" }
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public void Unusable_files_are_rejected_and_nothing_changes(string kind, string message)
    {
        var file = BackupThenChange();
        switch (kind)
        {
            case "text": File.WriteAllText(file, "This is only a text file with some words in it."); break;
            case "empty": File.WriteAllBytes(file, Array.Empty<byte>()); break;
            case "foreign": File.Delete(file); Sql(file, "CREATE TABLE Songs (Id INTEGER)"); break;
            case "truncated": File.WriteAllBytes(file, File.ReadAllBytes(file)[..20000]); break;
            case "corrupt":
                var bytes = File.ReadAllBytes(file);
                for (var i = 4096; i < bytes.Length; i++) bytes[i] = 0x5A;
                File.WriteAllBytes(file, bytes);
                break;
            case "newer": Sql(file, $"UPDATE SchemaInfo SET Version = {Database.LatestVersion + 1}"); break;
            case "no shop": Sql(file, "DELETE FROM Shops"); break;
            case "no owner": Sql(file, "UPDATE Users SET IsActive = 0"); break;
            case "live": file = Path.Combine(DataFolder, ".", Path.GetFileName(_t.Db.FilePath).ToUpperInvariant()); break;
            case "missing": File.Delete(file); break;
        }
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => _backups.Inspect(file)).Message);
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => _backups.Restore(file, _t.Owner.Id, Password)).Message);
        Assert.False(Directory.Exists(_t.Db.BackupFolder)); // stopped before anything was saved or replaced
        AssertLiveDataUnchanged();
    }

    [Fact]
    public void Only_the_owners_own_password_is_accepted()
    {
        var file = BackupThenChange();
        var staff = new AuthService(_t.Db).CreateUser(_t.Shop.Id, "sita", "Sita", "staffpass", UserRole.Staff);
        Assert.Throws<InvalidOperationException>(() => _backups.Restore(file, _t.Owner.Id, "wrong"));
        Assert.Throws<InvalidOperationException>(() => _backups.Restore(file, _t.Owner.Id, ""));
        Assert.Throws<InvalidOperationException>(() => _backups.Restore(file, staff.Id, "staffpass"));
        AssertLiveDataUnchanged();
    }

    /// <summary>Fails while putting the backup in place, or while saving the current data.</summary>
    private sealed class FailingBackupService(Database db, string failAt) : BackupService(db)
    {
        protected override void MoveFile(string from, string to)
        {
            if (failAt == "swap" && from.Contains("restore-check")) throw new IOException("disk error");
            base.MoveFile(from, to);
            if (failAt == "after swap" && from.Contains("restore-check")) throw new IOException("disk error");
        }

        protected override void SaveSafetyCopy(string path)
        {
            if (failAt == "safety") throw new IOException("disk full");
            base.SaveSafetyCopy(path);
            if (failAt == "safety incomplete") Sql(path, "DELETE FROM Parties");
        }
    }

    [Theory]
    [InlineData("swap", "put back as it was")]
    [InlineData("after swap", "put back as it was")]
    [InlineData("safety", "nothing was restored")]
    [InlineData("safety incomplete", "nothing was restored")]
    public void Failure_part_way_leaves_the_original_data(string failAt, string message)
    {
        var file = BackupThenChange();
        var ex = Assert.Throws<InvalidOperationException>(() => new FailingBackupService(_t.Db, failAt).Restore(file, _t.Owner.Id, Password));
        Assert.Contains(message, ex.Message);
        AssertLiveDataUnchanged();
        _backups.Restore(file, _t.Owner.Id, Password); // and it works the next time
        Assert.Equal(new[] { "Before" }, Customers);
    }

    [Fact]
    public void Power_cut_in_the_middle_is_repaired_at_the_next_start()
    {
        BackupThenChange();
        SqliteConnection.ClearAllPools();
        File.Move(_t.Db.FilePath, _t.Db.FilePath + ".restore-old");
        _t.Db.EnsureCreated();
        AssertLiveDataUnchanged();
    }

    [Fact]
    public void Second_running_copy_blocks_a_restore()
    {
        var file = BackupThenChange();
        _t.Db.MarkInUse();
        var second = new Database(_t.Db.FilePath);
        second.MarkInUse();
        Assert.Contains("another copy", Assert.Throws<InvalidOperationException>(() => _backups.Restore(file, _t.Owner.Id, Password)).Message);
        AssertLiveDataUnchanged();
    }

    [Fact]
    public void Older_app_with_the_file_open_blocks_a_restore()
    {
        var file = BackupThenChange();
        using (var open = new SqliteConnection($"Data Source={_t.Db.FilePath};Pooling=False")) // earlier versions do not mark the file as in use
        {
            open.Open();
            using var cmd = open.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Parties";
            cmd.ExecuteScalar();
            Assert.Contains("another copy", Assert.Throws<InvalidOperationException>(() => _backups.Restore(file, _t.Owner.Id, Password)).Message);
        }
        AssertLiveDataUnchanged();
    }
}
