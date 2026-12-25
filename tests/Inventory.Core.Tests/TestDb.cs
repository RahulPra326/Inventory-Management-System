using Inventory.Core.Data;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.Core.Tests;

/// <summary>A fresh SQLite database file per test, with a GST registered jewelry shop set up.</summary>
public sealed class TestDb : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"inv-test-{Guid.NewGuid():N}");
    private string _path => Path.Combine(_dir, "inventory.db");
    public Database Db { get; }
    public Shop Shop { get; }
    public User Owner { get; }

    public const string Gstin = "27ABCDE1234F1Z5";

    /// <param name="gstin">Blank for a shop that is not registered for GST.</param>
    public TestDb(string template = ShopTemplates.Jewelry, string gstin = Gstin)
    {
        Db = new Database(_path);
        Db.EnsureCreated();
        var auth = new AuthService(Db);
        Shop = auth.CreateShop(new Shop { Name = "Test Jewellers", TaxNumber = gstin }, "owner", "Owner", "secret123", template);
        Owner = auth.Login("owner", "secret123")!.Value.user;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }
}
