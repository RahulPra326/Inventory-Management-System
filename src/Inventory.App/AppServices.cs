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
    public static PartyService Parties { get; private set; } = null!;
    public static ReportService Reports { get; private set; } = null!;

    public static void Initialize(Database database)
    {
        Database = database;
        database.EnsureCreated();
        Auth = new AuthService(database);
        Shops = new ShopService(database);
        Products = new ProductService(database);
        Txns = new TxnService(database);
        Parties = new PartyService(database);
        Reports = new ReportService(database);
    }

    /// <summary>Reloads the signed-in shop after its settings change.</summary>
    public static void RefreshShop() => Session.Shop = Shops.GetShop(Session.ShopId);
}
