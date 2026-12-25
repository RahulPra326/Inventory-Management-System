using Inventory.Core.Data;
using Inventory.Core.Models;
using Inventory.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Tests;

/// <summary>Which rate an item gets.</summary>
public class RateBookTests
{
    private static RateBook Book(decimal other = 0) => new(new[]
    {
        new MetalRate { Metal = "Gold", Purity = "24K", Rate = 7000 }, new MetalRate { Metal = "Gold", Purity = "22K", Rate = 6400 },
        new MetalRate { Metal = "Gold", Purity = "20K" }, new MetalRate { Metal = "Gold", Purity = "18K", Rate = 5250 },
        new MetalRate { Metal = "Silver", Purity = "", Rate = 90 }
    }, other);

    private static Product Item(string? metal, string? purity, string weight = "10")
    {
        var p = new Product { Name = "Item", SalePrice = 999 };
        void Add(CustomFieldRole role, string? v) { if (v != null) p.FieldValues.Add(new() { FieldDef = new CustomFieldDef { Role = role }, Value = v }); }
        Add(CustomFieldRole.Metal, metal);
        Add(CustomFieldRole.Purity, purity);
        Add(CustomFieldRole.PricingWeight, weight);
        return p;
    }

    [Theory]
    [InlineData("Gold", "22K", 6400)]
    [InlineData("Gold", "18K", 5250)]
    [InlineData("gold ", " 22 k", 6400)]
    [InlineData("GOLD", "22 KT", 6400)]
    [InlineData("Gold", "22 Karat", 6400)]
    [InlineData("Silver", "18K", 90)]   // the silver chain marked 18K must never get the gold rate
    [InlineData("Silver", "925 Silver", 90)]
    [InlineData("Silver", null, 90)]
    public void Item_gets_the_rate_of_its_own_metal_and_purity(string metal, string? purity, decimal rate)
    {
        var need = Book().For(Item(metal, purity), PricingMode.RateBased)!;
        Assert.Equal(rate, need.Rate);
        Assert.False(need.IsMissing);
    }

    [Theory]
    [InlineData("Gold", "20K", "Gold 20K")]       // in the list but not entered: not taken from 22K or 18K
    [InlineData("Gold", "14K", "Gold 14K")]       // not in the list
    [InlineData("Platinum", "22K", "Platinum 22K")] // never gold's 22K
    [InlineData("Gold", "", "Gold")]
    public void Unknown_rate_is_missing_and_named(string metal, string purity, string label)
    {
        var need = Book(other: 500).For(Item(metal, purity), PricingMode.RateBased)!;
        Assert.True(need.IsMissing);
        Assert.Equal(label, need.Label);
    }

    [Fact]
    public void Exact_row_wins_over_the_metals_own_row_even_when_blank()
    {
        var book = new RateBook(new[] { new MetalRate { Metal = "Silver", Purity = "", Rate = 90 }, new MetalRate { Metal = "Silver", Purity = "925" } }, 0);
        Assert.True(book.Find("Silver", "925 Silver").IsMissing);
        Assert.Equal(90m, book.Find("Silver", "999").Rate);
    }

    [Fact]
    public void Items_without_a_metal_use_the_other_items_rate()
    {
        var need = Book(other: 151.5m).For(Item(null, null), PricingMode.RateBased)!;
        Assert.Equal(("Other items", 151.5m, false), (need.Label, need.Rate, need.IsMissing));
        Assert.False(Book().For(Item(null, null), PricingMode.RateBased)!.IsMissing); // falls back to the sale price, as before
    }

    [Fact]
    public void Fixed_price_shops_and_items_without_weight_need_no_rate()
    {
        Assert.Null(Book().For(Item("Gold", "22K"), PricingMode.FixedPrice));
        Assert.Null(Book().For(Item("Gold", "22K", "0"), PricingMode.RateBased));
    }

    [Fact]
    public void Changing_a_rate_affects_only_that_metal_and_purity()
    {
        var book = Book(other: 5);
        book.Set(book.Find("gold", "22 k"), 6500);
        Assert.Equal((6500m, 5250m, 7000m, 90m, 5m), (book.Find("Gold", "22K").Rate, book.Find("Gold", "18K").Rate,
            book.Find("Gold", "24K").Rate, book.Find("Silver", "").Rate, book.Other));
        Assert.Equal(new RateEdit("Gold", "22K", 6500), Assert.Single(book.Changes()));
        book.Set(book.Find("Gold", "22K"), 6400);
        Assert.Empty(book.Changes());
    }

