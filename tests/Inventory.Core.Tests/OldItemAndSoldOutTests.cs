using Inventory.Core.Data;
using Inventory.Core.Models;
using Inventory.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Tests;

/// <summary>Old jewellery taken in exchange on a sale.</summary>
public class OldItemTests
{
    private static Product StockedProduct(TestDb t, decimal qty = 10, string sku = "")
    {
        var p = new ProductService(t.Db).Save(
            new Product { ShopId = t.Shop.Id, Name = "Chain", Sku = sku, CostPrice = 800, SalePrice = 1000 }, new Dictionary<int, string>());
        new TxnService(t.Db).Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = TxnType.Purchase, PaidAmount = qty * 800, Lines = { new() { ProductId = p.Id, Qty = qty, Rate = 800 } }
        });
        return p;
    }

    /// <summary>One item at 1,000 less a bill discount of 200 = 800, + 25% tax = 1,000.</summary>
    private static TxnInput Sale(int productId, decimal oldItem, decimal paid, TxnType type = TxnType.Sale) => new()
    {
        Type = type, BillDiscount = 200, OldItemValue = oldItem, PaidAmount = paid,
        Lines = { new() { ProductId = productId, Qty = 1, Rate = 1000, TaxRate = 25 } }
    };

    [Fact]
    public void Old_item_comes_off_after_tax_and_discount()
    {
        var lines = new[] { new TxnLineInput { Qty = 1, Rate = 1000, TaxRate = 25 } };
        var without = TxnService.CalculateTotals(lines, 200);
        var with = TxnService.CalculateTotals(lines, 200, 400);

        Assert.Equal(200m, without.Tax);
        Assert.Equal(without.Tax, with.Tax);
        Assert.Equal(without.Subtotal, with.Subtotal);
        Assert.Equal(200m, with.Discount);
        Assert.Equal(1000m, with.Total);
        Assert.Equal(600m, with.NetPayable);
        Assert.Equal(without.Total, without.NetPayable);
    }

    [Fact]
    public void Old_item_is_saved_apart_from_discount_and_lowers_the_balance()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = StockedProduct(t);
        var ts = new TxnService(t.Db);
        var saved = ts.Get(ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 400.50m, paid: 500)).Id)!;

        Assert.Equal(400.50m, saved.OldItemValue);
        Assert.Equal(200m, saved.Discount);
        Assert.Equal(200m, saved.Tax);
        Assert.Equal(1000m, saved.Total);
        Assert.Equal(599.50m, saved.NetPayable);
        Assert.Equal(99.50m, saved.Balance);
    }

    [Fact]
    public void Receivable_drops_by_the_old_item_but_sales_figures_do_not()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = StockedProduct(t);
        var ts = new TxnService(t.Db);
        ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 400, paid: 500));
        ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 400, paid: 600));

        var d = new ReportService(t.Db).GetDashboard(t.Shop.Id, DateTime.Now);
        Assert.Equal(100m, d.ReceivableBalance);
        Assert.Equal(2000m, d.TodaySales);
        Assert.Equal(2000m, d.MonthSales);
    }

    [Fact]
    public void Old_item_may_cover_the_whole_bill_or_more()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = StockedProduct(t);
        var ts = new TxnService(t.Db);
        Assert.Equal(0m, ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 1000, paid: 0)).Balance);

        // Worth more than the bill: the shop pays the difference, and cannot take money as well.
        Assert.Equal(0m, ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 1000.01m, paid: -0.01m)).Balance);
        Assert.Throws<ArgumentException>(() => ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 1000.01m, paid: 1)));
        Assert.Equal(8m, new ProductService(t.Db).GetStock(p.Id)); // the refused bill moved no stock
    }

    [Fact]
    public void Negative_old_item_is_rejected()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = StockedProduct(t);
        var ex = Assert.Throws<ArgumentException>(() => new TxnService(t.Db).Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: -1, paid: 0)));
        Assert.Contains("cannot be negative", ex.Message);
    }

    [Theory]
    [InlineData(TxnType.Purchase)]
    [InlineData(TxnType.SaleReturn)]
    [InlineData(TxnType.PurchaseReturn)]
    [InlineData(TxnType.Adjustment)]
    public void Old_item_is_only_for_sales(TxnType type)
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = StockedProduct(t);
        var ex = Assert.Throws<ArgumentException>(() => new TxnService(t.Db).Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 100, paid: 0, type)));
        Assert.Contains("only be entered on a sale", ex.Message);
    }

    [Fact]
    public void Version_3_database_gets_the_column_and_old_bills_read_as_zero()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = StockedProduct(t);
        var ts = new TxnService(t.Db);
        var id = ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 0, paid: 900)).Id;
        using (var db = t.Db.Create())
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"Txns\" DROP COLUMN \"OldItemValue\"");
            db.Database.ExecuteSqlRaw("ALTER TABLE \"TxnLines\" DROP COLUMN \"MakingPercent\"");
            db.Database.ExecuteSqlRaw("DROP TABLE \"OldItems\"");
            db.Database.ExecuteSqlRaw("UPDATE \"SchemaInfo\" SET \"Version\" = 3");
        }

        t.Db.EnsureCreated();

        Assert.Equal(6, Database.LatestVersion);
        Assert.Equal(6, t.Db.GetSchemaVersion());
        Assert.Single(Directory.GetFiles(t.Db.BackupFolder, "before-upgrade-v3-to-v6-*.db"));
        var old = ts.Get(id)!;
        Assert.Equal(0m, old.OldItemValue);
        Assert.Equal(1000m, old.Total);
        Assert.Equal((0m, 1000m), (old.Lines.Single().MakingPercent, old.Lines.Single().LineTotal));
        Assert.Equal(100m, old.Balance);
        Assert.Equal(100m, new ReportService(t.Db).GetDashboard(t.Shop.Id, DateTime.Now).ReceivableBalance);
        Assert.Equal(250m, ts.Save(t.Shop.Id, t.Owner.Id, Sale(p.Id, oldItem: 250, paid: 750)).OldItemValue);
    }
}

