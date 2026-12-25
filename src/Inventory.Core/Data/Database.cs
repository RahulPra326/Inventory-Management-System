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

    /// <summary>
    /// Folder next to the data file. Backups made before an upgrade or a restore always go here, and the daily ones too
    /// unless another folder was chosen.
    /// </summary>
    public string BackupFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(FilePath))!, "backups");

    public AppDbContext Create() => new(_options);

    // ------------------------------------------------------------------
    // Schema versions
    //
    // A new database is created from the current model and stamped with LatestVersion.
    // An existing database is upgraded step by step. RULES FOR FUTURE CHANGES:
    //   * Never edit or remove a step that has shipped; add a new one with the next number.
    //   * Steps only add (tables, columns, indexes) or copy data; never drop data that was not copied first.
    //   * A backup of the file is taken before any step runs.
    // ------------------------------------------------------------------

    private record Migration(int Version, string Description, Action<DbConnection> Apply);

    private static readonly Migration[] Migrations =
    {
        new(1, "Add recovery code to shops", c => AddColumnIfMissing(c, "Shops", "RecoveryCodeHash", "TEXT NOT NULL DEFAULT ''")),
        new(2, "Store types, making charges and expiry tracking", StoreTypesAndMakingCharges),
        new(3, "Shop logo", c => AddColumnIfMissing(c, "Shops", "Logo", "BLOB NULL")),
        new(4, "Old item value on sales, making charge % on bill lines", c =>
        {
            AddColumnIfMissing(c, "Txns", "OldItemValue", "TEXT NOT NULL DEFAULT '0.0'");
            AddColumnIfMissing(c, "TxnLines", "MakingPercent", "TEXT NOT NULL DEFAULT '0.0'");
        }),
        new(5, "Old item details, rates by metal and purity", c =>
        {
            RatesByMetal(c);
            Exec(c, "CREATE TABLE IF NOT EXISTS \"OldItems\" (" +
                    "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_OldItems\" PRIMARY KEY AUTOINCREMENT, " +
                    "\"TxnId\" INTEGER NOT NULL, " +
                    "\"Description\" TEXT NOT NULL, \"Metal\" TEXT NOT NULL, \"Purity\" TEXT NOT NULL, " +
                    "\"GrossWeight\" TEXT NOT NULL, \"LessWeight\" TEXT NOT NULL, \"Rate\" TEXT NOT NULL, " +
                    "\"DeductionPercent\" TEXT NOT NULL, \"Value\" TEXT NOT NULL, " +
                    "CONSTRAINT \"FK_OldItems_Txns_TxnId\" FOREIGN KEY (\"TxnId\") REFERENCES \"Txns\" (\"Id\") ON DELETE CASCADE)");
            Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_OldItems_TxnId\" ON \"OldItems\" (\"TxnId\")");
        }),
        new(6, "GST choice, discount shares, returns from a bill, payments, cancelled bills", BillingFixes),
        // new(7, "Describe the change", c => Exec(c, "CREATE TABLE ...")),
    };

    /// <summary>
    /// Adds what the billing changes need. Saved bills keep every amount: they stay in format 0 ("old"), and get the shop's present
    /// GSTIN, which is what they were printed with until now.
    /// </summary>
    private static void BillingFixes(DbConnection c)
    {
        AddColumnIfMissing(c, "Shops", "GstRegistered", "INTEGER NULL");
        // A shop with a GSTIN is registered. Without one it is not known, so the owner is asked at the next sign-in.
        Exec(c, "UPDATE \"Shops\" SET \"GstRegistered\" = 1 WHERE \"GstRegistered\" IS NULL AND trim(\"TaxNumber\") <> ''");

        AddColumnIfMissing(c, "Txns", "Format", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(c, "Txns", "GstRegistered", "INTEGER NULL");
        AddColumnIfMissing(c, "Txns", "ShopTaxNumber", "TEXT NOT NULL DEFAULT ''");
        AddColumnIfMissing(c, "Txns", "OriginalTxnId", "INTEGER NULL");
        AddColumnIfMissing(c, "Txns", "AdjustedAmount", "TEXT NOT NULL DEFAULT '0.0'");
        AddColumnIfMissing(c, "Txns", "CancelledAt", "TEXT NULL");
        AddColumnIfMissing(c, "Txns", "CancelledByUserId", "INTEGER NULL");
        AddColumnIfMissing(c, "Txns", "CancelReason", "TEXT NOT NULL DEFAULT ''");
        AddColumnIfMissing(c, "TxnLines", "BillDiscount", "TEXT NOT NULL DEFAULT '0.0'");
        AddColumnIfMissing(c, "TxnLines", "OriginalLineId", "INTEGER NULL");
        Exec(c, "UPDATE \"Txns\" SET \"ShopTaxNumber\" = (SELECT s.\"TaxNumber\" FROM \"Shops\" s WHERE s.\"Id\" = \"Txns\".\"ShopId\") " +
                "WHERE \"Format\" = 0 AND \"ShopTaxNumber\" = '' AND EXISTS (SELECT 1 FROM \"Shops\" s WHERE s.\"Id\" = \"Txns\".\"ShopId\")");
        Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_Txns_OriginalTxnId\" ON \"Txns\" (\"OriginalTxnId\")");

        Exec(c, "CREATE TABLE IF NOT EXISTS \"Payments\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_Payments\" PRIMARY KEY AUTOINCREMENT, \"ShopId\" INTEGER NOT NULL, " +
                "\"PartyId\" INTEGER NOT NULL, \"Direction\" INTEGER NOT NULL, \"Number\" TEXT NOT NULL, \"Date\" TEXT NOT NULL, " +
                "\"Amount\" TEXT NOT NULL, \"Mode\" INTEGER NOT NULL, \"Note\" TEXT NOT NULL, \"UserId\" INTEGER NOT NULL, " +
                "\"CancelledAt\" TEXT NULL, \"CancelledByUserId\" INTEGER NULL, \"CancelReason\" TEXT NOT NULL, " +
                "CONSTRAINT \"FK_Payments_Parties_PartyId\" FOREIGN KEY (\"PartyId\") REFERENCES \"Parties\" (\"Id\") ON DELETE RESTRICT, " +
                "CONSTRAINT \"FK_Payments_Users_UserId\" FOREIGN KEY (\"UserId\") REFERENCES \"Users\" (\"Id\") ON DELETE RESTRICT)");
        Exec(c, "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Payments_ShopId_Number\" ON \"Payments\" (\"ShopId\", \"Number\")");
        Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_Payments_PartyId\" ON \"Payments\" (\"PartyId\")");
        Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_Payments_UserId\" ON \"Payments\" (\"UserId\")");
        Exec(c, "CREATE TABLE IF NOT EXISTS \"PaymentAllocations\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_PaymentAllocations\" PRIMARY KEY AUTOINCREMENT, " +
                "\"PaymentId\" INTEGER NOT NULL, \"TxnId\" INTEGER NOT NULL, \"Amount\" TEXT NOT NULL, " +
                "CONSTRAINT \"FK_PaymentAllocations_Payments_PaymentId\" FOREIGN KEY (\"PaymentId\") REFERENCES \"Payments\" (\"Id\") ON DELETE CASCADE)");
        Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_PaymentAllocations_PaymentId\" ON \"PaymentAllocations\" (\"PaymentId\")");
        Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_PaymentAllocations_TxnId\" ON \"PaymentAllocations\" (\"TxnId\")");
    }

    /// <summary>
    /// Adds store type and feature switches to shops, making charge to products and bill lines.
    /// Making charges that were kept in an old "Making charge" product field (a flat amount) are copied
    /// into the new product columns as "Fixed per piece", and that old field is then removed.
    /// </summary>
    private static void StoreTypesAndMakingCharges(DbConnection c)
    {
        AddColumnIfMissing(c, "Shops", "StoreType", "TEXT NOT NULL DEFAULT ''");
        AddColumnIfMissing(c, "Shops", "UseMakingCharges", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(c, "Shops", "TrackExpiry", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(c, "Shops", "DefaultMakingType", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(c, "Shops", "DefaultMakingValue", "TEXT NOT NULL DEFAULT '0.0'");
        AddColumnIfMissing(c, "Products", "MakingType", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(c, "Products", "MakingValue", "TEXT NOT NULL DEFAULT '0.0'");
        AddColumnIfMissing(c, "TxnLines", "Weight", "TEXT NOT NULL DEFAULT '0.0'");
        AddColumnIfMissing(c, "TxnLines", "MakingCharge", "TEXT NOT NULL DEFAULT '0.0'");

        // Weight-priced shops were jewellers: switch making charges on (fixed per piece, as before).
        Exec(c, "UPDATE \"Shops\" SET \"StoreType\" = 'Jewelry', \"UseMakingCharges\" = 1, \"DefaultMakingType\" = 3 " +
                "WHERE \"PricingMode\" = 1 AND \"StoreType\" = ''");
        // Shops with an "Expiry date" date field: mark it as the expiry field and switch expiry alerts on.
        Exec(c, "UPDATE \"CustomFieldDefs\" SET \"Role\" = 3 WHERE \"Role\" = 0 AND \"Type\" = 3 AND lower(\"Name\") = 'expiry date' " +
                "AND NOT EXISTS (SELECT 1 FROM \"CustomFieldDefs\" o WHERE o.\"ShopId\" = \"CustomFieldDefs\".\"ShopId\" AND o.\"Role\" = 3)");
        Exec(c, "UPDATE \"Shops\" SET \"TrackExpiry\" = 1, \"StoreType\" = CASE WHEN \"StoreType\" = '' THEN 'Kirana / Grocery' ELSE \"StoreType\" END " +
                "WHERE \"Id\" IN (SELECT \"ShopId\" FROM \"CustomFieldDefs\" WHERE \"Role\" = 3)");
        Exec(c, "UPDATE \"Shops\" SET \"StoreType\" = 'General store' WHERE \"StoreType\" = ''");

        // Copy old flat making charges into the product columns.
        var moves = new List<(long productId, decimal value)>();
        using (var read = c.CreateCommand())
        {
            read.CommandText = "SELECT v.\"ProductId\", v.\"Value\" FROM \"ProductFieldValues\" v " +
                               "JOIN \"CustomFieldDefs\" d ON d.\"Id\" = v.\"FieldDefId\" WHERE d.\"Role\" = 2";
            using var r = read.ExecuteReader();
            while (r.Read())
                if (decimal.TryParse(r.GetString(1), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var v) ||
                    decimal.TryParse(r.GetString(1), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out v))
                    if (v > 0) moves.Add((r.GetInt64(0), v));
        }
        foreach (var (productId, value) in moves)
        {
            using var w = c.CreateCommand();
            w.CommandText = "UPDATE \"Products\" SET \"MakingType\" = 3, \"MakingValue\" = $v WHERE \"Id\" = $id";
            AddParam(w, "$v", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            AddParam(w, "$id", productId);
            w.ExecuteNonQuery();
        }
        // The values now live on the products (and a backup was taken before this step), so remove the old field.
        Exec(c, "DELETE FROM \"ProductFieldValues\" WHERE \"FieldDefId\" IN (SELECT \"Id\" FROM \"CustomFieldDefs\" WHERE \"Role\" = 2)");
        Exec(c, "DELETE FROM \"CustomFieldDefs\" WHERE \"Role\" = 2");
    }

    /// <summary>
    /// Adds a rate per metal and purity. The single rate the shop had stays as the "Other items" rate and is not copied to any
    /// metal, because which metal it was for is not known; the user is asked to enter today's rates instead.
    /// </summary>
    private static void RatesByMetal(DbConnection c)
    {
        Exec(c, "CREATE TABLE IF NOT EXISTS \"MetalRates\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_MetalRates\" PRIMARY KEY AUTOINCREMENT, \"ShopId\" INTEGER NOT NULL, " +
                "\"Metal\" TEXT NOT NULL, \"Purity\" TEXT NOT NULL, \"Rate\" TEXT NOT NULL, " +
                "\"UpdatedAt\" TEXT NULL, \"UserId\" INTEGER NULL, \"SortOrder\" INTEGER NOT NULL)");
        Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_MetalRates_ShopId\" ON \"MetalRates\" (\"ShopId\")");
        Exec(c, "CREATE TABLE IF NOT EXISTS \"RateChanges\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_RateChanges\" PRIMARY KEY AUTOINCREMENT, \"ShopId\" INTEGER NOT NULL, " +
                "\"Metal\" TEXT NOT NULL, \"Purity\" TEXT NOT NULL, \"OldRate\" TEXT NOT NULL, \"NewRate\" TEXT NOT NULL, " +
                "\"ChangedAt\" TEXT NOT NULL, \"UserId\" INTEGER NOT NULL)");
        Exec(c, "CREATE INDEX IF NOT EXISTS \"IX_RateChanges_ShopId\" ON \"RateChanges\" (\"ShopId\")");
        AddColumnIfMissing(c, "Shops", "RatesNoticePending", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing(c, "TxnLines", "RatePerGram", "TEXT NOT NULL DEFAULT '0.0'");

        // Mark the fields named Metal (role 4) and Purity (role 5) in shops that price by weight; Text and List fields only.
        foreach (var (role, name) in new[] { (4, "metal"), (5, "purity") })
            Exec(c, $"UPDATE \"CustomFieldDefs\" SET \"Role\" = {role} WHERE \"Id\" IN (" +
                    "SELECT MIN(f.\"Id\") FROM \"CustomFieldDefs\" f JOIN \"Shops\" s ON s.\"Id\" = f.\"ShopId\" " +
                    $"WHERE s.\"PricingMode\" = 1 AND f.\"Role\" = 0 AND f.\"Type\" IN (0, 4) AND lower(trim(f.\"Name\")) = '{name}' " +
                    $"AND NOT EXISTS (SELECT 1 FROM \"CustomFieldDefs\" o WHERE o.\"ShopId\" = f.\"ShopId\" AND o.\"Role\" = {role}) GROUP BY f.\"ShopId\")");

        const string hasMetal = "s.\"PricingMode\" = 1 AND EXISTS (SELECT 1 FROM \"CustomFieldDefs\" f WHERE f.\"ShopId\" = s.\"Id\" AND f.\"Role\" = 4)";
        Exec(c, "INSERT INTO \"MetalRates\" (\"ShopId\", \"Metal\", \"Purity\", \"Rate\", \"SortOrder\") " +
                "SELECT s.\"Id\", d.column1, d.column2, '0.0', d.column3 FROM \"Shops\" s CROSS JOIN " +
                "(VALUES ('Gold', '24K', 0), ('Gold', '22K', 1), ('Gold', '20K', 2), ('Gold', '18K', 3), ('Gold', '14K', 4), ('Silver', '', 5)) d " +
                $"WHERE {hasMetal} AND NOT EXISTS (SELECT 1 FROM \"MetalRates\" r WHERE r.\"ShopId\" = s.\"Id\")");
        Exec(c, $"UPDATE \"Shops\" SET \"RatesNoticePending\" = 1 WHERE \"Id\" IN (SELECT s.\"Id\" FROM \"Shops\" s WHERE {hasMetal})");

        // Offer 20K where the purity list does not have it. The other choices keep their text and order.
        var lists = new List<(long id, string options)>();
        using (var read = c.CreateCommand())
        {
            read.CommandText = "SELECT f.\"Id\", f.\"Options\" FROM \"CustomFieldDefs\" f JOIN \"Shops\" s ON s.\"Id\" = f.\"ShopId\" " +
                               "WHERE s.\"PricingMode\" = 1 AND f.\"Role\" = 5 AND f.\"Type\" = 4";
            using var r = read.ExecuteReader();
            while (r.Read()) lists.Add((r.GetInt64(0), r.GetString(1)));
        }
        foreach (var (id, options) in lists)
        {
            static string Key(string s) => s.Replace(" ", "").ToUpperInvariant();
            var parts = options.Split(',').ToList();
            if (parts.Any(p => Key(p) == "20K")) continue;
            var after = parts.FindIndex(p => Key(p) == "22K");
            if (after < 0) parts.Add("20K"); else parts.Insert(after + 1, "20K");
            using var w = c.CreateCommand();
            w.CommandText = "UPDATE \"CustomFieldDefs\" SET \"Options\" = $o WHERE \"Id\" = $id";
            AddParam(w, "$o", string.Join(",", parts));
            AddParam(w, "$id", id);
            w.ExecuteNonQuery();
        }
    }

    private static void AddParam(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    public static int LatestVersion => Migrations.Max(m => m.Version);

    /// <summary>Creates a new database, or upgrades an existing one to the latest version (backing it up first).</summary>
    public void EnsureCreated()
    {
        RecoverInterruptedRestore();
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

    /// <summary>Where a restore keeps the replaced data file until the new one is in place.</summary>
    internal string ReplacedPath => FilePath + ".restore-old";

    /// <summary>
    /// If the computer stopped in the middle of a restore, the data file was already moved away and no new one is there yet:
    /// put the original back, or an empty database would be created in its place.
    /// </summary>
    private void RecoverInterruptedRestore()
    {
        if (FilePath.Length > 0 && !File.Exists(FilePath) && File.Exists(ReplacedPath)) File.Move(ReplacedPath, FilePath);
    }

    private FileStream? _inUse;
    private string LockPath => FilePath + ".lock";

    /// <summary>Marks the data file as open in this copy of the app for as long as it runs, so another copy cannot replace it.</summary>
    public void MarkInUse()
    {
        for (var attempt = 0; ; attempt++)
            try
            {
                _inUse ??= new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
                return;
            }
            catch (IOException) when (attempt < 20) { Thread.Sleep(250); } // another copy is restoring a backup right now
    }

    /// <summary>
    /// Runs an action while no other copy of the app has the data file open. Throws InvalidOperationException when one has.
    /// </summary>
    internal void RunExclusively(Action action)
    {
        var wasInUse = _inUse != null;
        _inUse?.Dispose();
        _inUse = null;
        try
        {
            FileStream only;
            try { only = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new InvalidOperationException(OpenElsewhere); }
            using (only) action();
        }
        finally { if (wasInUse) MarkInUse(); }
    }

    internal const string OpenElsewhere = "The data is open in another copy of this app. Close the other copy and try again. Nothing was changed.";

    /// <summary>Copies the database to a backup file using SQLite's online backup.</summary>
    public void Backup(string destinationPath)
    {
        if (FilePath.Length > 0 && string.Equals(Path.GetFullPath(destinationPath), Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("That is the data file itself. Choose another name or folder for the backup.");
        using var db = Create();
        var conn = db.Database.GetDbConnection();
        conn.Open();
        BackupTo(conn, destinationPath);
    }

    /// <summary>Writes to a temporary name first, so a copy that was cut short never looks like a good backup.</summary>
    private static void BackupTo(DbConnection conn, string destinationPath)
    {
        var temp = destinationPath + ".tmp";
        File.Delete(temp);
        try
        {
            VacuumInto(conn, temp);
            File.Move(temp, destinationPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static void VacuumInto(DbConnection conn, string destinationPath)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "VACUUM INTO $path";
        var p = cmd.CreateParameter();
        p.ParameterName = "$path";
        p.Value = destinationPath;
        cmd.Parameters.Add(p);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Takes one automatic backup per day into the folder (the backups folder when none is given) and keeps the newest <paramref name="keep"/>.
    /// Only files named exactly like the app's own daily backups are ever deleted.
    /// Returns the backup file made today, or null when one already existed.
    /// </summary>
    public string? DailyBackup(DateTime today, int keep = 10, string? folder = null)
    {
        if (FilePath.Length == 0 || !File.Exists(FilePath)) return null;
        if (folder == null) Directory.CreateDirectory(folder = BackupFolder);
        var path = DailyPath(folder, today);
        string? made = null;
        if (!File.Exists(path))
        {
            Backup(path);
            made = path;
        }
        foreach (var old in DailyBackups(folder).Skip(keep)) File.Delete(old);
        return made;
    }

    internal static string DailyPath(string folder, DateTime day) =>
        Path.Combine(folder, "daily-" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".db");

    /// <summary>The app's own daily backups in a folder, newest first.</summary>
    internal static List<string> DailyBackups(string folder) => Directory.GetFiles(folder, "daily-*.db")
        .Where(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^daily-\d{4}-\d{2}-\d{2}\.db$"))
        .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
}