    [Fact]
    public void Rate_entered_for_an_unlisted_purity_is_offered_for_saving_but_never_becomes_a_rate_for_all_gold()
    {
        var book = Book();
        book.Set(book.Find("Gold", "9K"), 2600);
        Assert.Equal(2600m, book.Find("Gold", "9k").Rate);
        Assert.Equal(new RateEdit("Gold", "9K", 2600), Assert.Single(book.Changes()));

        book.Set(book.Find("Gold", ""), 6000);
        Assert.Equal(6000m, book.Find("Gold", null).Rate);
        Assert.True(book.Find("Gold", "14K").IsMissing);
        Assert.Single(book.Changes());
    }

    [Fact]
    public void Item_without_a_rate_has_no_price_until_a_rate_or_a_price_is_entered()
    {
        var price = new LinePrice();
        price.SetRate(999);
        price.SetRateMissing();
        Assert.Equal((0m, true), (price.Rate, price.NeedsPrice));
        price.SetRate(4500);
        Assert.Equal((4500m, false, false), (price.Rate, price.NeedsPrice, price.HasWeight));
        price.SetRate(0);
        Assert.True(price.NeedsPrice); // taking the typed price away again leaves it without one

        price.SetRateMissing();
        price.Reprice(PricingService.GetBreakdown(Item("Gold", "22K"), PricingMode.RateBased, 6400));
        Assert.Equal((64000m, false), (price.Rate, price.NeedsPrice));
        price.SetRate(0);
        Assert.False(price.NeedsPrice);
    }

    [Fact]
    public void Making_percent_follows_the_new_rate_and_a_typed_amount_stays()
    {
        PriceBreakdown At(decimal rate) => PricingService.GetBreakdown(Item("Gold", "22K"), PricingMode.RateBased, rate)!;
        var percent = new LinePrice();
        percent.Reprice(At(6400));
        percent.SetPercent(10);
        percent.Reprice(At(6500));
        Assert.Equal((6500m, 71500m), (percent.Making, percent.Rate));

        var amount = new LinePrice();
        amount.Reprice(At(6400));
        amount.SetMaking(6400);
        amount.Reprice(At(6500));
        Assert.Equal((6400m, 71400m), (amount.Making, amount.Rate));
    }

    [Theory]
    [InlineData(100, 120, false)]
    [InlineData(100, 120.01, true)]
    [InlineData(100, 80, false)]
    [InlineData(100, 79.99, true)]
    [InlineData(0, 5000, false)]  // first entry
    [InlineData(100, 0, false)]   // cleared
    public void Change_of_more_than_20_percent_is_unusual(decimal old, decimal now, bool unusual) =>
        Assert.Equal(unusual, RateService.IsUnusualChange(old, now));
}

/// <summary>Saving rates, their history, rates on bills, and the upgrade.</summary>
public class RateServiceTests
{
    private static readonly string[] Defaults = { "Gold 24K", "Gold 22K", "Gold 20K", "Gold 18K", "Gold 14K", "Silver", "Other items" };

    private static Product Jewel(TestDb t, string metal, string purity, string weight, decimal making = 0)
    {
        var f = new ShopService(t.Db).GetFields(t.Shop.Id);
        var ps = new ProductService(t.Db);
        var p = ps.Save(new Product
        {
            ShopId = t.Shop.Id, Name = $"{metal} {purity}", SalePrice = 1, MakingType = making > 0 ? MakingChargeType.Percent : MakingChargeType.None, MakingValue = making
        }, new Dictionary<int, string>
        {
            [f.Single(x => x.Role == CustomFieldRole.Metal).Id] = metal, [f.Single(x => x.Role == CustomFieldRole.Purity).Id] = purity,
            [f.Single(x => x.Role == CustomFieldRole.PricingWeight).Id] = weight
        });
        new TxnService(t.Db).Save(t.Shop.Id, t.Owner.Id, new TxnInput { Type = TxnType.Purchase, Lines = { new() { ProductId = p.Id, Qty = 5, Rate = 1 } } });
        return ps.Get(p.Id)!;
    }

