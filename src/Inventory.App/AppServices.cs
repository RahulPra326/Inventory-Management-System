using Inventory.Core.Data;
using Inventory.Core.Services;

namespace Inventory.App;

/// <summary>Holds the app's single instances of the database, session and services.</summary>
public static class AppServices
{
    public static Database Database { get; private set; } = null!;
    public static AppSession Session { get; } = new();
    public static AuthService Auth { get; private set; } = null!;
    public static ShopService Shops { get; private set; } = null!;
    public static ProductService Products { get; private set; } = null!;
    public static TxnService Txns { get; private set; } = null!;
    public static ReturnService Returns { get; private set; } = null!;
    public static PaymentService Payments { get; private set; } = null!;
    public static LedgerService Ledgers { get; private set; } = null!;
    public static CancelService Cancels { get; private set; } = null!;
    public static PartyService Parties { get; private set; } = null!;
    public static RateService Rates { get; private set; } = null!;
    public static BackupService Backups { get; private set; } = null!;
    /// <summary>What went wrong with today's backup, shown in the main window until it is closed; null when all is well.</summary>
    public static string? BackupWarning { get; set; }
    public static ReportService Reports { get; private set; } = null!;
    public static ProductImportService ProductImport { get; private set; } = null!;

    public static void Initialize(Database database)
    {
        Database = database;
        database.MarkInUse();
        database.EnsureCreated();
        Backups = new BackupService(database);
        Auth = new AuthService(database);
        Shops = new ShopService(database);
        Products = new ProductService(database);
        Txns = new TxnService(database);
        Returns = new ReturnService(database);
        Payments = new PaymentService(database);
        Ledgers = new LedgerService(database);
        Cancels = new CancelService(database);
        Parties = new PartyService(database);
        Rates = new RateService(database);
        Reports = new ReportService(database);
        ProductImport = new ProductImportService(database);
    }

    /// <summary>
    /// One automatic copy of the data per day in the chosen backup folder; the newest 10 are kept. A failed backup does not stop
    /// the shop from working, but the user is told.
    /// </summary>
    public static void TakeDailyBackup()
    {
        var result = Backups.TakeDaily(DateTime.Today, Helpers.LocalSettings.Load().BackupFolder);
        BackupWarning = result.Problem;
        Helpers.LocalSettings.Update(s =>
        {
            if (result.Path != null) (s.LastBackupAt, s.LastBackupFile) = (System.IO.File.GetLastWriteTime(result.Path), result.Path);
            if (result.Problem != null) (s.LastBackupFailureAt, s.LastBackupFailure) = (DateTime.Now, result.Problem);
        });
    }

    /// <summary>Reloads the signed-in shop after its settings change.</summary>
    public static void RefreshShop() => Session.Shop = Shops.GetShop(Session.ShopId);
}
