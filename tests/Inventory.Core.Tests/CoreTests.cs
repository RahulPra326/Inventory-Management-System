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

    private static Dictionary<int, string> RingFields(TestDb t, string netWeight = "8.5")
    {
        var f = new ShopService(t.Db).GetFields(t.Shop.Id);
        return new()
        {
            [f.Single(x => x.Name == "Metal").Id] = "Gold",
            [f.Single(x => x.Name == "Purity").Id] = "22K",
            [f.Single(x => x.Role == CustomFieldRole.PricingWeight).Id] = netWeight,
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
        var ring = NewRing(t);
        ring.MakingType = MakingChargeType.Fixed;
        ring.MakingValue = 1500;
        var p = new ProductService(t.Db).Save(ring, RingFields(t, "10"));
        var loaded = new ProductService(t.Db).Get(p.Id)!;
        Assert.Equal(MakingChargeType.Fixed, loaded.MakingType);
        Assert.Equal(10m * 7000m + 1500m, PricingService.GetSaleRate(loaded, PricingMode.RateBased, 7000m));
        Assert.Equal(10m * 7000m, PricingService.GetSaleRate(loaded, PricingMode.RateBased, 7000m, useMaking: false));
        Assert.Equal(60000m, PricingService.GetSaleRate(loaded, PricingMode.FixedPrice, 7000m));
    }

    [Theory]
    [InlineData(MakingChargeType.PerGram, 450, 10 * 450)]      // 10 g × 450 per gram
    [InlineData(MakingChargeType.Percent, 12, 70000 * 0.12)]   // 12% of metal value 70,000
    [InlineData(MakingChargeType.Fixed, 2500, 2500)]
    [InlineData(MakingChargeType.None, 999, 0)]
    public void Making_charge_types(MakingChargeType type, double value, double expectedMaking)
    {
        using var t = new TestDb();
        var ring = NewRing(t);
        ring.MakingType = type;
        ring.MakingValue = (decimal)value;
        var p = new ProductService(t.Db).Save(ring, RingFields(t, "10"));
        var b = PricingService.GetBreakdown(new ProductService(t.Db).Get(p.Id)!, PricingMode.RateBased, 7000m)!;
        Assert.Equal(10m, b.Weight);
        Assert.Equal(70000m, b.MetalValue);
        Assert.Equal((decimal)expectedMaking, b.Making);
        Assert.Equal(70000m + (decimal)expectedMaking, b.Rate);
    }

    [Theory]
    [InlineData("450/g", MakingChargeType.PerGram, 450)]
    [InlineData("450 per gram", MakingChargeType.PerGram, 450)]
    [InlineData("12%", MakingChargeType.Percent, 12)]
    [InlineData("₹2,500", MakingChargeType.Fixed, 2500)]
    [InlineData("", MakingChargeType.None, 0)]
    [InlineData("0", MakingChargeType.None, 0)]
    public void Making_charge_text_is_understood(string text, MakingChargeType type, double value)
    {
        Assert.True(PricingService.TryParseMaking(text, out var t, out var v));
        Assert.Equal(type, t);
        Assert.Equal((decimal)value, v);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("150%")]
    [InlineData("-5")]
    public void Bad_making_charge_text_is_rejected(string text) =>
        Assert.False(PricingService.TryParseMaking(text, out _, out _));

    [Fact]
    public void Sale_keeps_weight_and_making_charge_on_the_bill_line()
    {
        using var t = new TestDb();
        var ring = NewRing(t);
        ring.MakingType = MakingChargeType.PerGram;
        ring.MakingValue = 500;
        var p = new ProductService(t.Db).Save(ring, RingFields(t, "10"));
        var ts = new TxnService(t.Db);
        ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput { Type = TxnType.Purchase, Lines = { new TxnLineInput { ProductId = p.Id, Qty = 1, Rate = 1 } } });
        var b = PricingService.GetBreakdown(new ProductService(t.Db).Get(p.Id)!, PricingMode.RateBased, 7000m)!;
        var sale = ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = TxnType.Sale, RateUsed = 7000, PaidAmount = 77250,
            Lines = { new TxnLineInput { ProductId = p.Id, Qty = 1, Rate = b.Rate, Weight = b.Weight, MakingCharge = b.Making, TaxRate = 3 } }
        });
        var line = ts.Get(sale.Id)!.Lines.Single();
        Assert.Equal(10m, line.Weight);
        Assert.Equal(5000m, line.MakingCharge);
        Assert.Equal(75000m, line.Rate);
        Assert.Equal(77250m, sale.Total); // 75,000 + 3% GST

        Assert.Throws<ArgumentException>(() => ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = TxnType.Sale, Lines = { new TxnLineInput { ProductId = p.Id, Qty = 1, Rate = 100, MakingCharge = 200 } }
        }));
    }

    [Fact]
    public void Making_charge_percent_over_100_is_rejected()
    {
        using var t = new TestDb();
        var ring = NewRing(t);
        ring.MakingType = MakingChargeType.Percent;
        ring.MakingValue = 120;
        Assert.Throws<ArgumentException>(() => new ProductService(t.Db).Save(ring, RingFields(t)));
    }

    [Fact]
    public void Totals_apply_line_discount_tax_and_bill_discount()
    {
        var totals = TxnService.CalculateTotals(new[]
        {
            new TxnLineInput { Qty = 2, Rate = 100, Discount = 20, TaxRate = 5 },  // 180, less 7.04 of the bill discount, + 8.65
            new TxnLineInput { Qty = 1, Rate = 50, TaxRate = 0 },                  // 50, less 1.96
        }, billDiscount: 9);
        Assert.Equal(230m, totals.Subtotal);
        Assert.Equal(8.65m, totals.Tax);
        Assert.Equal(229.65m, totals.Total);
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

public class StoreTypeTests
{
    [Fact]
    public void Jewelry_shop_gets_making_charges_and_rate_pricing()
    {
        using var t = new TestDb(ShopTemplates.Jewelry);
        var shop = new ShopService(t.Db).GetShop(t.Shop.Id);
        Assert.Equal(ShopTemplates.Jewelry, shop.StoreType);
        Assert.True(shop.UseMakingCharges);
        Assert.False(shop.TrackExpiry);
        Assert.Equal(PricingMode.RateBased, shop.PricingMode);
        Assert.Equal(MakingChargeType.PerGram, shop.DefaultMakingType);
        Assert.DoesNotContain(new ShopService(t.Db).GetFields(t.Shop.Id), f => f.Role == CustomFieldRole.MakingCharge);
    }

    [Fact]
    public void Kirana_shop_tracks_expiry_without_making_charges()
    {
        using var t = new TestDb(ShopTemplates.Grocery);
        var shop = new ShopService(t.Db).GetShop(t.Shop.Id);
        Assert.Equal(ShopTemplates.Grocery, shop.StoreType);
        Assert.False(shop.UseMakingCharges);
        Assert.True(shop.TrackExpiry);
        Assert.Equal(PricingMode.FixedPrice, shop.PricingMode);
        Assert.Contains(new ShopService(t.Db).GetFields(t.Shop.Id), f => f.Role == CustomFieldRole.ExpiryDate);
    }

    [Fact]
    public void Expiring_soon_lists_in_stock_items_soonest_first()
    {
        using var t = new TestDb(ShopTemplates.Grocery);
        new SampleDataService(t.Db).Load(t.Shop.Id, t.Owner.Id);
        var soon = new ProductService(t.Db).ExpiringSoon(t.Shop.Id, DateTime.Today, 30);
        var milk = Assert.Single(soon);
        Assert.Equal("Milk 500 ml", milk.Product.Name);
        Assert.Equal(3, milk.DaysLeft);
        Assert.Equal(2, new ProductService(t.Db).ExpiringSoon(t.Shop.Id, DateTime.Today, 100).Count);
    }

    [Fact]
    public void Changing_store_type_switches_features_and_adds_missing_fields_only()
    {
        using var t = new TestDb(ShopTemplates.General);
        var shops = new ShopService(t.Db);
        var (cats, fields) = shops.ApplyStoreType(t.Shop.Id, ShopTemplates.Jewelry);
        Assert.Equal(7, cats);
        Assert.Equal(6, fields);
        var shop = shops.GetShop(t.Shop.Id);
        Assert.True(shop.UseMakingCharges);
        Assert.Equal(PricingMode.RateBased, shop.PricingMode);
        Assert.All(shops.GetFields(t.Shop.Id), f => Assert.False(f.IsRequired));
        Assert.Contains(shops.GetFields(t.Shop.Id), f => f.Role == CustomFieldRole.PricingWeight);

        Assert.Equal((0, 0), shops.ApplyStoreType(t.Shop.Id, ShopTemplates.Jewelry)); // nothing twice
        shops.ApplyStoreType(t.Shop.Id, ShopTemplates.Grocery);
        shop = shops.GetShop(t.Shop.Id);
        Assert.False(shop.UseMakingCharges);
        Assert.True(shop.TrackExpiry);
        Assert.Equal(PricingMode.FixedPrice, shop.PricingMode);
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
    public void Old_making_charge_field_moves_to_the_product_when_upgrading()
    {
        using var t = new TestDb();
        var fieldsBefore = RequiredJewelryFields(t);
        var p = new ProductService(t.Db).Save(new Product { ShopId = t.Shop.Id, Name = "Old ring", SalePrice = 10 }, fieldsBefore);
        // Recreate a version-1 database: old "Making charge" field with a value, no store type columns.
        using (var db = t.Db.Create())
        {
            void Sql(string s) => Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRaw(db.Database, s);
            Sql($"INSERT INTO \"CustomFieldDefs\" (\"ShopId\", \"Name\", \"Type\", \"Options\", \"IsRequired\", \"ShowOnBill\", \"Role\", \"SortOrder\") VALUES ({t.Shop.Id}, 'Making charge', 2, '', 0, 0, 2, 9)");
            Sql($"INSERT INTO \"ProductFieldValues\" (\"ProductId\", \"FieldDefId\", \"Value\") VALUES ({p.Id}, last_insert_rowid(), '1,250')");
            foreach (var (table, col) in new[] { ("Shops", "StoreType"), ("Shops", "UseMakingCharges"), ("Shops", "TrackExpiry"),
                         ("Shops", "DefaultMakingType"), ("Shops", "DefaultMakingValue"), ("Products", "MakingType"),
                         ("Products", "MakingValue"), ("TxnLines", "Weight"), ("TxnLines", "MakingCharge") })
                Sql($"ALTER TABLE \"{table}\" DROP COLUMN \"{col}\"");
            Sql("UPDATE \"SchemaInfo\" SET \"Version\" = 1");
        }

        t.Db.EnsureCreated();

        Assert.Equal(Inventory.Core.Data.Database.LatestVersion, t.Db.GetSchemaVersion());
        var shop = new ShopService(t.Db).GetShop(t.Shop.Id);
        Assert.Equal(ShopTemplates.Jewelry, shop.StoreType);
        Assert.True(shop.UseMakingCharges);
        var loaded = new ProductService(t.Db).Get(p.Id)!;
        Assert.Equal(MakingChargeType.Fixed, loaded.MakingType);
        Assert.Equal(1250m, loaded.MakingValue);
        Assert.DoesNotContain(new ShopService(t.Db).GetFields(t.Shop.Id), f => f.Name == "Making charge");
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

public class MultiBusinessTests
{
    [Fact]
    public void Two_businesses_can_use_the_same_username_and_sign_in_separately()
    {
        using var t = new TestDb();
        var auth = new AuthService(t.Db);
        var second = auth.CreateShop(new Shop { Name = "Corner Kirana" }, "owner", "Second owner", "other123", ShopTemplates.Grocery);

        Assert.Equal(new[] { "Corner Kirana", "Test Jewellers" }, auth.GetShops().Select(s => s.Name));
        Assert.Equal(t.Shop.Id, auth.Login(t.Shop.Id, "owner", "secret123")!.Value.shop.Id);
        Assert.Equal(second.Id, auth.Login(second.Id, "owner", "other123")!.Value.shop.Id);
        // Each business's password only works for that business.
        Assert.Null(auth.Login(t.Shop.Id, "owner", "other123"));
        Assert.Null(auth.Login(second.Id, "owner", "secret123"));
        // Without naming the business, the password decides which one.
        Assert.Equal(second.Id, auth.Login("owner", "other123")!.Value.shop.Id);
    }

    [Fact]
    public void Business_names_must_be_different()
    {
        using var t = new TestDb();
        var auth = new AuthService(t.Db);
        Assert.Throws<InvalidOperationException>(() =>
            auth.CreateShop(new Shop { Name = " test jewellers " }, "admin", "", "secret123", ShopTemplates.General));
        Assert.Single(auth.GetShops());
    }

    [Fact]
    public void Recovery_code_only_resets_the_chosen_business()
    {
        using var t = new TestDb();
        var auth = new AuthService(t.Db);
        var second = auth.CreateShop(new Shop { Name = "Corner Kirana" }, "owner", "", "other123", ShopTemplates.Grocery);
        var code = auth.GenerateRecoveryCode(second.Id);
        auth.GenerateRecoveryCode(t.Shop.Id);

        Assert.Throws<InvalidOperationException>(() => auth.ResetPasswordWithRecoveryCode("owner", code, "newpass1", t.Shop.Id));
        auth.ResetPasswordWithRecoveryCode("owner", code, "newpass1", second.Id);
        Assert.NotNull(auth.Login(second.Id, "owner", "newpass1"));
        Assert.NotNull(auth.Login(t.Shop.Id, "owner", "secret123"));
    }

    [Fact]
    public void Logo_is_saved_removed_and_kept_by_shop_settings()
    {
        using var t = new TestDb();
        var shops = new ShopService(t.Db);
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        shops.SetLogo(t.Shop.Id, png);
        var shop = shops.GetShop(t.Shop.Id);
        Assert.Equal(png, shop.Logo);

        shop.Phone = "12345";
        shops.SaveShop(shop);
        Assert.Equal(png, shops.GetShop(t.Shop.Id).Logo);

        shops.SetLogo(t.Shop.Id, null);
        Assert.Null(shops.GetShop(t.Shop.Id).Logo);
    }

    [Fact]
    public void Upgrade_adds_logo_column_to_older_database()
    {
        using var t = new TestDb();
        using (var db = t.Db.Create())
        {
            void Sql(string s) => Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRaw(db.Database, s);
            Sql("ALTER TABLE \"Shops\" DROP COLUMN \"Logo\"");
            Sql("UPDATE \"SchemaInfo\" SET \"Version\" = 2");
        }
        t.Db.EnsureCreated();
        Assert.Equal(Inventory.Core.Data.Database.LatestVersion, t.Db.GetSchemaVersion());
        new ShopService(t.Db).SetLogo(t.Shop.Id, new byte[] { 1, 2, 3 });
        Assert.Equal(new byte[] { 1, 2, 3 }, new ShopService(t.Db).GetShop(t.Shop.Id).Logo);
    }
}
