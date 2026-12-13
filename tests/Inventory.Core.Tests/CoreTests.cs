using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.Core.Tests;

public class AuthTests
{
    [Fact]
    public void Setup_creates_owner_and_template()
    {
        using var t = new TestDb();
        Assert.True(new AuthService(t.Db).HasAnyShop());
        Assert.Equal(UserRole.Owner, t.Owner.Role);
        var fields = new ShopService(t.Db).GetFields(t.Shop.Id);
        Assert.Contains(fields, f => f.Role == CustomFieldRole.PricingWeight);
        Assert.Equal(PricingMode.RateBased, new ShopService(t.Db).GetShop(t.Shop.Id).PricingMode);
    }

    [Fact]
    public void Login_rejects_wrong_password_and_is_case_insensitive_on_username()
    {
        using var t = new TestDb();
        var auth = new AuthService(t.Db);
        Assert.Null(auth.Login("owner", "wrong-pass"));
        Assert.NotNull(auth.Login("OWNER ", "secret123"));
    }

    [Fact]
    public void Last_owner_cannot_be_deactivated()
    {
        using var t = new TestDb();
        Assert.Throws<InvalidOperationException>(() => new AuthService(t.Db).SetActive(t.Owner.Id, false));
    }
}

public class ProductAndStockTests
{
    private static Product NewRing(TestDb t, string sku = "") => new()
    {
        ShopId = t.Shop.Id, Name = "Gold ring", Sku = sku, CostPrice = 50000, SalePrice = 60000, ReorderLevel = 1
    };

    private static Dictionary<int, string> RingFields(TestDb t, string netWeight = "8.5", string making = "1200")
    {
        var f = new ShopService(t.Db).GetFields(t.Shop.Id);
        return new()
        {
            [f.Single(x => x.Name == "Metal").Id] = "Gold",
            [f.Single(x => x.Name == "Purity").Id] = "22K",
            [f.Single(x => x.Role == CustomFieldRole.PricingWeight).Id] = netWeight,
            [f.Single(x => x.Role == CustomFieldRole.MakingCharge).Id] = making,
        };
    }

    [Fact]
    public void Required_custom_fields_are_enforced()
    {
        using var t = new TestDb();
        var ex = Assert.Throws<ArgumentException>(() =>
            new ProductService(t.Db).Save(NewRing(t), new Dictionary<int, string>()));
        Assert.Contains("required", ex.Message);
    }

    [Fact]
    public void List_field_rejects_unknown_option()
    {
        using var t = new TestDb();
        var values = RingFields(t);
        var metal = new ShopService(t.Db).GetFields(t.Shop.Id).Single(x => x.Name == "Metal");
        values[metal.Id] = "Copper";
        Assert.Throws<ArgumentException>(() => new ProductService(t.Db).Save(NewRing(t), values));
    }

    [Fact]
    public void Sku_is_generated_and_must_be_unique()
    {
        using var t = new TestDb();
        var ps = new ProductService(t.Db);
        var p = ps.Save(NewRing(t), RingFields(t));
        Assert.StartsWith("P", p.Sku);
        Assert.Throws<InvalidOperationException>(() => ps.Save(NewRing(t, p.Sku), RingFields(t)));
    }