/// <summary>Sold items with no stock left.</summary>
public class SoldOutTests
{
    private static Product NewProduct(TestDb t, string name, decimal reorder = 0) => new ProductService(t.Db).Save(
        new Product { ShopId = t.Shop.Id, Name = name, CostPrice = 50, SalePrice = 100, ReorderLevel = reorder }, new Dictionary<int, string>());

    private static void Move(TestDb t, TxnType type, int productId, decimal qty) =>
        new TxnService(t.Db).Save(t.Shop.Id, t.Owner.Id, new TxnInput
        {
            Type = type, Lines = { new() { ProductId = productId, Qty = qty, Rate = 50 } }
        });

    private static ProductStock Row(TestDb t, Product p) =>
        new ProductService(t.Db).Search(t.Shop.Id).Single(r => r.Product.Id == p.Id);

    [Fact]
    public void Only_items_that_were_sold_and_have_no_stock_are_sold_out()
    {
        using var t = new TestDb(ShopTemplates.General);
        var neverStocked = NewProduct(t, "Never stocked");
        var neverSold = NewProduct(t, "Never sold");
        Move(t, TxnType.Purchase, neverSold.Id, 1);
        Move(t, TxnType.Adjustment, neverSold.Id, -1); // lost, not sold
        var partlySold = NewProduct(t, "Partly sold");
        Move(t, TxnType.Purchase, partlySold.Id, 2);
        Move(t, TxnType.Sale, partlySold.Id, 1);
        var sold = NewProduct(t, "Sold");
        Move(t, TxnType.Purchase, sold.Id, 1);
        Move(t, TxnType.Sale, sold.Id, 1);

        Assert.False(Row(t, neverStocked).IsSoldOut);
        Assert.False(Row(t, neverSold).IsSoldOut);
        Assert.False(Row(t, partlySold).IsSoldOut);
        Assert.True(Row(t, sold).IsSoldOut);
    }

    [Fact]
    public void Returned_item_is_no_longer_sold_out()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = NewProduct(t, "Silver chain");
        Move(t, TxnType.Purchase, p.Id, 1);
        Move(t, TxnType.Sale, p.Id, 1);
        Assert.True(Row(t, p).IsSoldOut);
        Assert.Empty(new ProductService(t.Db).Search(t.Shop.Id, inStockOnly: true));

        Move(t, TxnType.SaleReturn, p.Id, 1);
        Assert.False(Row(t, p).IsSoldOut);
        Assert.Single(new ProductService(t.Db).Search(t.Shop.Id, inStockOnly: true));
    }

    [Fact]
    public void Sale_search_leaves_out_items_without_stock_and_other_searches_keep_them()
    {
        using var t = new TestDb(ShopTemplates.General);
        var inStock = NewProduct(t, "Chain A");
        Move(t, TxnType.Purchase, inStock.Id, 1);
        var sold = NewProduct(t, "Chain B", reorder: 1);
        Move(t, TxnType.Purchase, sold.Id, 1);
        Move(t, TxnType.Sale, sold.Id, 1);
        NewProduct(t, "Chain C"); // never stocked

        var ps = new ProductService(t.Db);
        Assert.Equal(inStock.Id, Assert.Single(ps.Search(t.Shop.Id, "chain", inStockOnly: true)).Product.Id);
        Assert.Equal(3, ps.Search(t.Shop.Id, "chain").Count);
        Assert.Equal(sold.Id, Assert.Single(ps.Search(t.Shop.Id, lowStockOnly: true)).Product.Id);
    }

    [Theory]
    [InlineData(ShopTemplates.Jewelry, false)]
    [InlineData(ShopTemplates.Grocery, true)]
    [InlineData(ShopTemplates.Clothing, true)]
    [InlineData(ShopTemplates.General, true)]
    public void Sold_out_items_start_hidden_only_for_jewellers(string template, bool shown)
    {
        using var t = new TestDb(template);
        Assert.Equal(shown, ProductService.ShowSoldOutByDefault(new ShopService(t.Db).GetShop(t.Shop.Id)));
    }

    [Fact]
    public void Making_charges_or_rate_pricing_alone_is_enough_to_hide_sold_out_items()
    {
        Assert.False(ProductService.ShowSoldOutByDefault(new Shop { UseMakingCharges = true }));
        Assert.False(ProductService.ShowSoldOutByDefault(new Shop { PricingMode = PricingMode.RateBased }));
    }
}