    [Fact]
    public void New_jewelry_shop_starts_with_blank_rates()
    {
        using var t = new TestDb();
        var list = new RateService(t.Db).List(t.Shop.Id);
        Assert.Equal(Defaults, list.Select(r => r.Label));
        Assert.All(list, r => Assert.Equal((0m, (DateTime?)null), (r.Rate, r.UpdatedAt)));
        Assert.Contains("20K", new ShopService(t.Db).GetFields(t.Shop.Id).Single(f => f.Role == CustomFieldRole.Purity).OptionList);
        Assert.False(new ShopService(t.Db).GetShop(t.Shop.Id).RatesNoticePending);
    }

    [Theory]
    [InlineData(ShopTemplates.General)]
    [InlineData(ShopTemplates.Clothing)]
    [InlineData(ShopTemplates.Grocery)]
    public void Other_store_types_have_no_metal_rates(string template)
    {
        using var t = new TestDb(template);
        Assert.True(Assert.Single(new RateService(t.Db).List(t.Shop.Id)).IsOther);
        new ShopService(t.Db).ApplyStoreType(t.Shop.Id, ShopTemplates.Jewelry);
        Assert.Equal(Defaults, new RateService(t.Db).List(t.Shop.Id).Select(r => r.Label));
    }

    [Fact]
    public void Shop_priced_by_weight_without_a_metal_field_only_has_the_single_rate()
    {
        using var t = new TestDb(ShopTemplates.General);
        var shops = new ShopService(t.Db);
        var shop = shops.GetShop(t.Shop.Id);
        shop.PricingMode = PricingMode.RateBased;
        shops.SaveShop(shop);
        var rates = new RateService(t.Db);
        rates.Save(t.Shop.Id, t.Owner.Id, new[] { new RateEdit("", "", 151.5m) });
        Assert.Equal(151.5m, Assert.Single(rates.List(t.Shop.Id)).Rate);
        Assert.Equal(151.5m, rates.GetBook(t.Shop.Id).Find("", "").Rate);

        shops.SaveField(new CustomFieldDef { ShopId = t.Shop.Id, Name = "Metal", Type = CustomFieldType.Text, Role = CustomFieldRole.Metal });
        Assert.Equal(Defaults, rates.List(t.Shop.Id).Select(r => r.Label));
    }

    [Fact]
    public void Staff_can_change_rates_and_every_change_is_kept()
    {
        using var t = new TestDb();
        var staff = new AuthService(t.Db).CreateUser(t.Shop.Id, "sita", "Sita", "secret123", UserRole.Staff);
        var rates = new RateService(t.Db);
        Assert.Equal(2, rates.Save(t.Shop.Id, t.Owner.Id, new[] { new RateEdit("Gold", "22K", 6400), new RateEdit("", "", 100) }));
        Assert.Equal(1, rates.Save(t.Shop.Id, staff.Id, new[] { new RateEdit("gold", "22 k", 6500), new RateEdit("", "", 100) }));

        var gold = rates.List(t.Shop.Id).Single(r => r.Label == "Gold 22K");
        Assert.Equal((6500m, "Sita", true), (gold.Rate, gold.UpdatedBy, gold.UpdatedOn(DateTime.Today)));
        Assert.Equal((100m, "Owner"), (rates.List(t.Shop.Id).Last().Rate, rates.List(t.Shop.Id).Last().UpdatedBy));
        var history = rates.History(t.Shop.Id);
        Assert.Equal(3, history.Count);
        Assert.Equal(("Gold", "22K", 6400m, 6500m, staff.Id), (history[0].Metal, history[0].Purity, history[0].OldRate, history[0].NewRate, history[0].UserId));
        Assert.Throws<ArgumentException>(() => rates.Save(t.Shop.Id, staff.Id, new[] { new RateEdit("Gold", "22K", -1) }));
        Assert.Equal(3, rates.History(t.Shop.Id).Count);
    }

    [Fact]
    public void Saving_shop_details_from_an_older_copy_does_not_put_an_earlier_rate_back()
    {
        using var t = new TestDb();
        var shops = new ShopService(t.Db);
        var copy = shops.GetShop(t.Shop.Id);
        new RateService(t.Db).Save(t.Shop.Id, t.Owner.Id, new[] { new RateEdit("", "", 200) });
        copy.Phone = "12345";
        shops.SaveShop(copy);
        Assert.Equal((200m, "12345"), (shops.GetShop(t.Shop.Id).CurrentRate, shops.GetShop(t.Shop.Id).Phone));
    }

