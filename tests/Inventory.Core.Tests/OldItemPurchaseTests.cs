using Inventory.Core.Data;
using Inventory.Core.Models;
using Inventory.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Tests;

/// <summary>How the value of one old item is worked out.</summary>
public class OldItemInputTests
{
    [Fact]
    public void Value_is_net_weight_times_rate_less_the_deduction()
    {
        var o = new OldItemInput { GrossWeight = 12.5m, LessWeight = 0.5m, Rate = 6000, DeductionPercent = 5 };
        Assert.Equal(12m, o.NetWeight);
        Assert.Equal(68400m, o.Value);
        Assert.False(o.IsValueTyped);
    }

    [Theory]
    [InlineData(1, 0.125, 0, 0.13)]   // half a paisa goes up, not to the even number
    [InlineData(1, 0.135, 0, 0.14)]
    [InlineData(3.333, 6543.21, 2.5, 21263.31)]
    [InlineData(10, 100, 100, 0)]
    public void Value_is_rounded_to_paise_away_from_zero(decimal net, decimal rate, decimal deduction, decimal expected) =>
        Assert.Equal(expected, OldItemInput.Calculate(net, rate, deduction));

    [Fact]
    public void Value_can_be_typed_without_any_weight()
    {
        var o = new OldItemInput { Description = "Old ring", Value = 5000.005m };
        Assert.Equal(5000.01m, o.Value);
        Assert.True(o.IsValueTyped);
        o.Validate();
    }

    public static TheoryData<string> Edits => new() { "gross", "less", "rate", "deduction" };

    [Theory]
    [MemberData(nameof(Edits))]
    public void Typed_value_wins_until_weight_rate_or_deduction_is_changed(string edited)
    {
        var o = new OldItemInput { GrossWeight = 10, LessWeight = 1, Rate = 100, DeductionPercent = 10 };
        Assert.Equal(810m, o.Value);
        o.Value = 800;
        o.GrossWeight = 10; // the same number again is not a change
        o.Description = "Bangle";
        Assert.Equal(800m, o.Value);

        decimal expected;
        switch (edited)
        {
            case "gross": o.GrossWeight = 11; expected = 900; break;
            case "less": o.LessWeight = 0; expected = 900; break;
            case "rate": o.Rate = 200; expected = 1620; break;
            default: o.DeductionPercent = 0; expected = 900; break;
        }
        Assert.Equal(expected, o.Value);
        Assert.False(o.IsValueTyped);
    }

    [Fact]
    public void Adding_only_a_weight_keeps_a_typed_value_and_removing_the_rate_clears_a_calculated_one()
    {
        var typed = new OldItemInput { Value = 5000 };
        typed.GrossWeight = 8;
        Assert.Equal(5000m, typed.Value);

        var calculated = new OldItemInput { GrossWeight = 8, Rate = 100 };
        calculated.Rate = 0;
        Assert.Equal(0m, calculated.Value);
    }

    [Fact]
    public void Impossible_numbers_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new OldItemInput { GrossWeight = 1, LessWeight = 2 }.Validate());
        Assert.Throws<ArgumentException>(() => new OldItemInput { GrossWeight = -1 }.Validate());
        Assert.Throws<ArgumentException>(() => new OldItemInput { Rate = -1 }.Validate());
        Assert.Throws<ArgumentException>(() => new OldItemInput { DeductionPercent = 100.01m }.Validate());
        Assert.Throws<ArgumentException>(() => new OldItemInput { DeductionPercent = -1 }.Validate());
        Assert.Throws<ArgumentException>(() => new OldItemInput { Value = -1 }.Validate());
    }
}

/// <summary>Old items in exchange on a sale (money going either way) and bought for money with no sale.</summary>
public sealed class OldItemPurchaseTests : IDisposable
{
    private readonly TestDb _t = new(ShopTemplates.General);
    private readonly TxnService _txns;
    private readonly Product _product;
    private readonly Party _customer;
    private readonly Party _supplier;

    public OldItemPurchaseTests()
    {
        _txns = new TxnService(_t.Db);
        var parties = new PartyService(_t.Db);
        _customer = parties.Save(new Party { ShopId = _t.Shop.Id, Type = PartyType.Customer, Name = "Meena" });
        _supplier = parties.Save(new Party { ShopId = _t.Shop.Id, Type = PartyType.Supplier, Name = "Wholesaler" });
        _product = new ProductService(_t.Db).Save(
            new Product { ShopId = _t.Shop.Id, Name = "Chain", CostPrice = 800, SalePrice = 1000 }, new Dictionary<int, string>());
        _txns.Save(_t.Shop.Id, _t.Owner.Id, new TxnInput
        {
            Type = TxnType.Purchase, PaidAmount = 80000, Lines = { new() { ProductId = _product.Id, Qty = 100, Rate = 800 } }
        });
    }