    [Fact]
    public void Purchase_then_sale_updates_stock_and_blocks_overselling()
    {
        using var t = new TestDb();
        var ps = new ProductService(t.Db);
        var ts = new TxnService(t.Db);
        var p = ps.Save(NewRing(t), RingFields(t));

        ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = TxnType.Purchase,
            Lines = { new TxnLineInput { ProductId = p.Id, Qty = 2, Rate = 50000 } }
        });
        Assert.Equal(2, ps.GetStock(p.Id));

        var sale = ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = TxnType.Sale, PaidAmount = 61800,
            Lines = { new TxnLineInput { ProductId = p.Id, Qty = 1, Rate = 60000, TaxRate = 3 } }
        });
        Assert.Equal("S-000001", sale.Number);
        Assert.Equal(61800m, sale.Total);
        Assert.Equal(1, ps.GetStock(p.Id));
        Assert.True(ps.Search(t.Shop.Id, lowStockOnly: true).Single().IsLow);

        Assert.Throws<InvalidOperationException>(() => ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = TxnType.Sale,
            Lines = { new TxnLineInput { ProductId = p.Id, Qty = 5, Rate = 60000 } }
        }));
    }

    [Fact]
    public void Search_finds_by_custom_field_value()
    {
        using var t = new TestDb();
        var ps = new ProductService(t.Db);
        ps.Save(NewRing(t), RingFields(t));
        Assert.Single(ps.Search(t.Shop.Id, "22k"));
        Assert.Empty(ps.Search(t.Shop.Id, "platinum"));
    }

    [Fact]
    public void Rate_based_price_is_weight_times_rate_plus_making()
    {
        using var t = new TestDb();
        var p = new ProductService(t.Db).Save(NewRing(t), RingFields(t, "10", "1500"));
        var loaded = new ProductService(t.Db).Get(p.Id)!;
        Assert.Equal(10m * 7000m + 1500m, PricingService.GetSaleRate(loaded, PricingMode.RateBased, 7000m));
        Assert.Equal(60000m, PricingService.GetSaleRate(loaded, PricingMode.FixedPrice, 7000m));
    }

    [Fact]
    public void Totals_apply_line_discount_tax_and_bill_discount()
    {
        var totals = TxnService.CalculateTotals(new[]
        {
            new TxnLineInput { Qty = 2, Rate = 100, Discount = 20, TaxRate = 5 },  // 180 + 9
            new TxnLineInput { Qty = 1, Rate = 50, TaxRate = 0 },                  // 50
        }, billDiscount: 9);
        Assert.Equal(230m, totals.Subtotal);
        Assert.Equal(9m, totals.Tax);
        Assert.Equal(230m, totals.Total);
    }

    [Fact]
    public void Dashboard_reports_sales_and_balance_due()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = new ProductService(t.Db).Save(new Product { ShopId = t.Shop.Id, Name = "Pen", CostPrice = 5, SalePrice = 10 },
            new Dictionary<int, string>());
        var ts = new TxnService(t.Db);
        ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput { Type = TxnType.Purchase, Lines = { new() { ProductId = p.Id, Qty = 10, Rate = 5 } } });
        ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput { Type = TxnType.Sale, PaidAmount = 20, Lines = { new() { ProductId = p.Id, Qty = 3, Rate = 10 } } });

        var d = new ReportService(t.Db).GetDashboard(t.Shop.Id, DateTime.Now);
        Assert.Equal(30m, d.TodaySales);
        Assert.Equal(1, d.TodayBills);
        Assert.Equal(10m, d.ReceivableBalance);
        Assert.Equal(35m, d.StockValue);
    }

    [Fact]
    public void Backup_writes_a_copy_of_the_database()
    {
        using var t = new TestDb();
        var dest = Path.Combine(Path.GetTempPath(), $"inv-backup-{Guid.NewGuid():N}.db");
        try
        {
            t.Db.Backup(dest);
            Assert.True(new FileInfo(dest).Length > 0);
        }
        finally { File.Delete(dest); }
    }
}

public class RecoveryTests
{
    [Fact]
    public void Recovery_code_resets_password_and_is_single_use()
    {
        using var t = new TestDb();
        var auth = new AuthService(t.Db);
        var code = auth.GenerateRecoveryCode(t.Shop.Id);
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$", code);

        // Lower case and missing dashes are accepted.
        var next = auth.ResetPasswordWithRecoveryCode("owner", code.ToLower().Replace("-", " "), "newpass1");
        Assert.NotNull(auth.Login("owner", "newpass1"));
        Assert.Null(auth.Login("owner", "secret123"));
        Assert.NotEqual(code, next);

        Assert.Throws<InvalidOperationException>(() => auth.ResetPasswordWithRecoveryCode("owner", code, "another1"));
        auth.ResetPasswordWithRecoveryCode("owner", next, "another1");
        Assert.NotNull(auth.Login("owner", "another1"));
    }

    [Fact]
    public void Wrong_code_or_user_is_rejected()
    {
        using var t = new TestDb();
        var auth = new AuthService(t.Db);
        var code = auth.GenerateRecoveryCode(t.Shop.Id);
        Assert.Throws<InvalidOperationException>(() => auth.ResetPasswordWithRecoveryCode("owner", "AAAA-BBBB-CCCC", "newpass1"));
        Assert.Throws<InvalidOperationException>(() => auth.ResetPasswordWithRecoveryCode("nobody", code, "newpass1"));
        Assert.NotNull(auth.Login("owner", "secret123"));
    }

    [Fact]
    public void Shop_without_code_explains_what_to_do()
    {
        using var t = new TestDb();
        var auth = new AuthService(t.Db);
        Assert.False(auth.HasRecoveryCode(t.Shop.Id));
        var ex = Assert.Throws<InvalidOperationException>(() => auth.ResetPasswordWithRecoveryCode("owner", "AAAA-BBBB-CCCC", "newpass1"));
        Assert.Contains("no recovery code", ex.Message);
    }