    [Fact]
    public void Rows_can_be_added_and_removed()
    {
        using var t = new TestDb();
        var rates = new RateService(t.Db);
        rates.AddRow(t.Shop.Id, " Silver ", "925 Silver");
        Assert.Throws<InvalidOperationException>(() => rates.AddRow(t.Shop.Id, "silver", "925"));
        Assert.Throws<InvalidOperationException>(() => rates.AddRow(t.Shop.Id, "GOLD", "22k"));
        Assert.Throws<ArgumentException>(() => rates.AddRow(t.Shop.Id, " ", "22K"));
        var row = rates.List(t.Shop.Id).Single(r => r.Label == "Silver 925 Silver");
        rates.RemoveRow(t.Shop.Id, row.Id);
        Assert.Equal(Defaults, rates.List(t.Shop.Id).Select(r => r.Label));
    }

    [Fact]
    public void Mixed_bill_keeps_each_items_own_rate()
    {
        using var t = new TestDb();
        var rates = new RateService(t.Db);
        rates.Save(t.Shop.Id, t.Owner.Id, new[] { new RateEdit("Gold", "22K", 6400), new RateEdit("Gold", "18K", 5250), new RateEdit("Silver", "", 90) });
        var book = rates.GetBook(t.Shop.Id);
        var items = new[] { Jewel(t, "Gold", "22K", "8", 10), Jewel(t, "Gold", "18K", "5"), Jewel(t, "Silver", "18K", "7.06") };
        TxnLineInput Line(Product p)
        {
            var need = book.For(p, PricingMode.RateBased)!;
            var b = PricingService.GetBreakdown(p, PricingMode.RateBased, need.Rate)!;
            return new() { ProductId = p.Id, Qty = 1, Rate = b.Rate, Weight = b.Weight, MakingCharge = b.Making, MakingPercent = b.MakingPercent, RatePerGram = need.Rate };
        }
        var ts = new TxnService(t.Db);
        var bill = ts.Get(ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput { Type = TxnType.Sale, PaidAmount = 1, Lines = items.Select(Line).ToList() }).Id)!;
        Assert.Equal(new[] { 6400m, 5250m, 90m }, bill.Lines.Select(l => l.RatePerGram));
        Assert.Equal(new[] { 56320m, 26250m, 635.4m }, bill.Lines.Select(l => l.Rate));