    public void Dispose() => _t.Dispose();

    private Txn Save(TxnInput input) => _txns.Get(_txns.Save(_t.Shop.Id, _t.Owner.Id, input).Id)!;
    private string Rejected(TxnInput input)
    {
        var before = _txns.List(_t.Shop.Id, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1), null, "").Count;
        var message = Assert.Throws<ArgumentException>(() => _txns.Save(_t.Shop.Id, _t.Owner.Id, input)).Message;
        Assert.Equal(before, _txns.List(_t.Shop.Id, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1), null, "").Count);
        return message;
    }
    private decimal Stock => new ProductService(_t.Db).GetStock(_product.Id);
    private DashboardSummary Dashboard => new ReportService(_t.Db).GetDashboard(_t.Shop.Id, DateTime.Now);

    /// <summary>One item at 1,000 less a bill discount of 200 = 800, + 25% tax = 1,000.</summary>
    private TxnInput Sale(decimal oldItem, decimal paid, bool customer = true) => new()
    {
        Type = TxnType.Sale, BillDiscount = 200, OldItemValue = oldItem, PaidAmount = paid, PartyId = customer ? _customer.Id : null,
        Lines = { new() { ProductId = _product.Id, Qty = 1, Rate = 1000, TaxRate = 25 } }
    };

    private TxnInput Purchase(decimal paid, bool customer = true, params decimal[] values) => new()
    {
        Type = TxnType.OldItemPurchase, PaidAmount = paid, PartyId = customer ? _customer.Id : null,
        OldItems = values.Select(v => new OldItemInput { Description = "Old ring", Value = v }).ToList()
    };

    // ---- exchange on a sale ----

    /// <summary>Old item below, equal to and above the 1,000 bill, or none; settled in full, in part or not at all.</summary>
    [Theory]
    //          old   paid    net   balance  customer owes  shop owes
    [InlineData(0, 1000, 1000, 0, 0, 0)]
    [InlineData(0, 400, 1000, 600, 600, 0)]
    [InlineData(0, 0, 1000, 1000, 1000, 0)]
    [InlineData(400, 600, 600, 0, 0, 0)]
    [InlineData(400, 250, 600, 350, 350, 0)]
    [InlineData(400, 0, 600, 600, 600, 0)]
    [InlineData(1000, 0, 0, 0, 0, 0)]
    [InlineData(1500, -500, -500, 0, 0, 0)]
    [InlineData(1500, -200, -500, -300, 0, 300)]
    [InlineData(1500, 0, -500, -500, 0, 500)]
    [InlineData(1000.01, 0, -0.01, -0.01, 0, 0.01)]
    public void Sale_balances_in_both_directions(decimal old, decimal paid, decimal net, decimal balance, decimal customerOwes, decimal shopOwes)
    {
        var s = Save(Sale(old, paid));
        Assert.Equal((1000m, 200m, 200m), (s.Total, s.Tax, s.Discount)); // the old item never changes the sale itself
        Assert.Equal((old, paid, net, balance), (s.OldItemValue, s.PaidAmount, s.NetPayable, s.Balance));
        Assert.Equal((customerOwes, shopOwes), (s.OwedByCustomer, s.OwedToCustomer));
        Assert.Equal(99m, Stock);
        var d = Dashboard;
        Assert.Equal((1000m, customerOwes, shopOwes), (d.TodaySales, d.ReceivableBalance, d.PayableToCustomers));
    }

    [Theory]
    [InlineData(400, -1, "nothing to pay to the customer")]
    [InlineData(400, 600.01, "more than the net payable")]
    [InlineData(1000, 1, "more than the net payable")]
    [InlineData(1000, -1, "nothing to pay to the customer")]
    [InlineData(1500, 1, "no money is received")]
    [InlineData(1500, -500.01, "more than what is payable")]
    [InlineData(0, -1, "cannot be negative")]
    public void Money_in_the_wrong_direction_or_above_the_difference_is_rejected(decimal old, decimal paid, string message)
    {
        Assert.Contains(message, Rejected(Sale(old, paid)));
        Assert.Equal(100m, Stock);
    }

    [Fact]
    public void Plain_sale_may_still_be_overpaid()
    {
        var s = Save(Sale(0, 1200));
        Assert.Equal(-200m, s.Balance);
        Assert.Equal((0m, 0m), (s.OwedByCustomer, s.OwedToCustomer));
    }

    [Fact]
    public void Money_owed_to_a_customer_needs_the_customer()
    {
        Assert.Contains("Pick a customer", Rejected(Sale(1500, -200, customer: false)));
        Assert.Null(Save(Sale(1500, -500, customer: false)).PartyId);
        Assert.Null(Save(Sale(1000, 0, customer: false)).PartyId);
    }

    [Theory]
    [InlineData(TxnType.Sale, 600, true, 100, true)]
    [InlineData(TxnType.Sale, 600, false, 100, true)]
    [InlineData(TxnType.Sale, 600, true, 600, false)]
    [InlineData(TxnType.Sale, 0, true, 0, false)]
    [InlineData(TxnType.Sale, -500, true, -100, true)]
    [InlineData(TxnType.Sale, -500, true, -500, false)]
    [InlineData(TxnType.Sale, 600, false, 700, false)]
    [InlineData(TxnType.OldItemPurchase, 600, true, 0, true)]
    [InlineData(TxnType.OldItemPurchase, 600, true, 600, false)]
    [InlineData(TxnType.Purchase, 600, false, 0, false)]
    public void Customer_is_needed_exactly_when_something_stays_unpaid(TxnType type, decimal net, bool oldItem, decimal paid, bool needed) =>
        Assert.Equal(needed, TxnService.CustomerNeeded(type, net, oldItem, paid) != null);

    [Fact]
    public void Several_old_items_with_item_discount_bill_discount_and_tax()
    {
        // 2 × 1,000 − 100 = 1,900; − 57 = 1,843; + 3% (55.29) = 1,898.29. Old: 1,800 + 1,200 = 3,000.
        var s = Save(new TxnInput
        {
            Type = TxnType.Sale, BillDiscount = 57, OldItemValue = 1, PartyId = _customer.Id, PaidAmount = -600,
            Lines = { new() { ProductId = _product.Id, Qty = 2, Rate = 1000, Discount = 100, TaxRate = 3 } },
            OldItems =
            {
                new() { Description = " Chain ", Metal = "Gold", Purity = "22K", GrossWeight = 10.5m, LessWeight = 0.5m, Rate = 200, DeductionPercent = 10 },
                new() { Description = "Coins", Metal = "Silver", Value = 1200 }
            }
        });
        Assert.Equal((1898.29m, 55.29m, 3000m, -1101.71m, -501.71m), (s.Total, s.Tax, s.OldItemValue, s.NetPayable, s.Balance));
        Assert.Equal(2, s.OldItems.Count);
        var chain = s.OldItems.Single(o => o.Metal == "Gold");
        Assert.Equal(("Chain", "22K", 10.5m, 0.5m, 10m), (chain.Description, chain.Purity, chain.GrossWeight, chain.LessWeight, chain.NetWeight));
        Assert.Equal((200m, 10m, 1800m), (chain.Rate, chain.DeductionPercent, chain.Value));
    }

    [Fact]
    public void Old_item_without_a_new_item_points_to_old_item_purchase()
    {
        var input = Sale(500, 0);
        input.Lines.Clear();
        Assert.Contains("Old item purchase", Rejected(input));
    }

    [Fact]
    public void Old_item_rows_are_refused_on_other_bills()
    {
        foreach (var type in new[] { TxnType.Purchase, TxnType.SaleReturn, TxnType.PurchaseReturn, TxnType.Adjustment })
        {
            var input = Sale(0, 0);
            input.Type = type;
            input.PartyId = null;
            input.OldItems.Add(new() { Description = "Ring", Value = 10 });
            Assert.Contains("only be entered on a sale", Rejected(input));
        }
    }

    // ---- old item purchase ----

    [Theory]
    [InlineData(3000, 0)]
    [InlineData(1000, 2000)]
    [InlineData(0, 3000)]
    public void Purchase_paid_in_full_in_part_or_not_at_all(decimal paid, decimal owed)
    {
        var p = Save(Purchase(paid, true, 1800, 1200));
        Assert.Equal((3000m, 3000m, 0m, 0m), (p.Total, p.Subtotal, p.Tax, p.Discount));
        Assert.Equal((3000m, paid, owed), (p.NetPayable, p.PaidAmount, p.Balance));
        Assert.Equal((0m, owed), (p.OwedByCustomer, p.OwedToCustomer));
        Assert.Empty(p.Lines);
        Assert.Equal(2, p.OldItems.Count);
        Assert.Equal(100m, Stock);
        var d = Dashboard;
        Assert.Equal((0m, 0, 0m, owed), (d.TodaySales, d.TodayBills, d.ReceivableBalance, d.PayableToCustomers));
    }

    [Fact]
    public void Purchase_checks_its_input()
    {
        Assert.Contains("at least one old item", Rejected(Purchase(0)));
        Assert.Contains("at least one old item", Rejected(Purchase(0, true, 0m)));
        Assert.Contains("cannot be negative", Rejected(Purchase(-1, true, 100)));
        Assert.Contains("more than the value", Rejected(Purchase(100.01m, true, 100)));
        Assert.Contains("Pick a customer", Rejected(Purchase(50, false, 100)));
        Assert.Null(Save(Purchase(100, false, 100)).PartyId);

        var fromSupplier = Purchase(100, true, 100);
        fromSupplier.PartyId = _supplier.Id;
        Assert.Contains("not a supplier", Rejected(fromSupplier));
        var withProduct = Purchase(100, true, 100);
        withProduct.Lines.Add(new() { ProductId = _product.Id, Qty = 1, Rate = 1 });
        Assert.Contains("cannot have products", Rejected(withProduct));
    }

    [Fact]
    public void Purchases_have_their_own_numbers()
    {
        Assert.Equal("OP-000001", Save(Purchase(100, true, 100)).Number);
        var sale = Save(Sale(0, 1000));
        Assert.Equal("OP-000002", Save(Purchase(100, true, 100)).Number);
        Assert.DoesNotContain("OP", sale.Number);
        Assert.Equal(0, TxnService.StockDirection(TxnType.OldItemPurchase));
    }

    // ---- dashboard and history ----

    [Fact]
    public void Receivable_and_payable_are_never_set_off_against_each_other()
    {
        Save(Sale(400, 100));       // customer owes 500
        Save(Sale(0, 700));         // customer owes 300
        Save(Sale(1500, -100));     // shop owes 400
        Save(Purchase(50, true, 250)); // shop owes 200
        Save(Sale(0, 1100));        // overpaid plain sale: neither
        var d = Dashboard;
        Assert.Equal((800m, 600m), (d.ReceivableBalance, d.PayableToCustomers));
        Assert.Equal((4000m, 4), (d.TodaySales, d.TodayBills));
    }

    [Fact]
    public void History_keeps_old_item_purchases_apart()
    {
        Save(Sale(400, 600));
        Save(Sale(1500, -500));
        Save(Purchase(250, true, 250));
        List<Txn> List(TxnType? type) => _txns.List(_t.Shop.Id, DateTime.Today, DateTime.Today, type, "");
        Assert.Equal(new TxnListSummary(2000, 80000, 250, 1900), TxnService.Summarize(List(null)));
        Assert.Equal(250m, Assert.Single(List(TxnType.OldItemPurchase)).Total);
    }

    // ---- upgrades ----

    [Fact]
    public void Version_4_bills_with_only_an_old_item_price_stay_the_same()
    {
        var id = Save(Sale(400, 500)).Id;
        using (var db = _t.Db.Create())
        {
            db.Database.ExecuteSqlRaw("DROP TABLE \"OldItems\"");
            db.Database.ExecuteSqlRaw("UPDATE \"SchemaInfo\" SET \"Version\" = 4");
        }

        _t.Db.EnsureCreated();

        Assert.Equal(6, Database.LatestVersion);
        Assert.Equal(6, _t.Db.GetSchemaVersion());
        Assert.Single(Directory.GetFiles(_t.Db.BackupFolder, "before-upgrade-v4-to-v6-*.db"));
        var old = _txns.Get(id)!;
        Assert.Empty(old.OldItems);
        Assert.Equal((1000m, 400m, 600m, 500m, 100m), (old.Total, old.OldItemValue, old.NetPayable, old.PaidAmount, old.Balance));
        Assert.Equal((100m, 0m), (Dashboard.ReceivableBalance, Dashboard.PayableToCustomers));

        // The upgraded table works, and it is the same as in a new database.
        Assert.Single(Save(Purchase(100, true, 100)).OldItems);
        using var fresh = new TestDb();
        Assert.Equal(Columns(fresh.Db), Columns(_t.Db));
    }

    private static List<string> Columns(Database database)
    {
        using var db = database.Create();
        return db.Database.SqlQueryRaw<string>(
            "SELECT name || ' ' || type || ' ' || \"notnull\" || ' ' || pk AS Value FROM pragma_table_info('OldItems') ORDER BY cid").ToList()
            .OrderBy(c => c, StringComparer.Ordinal).ToList();
    }
}
