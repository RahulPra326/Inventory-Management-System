using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Data;

/// <summary>Creates DbContexts pointing at the app's SQLite file, and keeps that file's structure up to date.</summary>
public class Database
{
    public string FilePath { get; }
    private readonly DbContextOptions<AppDbContext> _options;

    public Database(string filePath)
    {
        FilePath = filePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={filePath}")
            .Options;
    }

    public Database(DbContextOptions<AppDbContext> options)
    {
        FilePath = "";
        _options = options;
    }

    /// <summary>
    /// %LocalAppData%\InventoryManagement\inventory.db, or the file named by the
    /// INVENTORY_DB_PATH environment variable (used for testing without touching real data).
    /// The data file lives apart from the program, so installing a new version never replaces it.
    /// </summary>
    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("INVENTORY_DB_PATH") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InventoryManagement", "inventory.db");

    /// <summary>Folder next to the data file where automatic backups go.</summary>
    public string BackupFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(FilePath))!, "backups");

    public AppDbContext Create() => new(_options);

    // ------------------------------------------------------------------
    // Schema versions
    //
    // A new database is created from the current model and stamped with LatestVersion.
    // An existing database is upgraded step by step. RULES FOR FUTURE CHANGES:
    //   * Never edit or remove a step that has shipped; add a new one with the next number.
    //   * Steps only add (tables, columns, indexes) or copy data; never drop data.
    //   * A backup of the file is taken before any step runs.
    // ------------------------------------------------------------------

    private record Migration(int Version, string Description, Action<DbConnection> Apply);

    private static readonly Migration[] Migrations =
    {
        new(1, "Add recovery code to shops", c => AddColumnIfMissing(c, "Shops", "RecoveryCodeHash", "TEXT NOT NULL DEFAULT ''")),
        // new(2, "Describe the change", c => Exec(c, "CREATE TABLE ...")),
    };

    public static int LatestVersion => Migrations.Max(m => m.Version);

    /// <summary>Creates a new database, or upgrades an existing one to the latest version (backing it up first).</summary>
    public void EnsureCreated()
    {
        using var db = Create();
        var created = db.Database.EnsureCreated();
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) conn.Open();
        Exec(conn, "CREATE TABLE IF NOT EXISTS \"SchemaInfo\" (\"Id\" INTEGER PRIMARY KEY CHECK (\"Id\" = 1), \"Version\" INTEGER NOT NULL)");

        if (created)
        {
            SetVersion(conn, LatestVersion);
            return;
        }

        var current = GetVersion(conn);
        var pending = Migrations.Where(m => m.Version > current).OrderBy(m => m.Version).ToList();
        if (pending.Count == 0) return;

        if (FilePath.Length > 0)
        {
            Directory.CreateDirectory(BackupFolder);
            BackupTo(conn, Path.Combine(BackupFolder, $"before-upgrade-v{current}-to-v{LatestVersion}-{DateTime.Now:yyyyMMdd-HHmmss}.db"));
        }

        using var tx = conn.BeginTransaction();
        foreach (var m in pending)
        {
            m.Apply(conn);
            SetVersion(conn, m.Version);
        }
        tx.Commit();
    }

    public int GetSchemaVersion()
    {
        using var db = Create();
        var conn = db.Database.GetDbConnection();
        conn.Open();
        return GetVersion(conn);
    }

    private static int GetVersion(DbConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT \"Version\" FROM \"SchemaInfo\" WHERE \"Id\" = 1";
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : 0;
    }

    private static void SetVersion(DbConnection conn, int version) =>
        Exec(conn, $"INSERT INTO \"SchemaInfo\" (\"Id\", \"Version\") VALUES (1, {version}) " +
                   $"ON CONFLICT(\"Id\") DO UPDATE SET \"Version\" = {version}");

    private static void Exec(DbConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void AddColumnIfMissing(DbConnection conn, string table, string column, string definition)
    {
        using var check = conn.CreateCommand();
        check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}'";
        if (Convert.ToInt64(check.ExecuteScalar()) == 0)
            Exec(conn, $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition}");
    }

    // ------------------------------------------------------------------
    // Backups
    // ------------------------------------------------------------------

    /// <summary>Copies the database to a backup file using SQLite's online backup.</summary>
    public void Backup(string destinationPath)
    {
        using var db = Create();
        var conn = db.Database.GetDbConnection();
        conn.Open();
        BackupTo(conn, destinationPath);
    }

    private static void BackupTo(DbConnection conn, string destinationPath)
    {
        if (File.Exists(destinationPath)) File.Delete(destinationPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "VACUUM INTO $path";
        var p = cmd.CreateParameter();
        p.ParameterName = "$path";
        p.Value = destinationPath;
        cmd.Parameters.Add(p);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Takes one automatic backup per day into the backups folder and keeps the newest <paramref name="keep"/>.
    /// Returns the backup file made today, or null when one already existed.
    /// </summary>
    public string? DailyBackup(DateTime today, int keep = 10)
    {
        if (FilePath.Length == 0 || !File.Exists(FilePath)) return null;
        Directory.CreateDirectory(BackupFolder);
        var path = Path.Combine(BackupFolder, $"daily-{today:yyyy-MM-dd}.db");
        string? made = null;
        if (!File.Exists(path))
        {
            Backup(path);
            made = path;
        }
        foreach (var old in Directory.GetFiles(BackupFolder, "daily-*.db").OrderByDescending(f => f).Skip(keep))
            File.Delete(old);
        return made;
    }
}