    [Fact]
    public void Older_database_gets_the_new_column()
    {
        using var t = new TestDb();
        using (var db = t.Db.Create())
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRaw(db.Database,
                "ALTER TABLE \"Shops\" DROP COLUMN \"RecoveryCodeHash\"; DROP TABLE \"SchemaInfo\"");
        t.Db.EnsureCreated();
        Assert.False(new AuthService(t.Db).HasRecoveryCode(t.Shop.Id));
        Assert.NotEmpty(new AuthService(t.Db).GenerateRecoveryCode(t.Shop.Id));
    }
}

public class SampleDataTests
{
    [Theory]
    [InlineData(ShopTemplates.Jewelry)]
    [InlineData(ShopTemplates.Clothing)]
    [InlineData(ShopTemplates.Grocery)]
    [InlineData(ShopTemplates.General)]
    public void Sample_data_loads_once_for_every_template(string template)
    {
        using var t = new TestDb(template);
        var sample = new SampleDataService(t.Db);
        var count = sample.Load(t.Shop.Id, t.Owner.Id);
        Assert.True(count >= 6);
        Assert.True(sample.HasSampleData(t.Shop.Id));

        var rows = new ProductService(t.Db).Search(t.Shop.Id);
        Assert.Equal(count, rows.Count);
        Assert.All(rows, r => Assert.True(r.Stock >= 0));
        Assert.Equal(3, new TxnService(t.Db).List(t.Shop.Id, DateTime.Today.AddDays(-30), DateTime.Today, TxnType.Sale).Count);

        Assert.Equal(0, sample.Load(t.Shop.Id, t.Owner.Id)); // second run adds nothing
    }
}

public class UpgradeTests
{
    [Fact]
    public void New_database_starts_at_latest_version()
    {
        using var t = new TestDb();
        Assert.Equal(Inventory.Core.Data.Database.LatestVersion, t.Db.GetSchemaVersion());
    }

    [Fact]
    public void Old_database_is_backed_up_and_upgraded_without_losing_records()
    {
        using var t = new TestDb();
        var p = new ProductService(t.Db).Save(new Product { ShopId = t.Shop.Id, Name = "Old ring", SalePrice = 10 },
            RequiredJewelryFields(t));
        // Make it look like a database from before versioning existed.
        using (var db = t.Db.Create())
        {
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRaw(db.Database, "DROP TABLE \"SchemaInfo\"");
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRaw(db.Database, "ALTER TABLE \"Shops\" DROP COLUMN \"RecoveryCodeHash\"");
        }
        if (Directory.Exists(t.Db.BackupFolder)) Directory.Delete(t.Db.BackupFolder, true);

        t.Db.EnsureCreated();

        Assert.Equal(Inventory.Core.Data.Database.LatestVersion, t.Db.GetSchemaVersion());
        Assert.Single(Directory.GetFiles(t.Db.BackupFolder, "before-upgrade-v0-*.db"));
        Assert.Equal("Old ring", new ProductService(t.Db).Get(p.Id)!.Name);
        Assert.NotEmpty(new AuthService(t.Db).GenerateRecoveryCode(t.Shop.Id));

        // Running again changes nothing and takes no new backup.
        t.Db.EnsureCreated();
        Assert.Single(Directory.GetFiles(t.Db.BackupFolder));
    }

    [Fact]
    public void Daily_backup_runs_once_a_day_and_keeps_the_newest()
    {
        using var t = new TestDb();
        {
            for (var d = 0; d < 5; d++) Assert.NotNull(t.Db.DailyBackup(new DateTime(2026, 1, 1).AddDays(d), keep: 3));
            Assert.Null(t.Db.DailyBackup(new DateTime(2026, 1, 5), keep: 3));
            var files = Directory.GetFiles(t.Db.BackupFolder, "daily-*.db").Select(Path.GetFileName).OrderBy(f => f).ToList();
            Assert.Equal(new[] { "daily-2026-01-03.db", "daily-2026-01-04.db", "daily-2026-01-05.db" }, files);
        }
    }

    private static Dictionary<int, string> RequiredJewelryFields(TestDb t)
    {
        var f = new ShopService(t.Db).GetFields(t.Shop.Id);
        return new()
        {
            [f.Single(x => x.Name == "Metal").Id] = "Gold",
            [f.Single(x => x.Name == "Purity").Id] = "22K",
            [f.Single(x => x.Role == CustomFieldRole.PricingWeight).Id] = "2",
        };
    }
}