        // A later change of rate leaves the bill alone.
        rates.Save(t.Shop.Id, t.Owner.Id, new[] { new RateEdit("Gold", "22K", 9000) });
        Assert.Equal(83205.4m, ts.Get(bill.Id)!.Total);
    }

    [Fact]
    public void Metal_and_purity_roles_need_a_text_or_list_field_and_only_one_each()
    {
        using var t = new TestDb();
        var shops = new ShopService(t.Db);
        Assert.Throws<ArgumentException>(() => shops.SaveField(new CustomFieldDef { ShopId = t.Shop.Id, Name = "M", Type = CustomFieldType.Decimal, Role = CustomFieldRole.Metal }));
        Assert.Throws<InvalidOperationException>(() => shops.SaveField(new CustomFieldDef { ShopId = t.Shop.Id, Name = "M", Type = CustomFieldType.Text, Role = CustomFieldRole.Metal }));
    }

    /// <summary>Puts the database back to how an earlier version of the app left it.</summary>
    private static void Downgrade(TestDb t, int version, decimal rate)
    {
        using var db = t.Db.Create();
        void Sql(string s) => db.Database.ExecuteSqlRaw(s);
        Sql("DROP TABLE \"OldItems\"");
        Sql("DROP TABLE \"MetalRates\"");
        Sql("DROP TABLE \"RateChanges\"");
        Sql("ALTER TABLE \"Shops\" DROP COLUMN \"RatesNoticePending\"");
        Sql("ALTER TABLE \"TxnLines\" DROP COLUMN \"RatePerGram\"");
        Sql("UPDATE \"CustomFieldDefs\" SET \"Role\" = 0 WHERE \"Role\" IN (4, 5)");
        Sql("UPDATE \"CustomFieldDefs\" SET \"Options\" = '24K, 22 K,18K,14K,925 Silver' WHERE \"Name\" = 'Purity'");
        Sql("UPDATE \"CustomFieldDefs\" SET \"Name\" = ' METAL' WHERE \"Name\" = 'Metal'");
        Sql($"UPDATE \"Shops\" SET \"CurrentRate\" = '{rate.ToString(System.Globalization.CultureInfo.InvariantCulture)}'");
        if (version < 4)
        {
            Sql("ALTER TABLE \"Txns\" DROP COLUMN \"OldItemValue\"");
            Sql("ALTER TABLE \"TxnLines\" DROP COLUMN \"MakingPercent\"");
        }
        Sql($"UPDATE \"SchemaInfo\" SET \"Version\" = {version}");
    }

    [Theory]
    [InlineData(4)]
    [InlineData(3)]
    [InlineData(1)]
    public void Upgrade_adds_blank_rates_and_keeps_the_old_one_for_items_without_a_metal(int version)
    {
        using var t = new TestDb();
        var chain = Jewel(t, "Silver", "18K", "7.06");
        var ts = new TxnService(t.Db);
        var bill = ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = TxnType.Sale, RateUsed = 151.5m, PaidAmount = 1069.59m, Lines = { new() { ProductId = chain.Id, Qty = 1, Rate = 1069.59m, Weight = 7.06m } }
        }).Id;
        Downgrade(t, version, 151.5m);

        t.Db.EnsureCreated();

        Assert.Equal(Database.LatestVersion, t.Db.GetSchemaVersion());
        var shops = new ShopService(t.Db);
        Assert.Equal((151.5m, true), (shops.GetShop(t.Shop.Id).CurrentRate, shops.GetShop(t.Shop.Id).RatesNoticePending));
        var rates = new RateService(t.Db);
        var list = rates.List(t.Shop.Id);
        Assert.Equal(Defaults, list.Select(r => r.Label));
        Assert.All(list.Where(r => !r.IsOther), r => Assert.Equal(0m, r.Rate));
        Assert.Equal("24K, 22 K,20K,18K,14K,925 Silver", shops.GetFields(t.Shop.Id).Single(f => f.Role == CustomFieldRole.Purity).Options);
        Assert.Equal(" METAL", shops.GetFields(t.Shop.Id).Single(f => f.Role == CustomFieldRole.Metal).Name);
        var need = rates.GetBook(t.Shop.Id).For(new ProductService(t.Db).Get(chain.Id)!, PricingMode.RateBased)!;
        Assert.Equal(("Silver", true), (need.Label, need.IsMissing));

        var old = ts.Get(bill)!;
        Assert.Equal((151.5m, 1069.59m, 0m, 0m), (old.RateUsed, old.Total, old.Balance, old.Lines.Single().RatePerGram));

        rates.DismissNotice(t.Shop.Id);
        Assert.False(shops.GetShop(t.Shop.Id).RatesNoticePending);
    }

    [Fact]
    public void Upgrade_leaves_other_store_types_alone_and_gives_the_same_tables_as_a_new_database()
    {
        using var t = new TestDb(ShopTemplates.Clothing);
        new ShopService(t.Db).SaveField(new CustomFieldDef { ShopId = t.Shop.Id, Name = "Metal", Type = CustomFieldType.Text });
        var before = Schema(t.Db);
        Downgrade(t, 4, 0);
        t.Db.EnsureCreated();
        Assert.True(Assert.Single(new RateService(t.Db).List(t.Shop.Id)).IsOther);
        Assert.False(new ShopService(t.Db).GetShop(t.Shop.Id).RatesNoticePending);
        Assert.All(new ShopService(t.Db).GetFields(t.Shop.Id), f => Assert.Equal(CustomFieldRole.None, f.Role));
        Assert.Equal(before, Schema(t.Db));
    }

    private static List<string> Schema(Database database)
    {
        using var db = database.Create();
#pragma warning disable EF1002 // fixed table names
        return new[] { "OldItems", "MetalRates", "RateChanges", "Shops", "TxnLines" }.SelectMany(table => db.Database.SqlQueryRaw<string>(
            $"SELECT '{table} ' || name || ' ' || type || ' ' || \"notnull\" || ' ' || pk AS Value FROM pragma_table_info('{table}')").ToList())
            .OrderBy(c => c, StringComparer.Ordinal).ToList();
#pragma warning restore EF1002
    }
}
