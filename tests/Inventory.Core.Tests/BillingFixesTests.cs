using Inventory.Core.Data;
using Inventory.Core.Models;
using Inventory.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Tests;

/// <summary>A shop with a customer, a supplier, a staff user and products in stock, for the billing tests.</summary>
public abstract class BillingTestBase : IDisposable
{
    protected readonly TestDb T;
    protected readonly TxnService Txns;
    protected readonly ReturnService Returns;
    protected readonly PaymentService Payments;
    protected readonly LedgerService Ledgers;
    protected readonly CancelService Cancels;
    protected readonly Party Customer;
    protected readonly Party Supplier;
    protected readonly User Staff;
    protected readonly Product Ring;
    protected readonly Product Coin;

    protected BillingTestBase(string gstin = TestDb.Gstin)
    {
        T = new TestDb(ShopTemplates.General, gstin);
        Txns = new TxnService(T.Db);
        Returns = new ReturnService(T.Db);
        Payments = new PaymentService(T.Db);
        Ledgers = new LedgerService(T.Db);
        Cancels = new CancelService(T.Db);
        var parties = new PartyService(T.Db);
        Customer = parties.Save(new Party { ShopId = ShopId, Type = PartyType.Customer, Name = "Meena", Phone = "98000" });
        Supplier = parties.Save(new Party { ShopId = ShopId, Type = PartyType.Supplier, Name = "Wholesaler" });
        Staff = new AuthService(T.Db).CreateUser(ShopId, "sita", "Sita", "secret123", UserRole.Staff);
        Ring = NewProduct("Ring");
        Coin = NewProduct("Coin");
        Save(new TxnInput
        {
            Type = TxnType.Purchase, PaidAmount = 200,
            Lines = { new() { ProductId = Ring.Id, Qty = 100, Rate = 1 }, new() { ProductId = Coin.Id, Qty = 100, Rate = 1 } }
        });
    }

    public void Dispose()
    {
        T.Dispose();
        GC.SuppressFinalize(this);
    }

    protected int ShopId => T.Shop.Id;
    protected Product NewProduct(string name) => new ProductService(T.Db).Save(
        new Product { ShopId = ShopId, Name = name, CostPrice = 1, SalePrice = 1000, TaxRate = 3 }, new Dictionary<int, string>());
    protected Txn Save(TxnInput input) => Get(Txns.Save(ShopId, T.Owner.Id, input).Id);
    protected Txn Get(int id) => Txns.Get(id)!;
    protected decimal Stock(Product p) => new ProductService(T.Db).GetStock(p.Id);
    protected DashboardSummary Dashboard => new ReportService(T.Db).GetDashboard(ShopId, DateTime.Now);
    protected Ledger Ledger(Party? p = null) => Ledgers.Get(ShopId, (p ?? Customer).Id, DateTime.Today.AddYears(-1), DateTime.Today);
    protected static TxnLineInput Line(Product p, decimal qty, decimal rate, decimal tax = 3, decimal discount = 0) =>
        new() { ProductId = p.Id, Qty = qty, Rate = rate, TaxRate = tax, Discount = discount };

    protected Txn Sale(decimal paid, decimal billDiscount = 0, decimal oldItem = 0, bool customer = true, DateTime? date = null, params TxnLineInput[] lines) => Save(new TxnInput
    {
        Type = TxnType.Sale, PaidAmount = paid, BillDiscount = billDiscount, OldItemValue = oldItem, PartyId = customer ? Customer.Id : null,
        Date = date ?? DateTime.Now, Lines = lines.ToList()
    });

    /// <summary>A sale of one untaxed ring.</summary>
    protected Txn Plain(decimal total, decimal paid, DateTime? date = null) => Sale(paid, date: date, lines: Line(Ring, 1, total, 0));

    protected Txn Return(Txn sale, decimal? reduce = null, decimal? refund = null, int? party = null, params (int line, decimal qty)[] items) =>
        Get(Returns.Save(ShopId, T.Owner.Id, new ReturnInput
        {
            OriginalTxnId = sale.Id, ReduceDue = reduce, Refund = refund, PartyId = party,
            Quantities = items.ToDictionary(i => sale.Lines[i.line].Id, i => i.qty)
        }).Id);

    protected Payment Pay(decimal amount, PaymentDirection direction = PaymentDirection.Received, Party? party = null, params (Txn bill, decimal part)[] split) =>
        Payments.Get(Payments.Save(ShopId, T.Owner.Id, new PaymentInput
        {
            PartyId = (party ?? Customer).Id, Direction = direction, Amount = amount, Allocations = split.ToDictionary(s => s.bill.Id, s => s.part)
        }).Id)!;

    /// <summary>The ledger, the dues list, the history and the dashboard must all say the same.</summary>
    protected void AssertDues(decimal owesShop, decimal owedByShop, Party? party = null)
    {
        var p = party ?? Customer;
        var dues = new PartyDues(owesShop, owedByShop);
        var ledger = Ledger(p);
        Assert.Equal(dues, ledger.DuesNow);
        Assert.Equal(owesShop - owedByShop, ledger.Closing);
        Assert.Equal(dues, Payments.Dues(ShopId).GetValueOrDefault(p.Id, new PartyDues(0, 0)));
        Assert.Equal(owesShop, Payments.OpenBills(ShopId, p.Id, PaymentDirection.Received).Sum(b => b.Due));
        Assert.Equal(owedByShop, Payments.OpenBills(ShopId, p.Id, PaymentDirection.PaidOut).Sum(b => b.Due));
        var history = Txns.List(ShopId, DateTime.Today.AddYears(-1), DateTime.Today).Where(t => t.PartyId == p.Id).ToList();
        Assert.Equal(owesShop - owedByShop, history.Sum(t => t.Due!.Current));
        Assert.All(history, t => Assert.Equal(t.Due, Get(t.Id).Due));
        if (p.Type != PartyType.Customer) return;
        Assert.Equal((owesShop, owedByShop), (Dashboard.ReceivableBalance, Dashboard.PayableToCustomers));
    }
}

public sealed class BillDiscountTests : BillingTestBase
{
    [Fact]
    public void Discount_comes_off_before_tax()
    {
        var t = TxnService.CalculateTotals(new[] { Line(Ring, 1, 100000) }, 5000);
        Assert.Equal((100000m, 5000m, 95000m, 2850m, 97850m), (t.Subtotal, t.Discount, t.Taxable, t.Tax, t.Total));
        var s = Sale(97850, 5000, lines: Line(Ring, 1, 100000));
        Assert.Equal((97850m, 2850m, 0m, BillFormat.Current), (s.Total, s.Tax, s.Balance, s.Format));
        Assert.Equal((5000m, 100000m, 97850m), (s.Lines[0].BillDiscount, s.Lines[0].Gross, s.Lines[0].LineTotal));
    }

    [Fact]
    public void Each_line_is_taxed_at_its_own_rate_on_its_share()
    {
        // 1,000 at 3%, 2,000 at 18%, 1,000 untaxed; 400 is shared 100 / 200 / 100.
        var s = Sale(0, 400, lines: new[] { Line(Ring, 1, 1000), Line(Coin, 2, 1000, 18), Line(Ring, 1, 1100, 0, discount: 100) });
        Assert.Equal(new[] { 100m, 200m, 100m }, s.Lines.Select(l => l.BillDiscount));
        Assert.Equal(new[] { 27m, 324m, 0m }, s.Lines.Select(l => l.TaxAmount));
        Assert.Equal((4000m, 400m, 351m, 3951m), (s.Subtotal, s.Discount, s.Tax, s.Total));
        Assert.Equal(s.Total, s.Lines.Sum(l => l.LineTotal));
    }

    [Fact]
    public void Last_line_with_an_amount_takes_the_rounding_difference()
    {
        Assert.Equal(new[] { 33.33m, 33.33m, 33.34m, 0m }, TxnService.Spread(100, new[] { 100m, 100, 100, 0 }));
        Assert.Equal(new[] { 0.67m, 0.67m, 0.66m }, TxnService.Spread(2, new[] { 5m, 5, 5 }));
        Assert.Equal(new[] { 0m, 0m }, TxnService.Spread(0, new[] { 5m, 5 }));
        Assert.Equal(new[] { 0m, 0m }, TxnService.Spread(5, new[] { 0m, 0 }));
    }

    [Fact]
    public void Shares_always_add_up_and_never_exceed_their_line()
    {
        var random = new Random(7);
        for (var n = 0; n < 3000; n++)
        {
            var amounts = Enumerable.Range(0, random.Next(1, 9)).Select(_ => random.Next(0, n % 2 == 0 ? 40 : 5000000) / 100m).ToList();
            var discount = Math.Round(amounts.Sum() * random.Next(0, 101) / 100m, 2);
            var shares = TxnService.Spread(discount, amounts);
            Assert.Equal(discount, shares.Sum());
            Assert.All(shares.Zip(amounts), x => Assert.InRange(x.First, 0m, x.Second));
        }
    }

    [Fact]
    public void Discount_may_be_the_whole_bill_but_not_more()
    {
        Assert.Equal((0m, 0m), (Sale(0, 1000, lines: Line(Ring, 1, 1000)).Total, Sale(0, 1000, lines: Line(Ring, 1, 1000)).Tax));
        Assert.Contains("larger than the bill", Assert.Throws<ArgumentException>(() => Sale(0, 1000.01m, lines: Line(Ring, 1, 1000))).Message);
        Assert.Throws<ArgumentException>(() => Sale(0, -1, lines: Line(Ring, 1, 1000)));
    }

    [Fact]
    public void Old_item_still_comes_off_after_tax()
    {
        var s = Sale(0, 5000, oldItem: 50000, lines: Line(Ring, 1, 100000));
        Assert.Equal((2850m, 97850m, 47850m), (s.Tax, s.Total, s.NetPayable));
    }
}

public sealed class GstTests : BillingTestBase
{
    public GstTests() : base(gstin: "") { }

    private Shop Shop => new ShopService(T.Db).GetShop(ShopId);

    [Fact]
    public void New_shop_is_registered_only_with_a_gstin()
    {
        Assert.False(Shop.GstRegistered);
        using var registered = new TestDb();
        Assert.True(new ShopService(registered.Db).GetShop(registered.Shop.Id).GstRegistered);
        var auth = new AuthService(T.Db);
        Assert.Throws<ArgumentException>(() => auth.CreateShop(new Shop { Name = "B", GstRegistered = true }, "b", "", "secret123", ShopTemplates.General));
        Assert.Throws<ArgumentException>(() => auth.CreateShop(new Shop { Name = "B", TaxNumber = "123" }, "b", "", "secret123", ShopTemplates.General));
        Assert.Single(auth.GetShops());
    }

    [Theory]
    [InlineData("27ABCDE1234F1Z5", null)]
    [InlineData(" 27abcde1234f1z5 ", null)]
    [InlineData("", "Enter the shop's GSTIN")]
    [InlineData("27ABCDE1234F1Z", "has 14")]
    [InlineData("27ABCDE1234F1Z55", "has 16")]
    [InlineData("2XABCDE1234F1Z5", "right format")]
    [InlineData("27ABCDE123451Z5", "right format")]
    [InlineData("27ABCDE1234F1X5", "right format")]
    public void Gstin_format_is_checked(string gstin, string? message)
    {
        if (message == null) Assert.Null(ShopService.GstinProblem(gstin));
        else Assert.Contains(message, ShopService.GstinProblem(gstin));
    }

    [Fact]
    public void Unregistered_shop_charges_no_tax_on_taxed_products_and_keeps_their_rates()
    {
        var s = Sale(950, 50, lines: Line(Ring, 1, 1000));
        Assert.Equal((950m, 0m, 0m, 0m), (s.Total, s.Tax, s.Lines[0].TaxRate, s.Lines[0].TaxAmount));
        Assert.Equal((false, ""), (s.GstRegistered, s.ShopTaxNumber));
        Assert.Equal(0m, Save(new TxnInput { Type = TxnType.SaleReturn, PaidAmount = 10, Lines = { Line(Ring, 1, 10) } }).Tax);
        Assert.Equal(3m, new ProductService(T.Db).Get(Ring.Id)!.TaxRate);

        new ShopService(T.Db).SetGst(ShopId, true, " 27abcde1234f1z5");
        Assert.Equal((true, TestDb.Gstin), (Shop.GstRegistered, Shop.TaxNumber));
        s = Sale(0, lines: Line(Ring, 1, 1000));
        Assert.Equal((30m, true, TestDb.Gstin), (s.Tax, s.GstRegistered, s.ShopTaxNumber));
    }

    [Fact]
    public void Suppliers_may_still_charge_tax()
    {
        Assert.Equal(30m, Save(new TxnInput { Type = TxnType.Purchase, Lines = { Line(Ring, 1, 1000) } }).Tax);
        Assert.Equal(30m, Save(new TxnInput { Type = TxnType.PurchaseReturn, Lines = { Line(Ring, 1, 1000) } }).Tax);
    }

    [Fact]
    public void Settings_check_the_gstin_only_when_registered()
    {
        var shops = new ShopService(T.Db);
        var shop = Shop;
        shop.TaxNumber = "wrong";
        shops.SaveShop(shop); // not registered: the text is kept but not used
        shop.GstRegistered = true;
        Assert.Throws<ArgumentException>(() => shops.SaveShop(shop));
        Assert.Throws<ArgumentException>(() => shops.SetGst(ShopId, true, ""));
        Assert.False(Shop.GstRegistered);
        shops.SetGst(ShopId, false, "");
        Assert.Equal("", Sale(0, lines: Line(Ring, 1, 10)).ShopTaxNumber);
    }

    [Fact]
    public void Unanswered_shop_is_taxed_as_before_until_the_owner_answers()
    {
        using (var db = T.Db.Create()) db.Database.ExecuteSqlRaw("UPDATE \"Shops\" SET \"GstRegistered\" = NULL");
        Assert.True(Shop.ChargesGst);
        var s = Sale(0, lines: Line(Ring, 1, 1000));
        Assert.Equal((30m, (bool?)null), (s.Tax, s.GstRegistered));

        var shop = Shop;
        new ShopService(T.Db).SaveShop(shop); // saving other details is not an answer
        Assert.Null(Shop.GstRegistered);
        shop.TaxNumber = TestDb.Gstin;
        new ShopService(T.Db).SaveShop(shop);
        Assert.True(Shop.GstRegistered);
    }

    [Theory]
    [InlineData(ShopTemplates.Jewelry)]
    [InlineData(ShopTemplates.Clothing)]
    public void Sample_data_of_an_unregistered_shop_has_no_tax_and_no_overpaid_bills(string template)
    {
        using var t = new TestDb(template, "");
        new SampleDataService(t.Db).Load(t.Shop.Id, t.Owner.Id);
        var sales = new TxnService(t.Db).List(t.Shop.Id, DateTime.Today.AddDays(-9), DateTime.Today, TxnType.Sale);
        Assert.Equal(3, sales.Count);
        Assert.All(sales, s => Assert.True(s.Tax == 0 && s.Balance >= 0));
    }
}

public sealed class ReturnFromBillTests : BillingTestBase
{
    /// <summary>3 rings at 333.33 less 10 item discount, and a coin at 18%; bill discount 100.</summary>
    private Txn MixedSale(decimal? paid = null, decimal oldItem = 0)
    {
        var lines = new[] { Line(Ring, 3, 333.33m, 3, 10), Line(Coin, 1, 499.99m, 18) };
        var total = TxnService.CalculateTotals(lines, 100, oldItem).NetPayable;
        return Sale(paid ?? total, 100, oldItem, lines: lines);
    }

    [Fact]
    public void Full_return_reverses_the_exact_amounts()
    {
        var s = MixedSale();
        var r = Return(s, items: new[] { (0, 3m), (1, 1m) });
        Assert.Equal((s.Subtotal, s.Discount, s.Tax, s.Total), (r.Subtotal, r.Discount, r.Tax, r.Total));
        Assert.Equal((s.Total, 0m, 0m), (r.PaidAmount, r.AdjustedAmount, r.Balance));
        Assert.Equal((s.Id, s.Number, Customer.Id), (r.OriginalTxnId, r.OriginalNumber, r.PartyId));
        Assert.Equal(s.Lines.Select(l => (int?)l.Id), r.Lines.Select(l => l.OriginalLineId));
        Assert.Equal((100m, 100m), (Stock(Ring), Stock(Coin)));
        Assert.Equal(0m, Dashboard.TodaySales);
        AssertDues(0, 0);
    }

    [Fact]
    public void Parts_add_up_to_the_exact_amounts()
    {
        var s = MixedSale();
        var parts = new[] { Return(s, items: (0, 1)), Return(s, items: (0, 1)), Return(s, items: new[] { (0, 1m), (1, 1m) }) };
        Assert.Equal((s.Subtotal, s.Discount, s.Tax, s.Total), (parts.Sum(p => p.Subtotal), parts.Sum(p => p.Discount), parts.Sum(p => p.Tax), parts.Sum(p => p.Total)));
        Assert.Equal(10m, parts.Sum(p => p.Lines[0].Discount));
        Assert.All(parts, p => Assert.Equal(333.33m, p.Lines[0].Rate));
        Assert.All(Returns.GetBill(ShopId, s.Id).Lines, l => Assert.Equal((0m, 0m), (l.Left, l.Rest.Total)));
    }

    [Fact]
    public void Any_split_of_any_bill_adds_up_and_no_part_is_negative()
    {
        var random = new Random(11);
        for (var n = 0; n < 2000; n++)
        {
            var sold = random.Next(1, 7);
            var gross = random.Next(0, n % 2 == 0 ? 200 : 1000000) / 100m;
            var share = n % 3 == 0 ? gross : Math.Round(gross * random.Next(0, 101) / 100m, 2);
            var whole = new ReturnAmounts(gross, random.Next(0, 500) / 100m, share, Math.Round((gross - share) * 0.03m, 2));
            var rest = whole;
            var done = 0m;
            while (done < sold)
            {
                var qty = random.Next(1, (int)(sold - done) + 1);
                var part = new ReturnableLine(new TxnLine(), sold, done, whole, rest, true).For(qty);
                Assert.True(part is { Gross: >= 0, BillDiscount: >= 0, Tax: >= 0, ItemDiscount: >= 0 } && part.BillDiscount <= part.Gross, $"{whole} {part}");
                rest -= part;
                done += qty;
            }
            Assert.Equal(ReturnAmounts.Zero, rest);
        }
    }

    [Fact]
    public void More_than_was_sold_less_earlier_returns_is_refused()
    {
        var s = MixedSale();
        Assert.Contains("at most 3", Assert.Throws<ArgumentException>(() => Return(s, items: (0, 3.5m))).Message);
        Return(s, items: (0, 2));
        Assert.Contains("2 already returned", Assert.Throws<ArgumentException>(() => Return(s, items: (0, 2))).Message);
        Return(s, items: (0, 1));
        Assert.Throws<ArgumentException>(() => Return(s, items: (0, 1)));
        Assert.Throws<ArgumentException>(() => Return(s));
        Assert.Throws<ArgumentException>(() => Return(s, items: (1, -1)));
        Assert.Equal((100m, 99m), (Stock(Ring), Stock(Coin)));
        Assert.Throws<InvalidOperationException>(() => Returns.GetBill(ShopId, Return(s, items: (1, 1)).Id)); // a return is not a sale
    }

    [Fact]
    public void Todays_price_and_gst_setting_do_not_matter()
    {
        var s = MixedSale();
        var shops = new ShopService(T.Db);
        shops.SetGst(ShopId, false, "");
        var p = new ProductService(T.Db).Get(Ring.Id)!;
        p.SalePrice = 99999;
        p.TaxRate = 12;
        new ProductService(T.Db).Save(p, new Dictionary<int, string>());
        var r = Return(s, items: new[] { (0, 3m), (1, 1m) });
        Assert.Equal((s.Total, s.Tax, true, TestDb.Gstin), (r.Total, r.Tax, r.GstRegistered, r.ShopTaxNumber));
    }

    [Fact]
    public void Weight_and_making_are_copied_from_the_bill()
    {
        var line = Line(Ring, 2, 75000);
        (line.Weight, line.RatePerGram, line.MakingCharge, line.MakingPercent) = (10, 7000, 5000, 7.14m);
        var r = Return(Sale(154500, lines: line), items: (0, 1)).Lines[0];
        Assert.Equal((75000m, 10m, 7000m, 5000m, 7.14m), (r.Rate, r.Weight, r.RatePerGram, r.MakingCharge, r.MakingPercent));
    }

    [Fact]
    public void Refund_first_lowers_what_is_unpaid()
    {
        var s = Sale(300, lines: Line(Ring, 2, 500, 0)); // 700 unpaid
        var first = Return(s, items: (0, 1));
        Assert.Equal((500m, 500m, 0m), (first.Total, first.AdjustedAmount, first.PaidAmount));
        AssertDues(200, 0);
        var second = Return(s, items: (0, 1));
        Assert.Equal((200m, 300m, 0m), (second.AdjustedAmount, second.PaidAmount, second.Balance));
        AssertDues(0, 0);
        Assert.Equal((300m, 700m), (Get(s.Id).PaidAmount, Get(s.Id).Balance)); // the saved bill is not rewritten
        Assert.Equal(new TxnBalance(700, 0, 700), Get(s.Id).Due);
    }

    [Fact]
    public void Refund_can_be_split_or_left_payable()
    {
        var s = Sale(300, lines: Line(Ring, 1, 1000, 0)); // 700 unpaid
        var r = Return(s, reduce: 400, refund: 100, items: (0, 1));
        Assert.Equal((600m, 100m, 500m, 500m), (r.NetPayable, r.PaidAmount, r.Balance, r.OwedToCustomer));
        AssertDues(300, 500);
        Pay(500, PaymentDirection.PaidOut);
        Pay(300);
        AssertDues(0, 0);
    }

    [Fact]
    public void Wrong_refunds_are_refused()
    {
        var s = Sale(300, lines: Line(Ring, 1, 1000, 0));
        Assert.Contains("Only 700", Assert.Throws<ArgumentException>(() => Return(s, reduce: 701, items: (0, 1))).Message);
        Assert.Contains("more than what is to be given back", Assert.Throws<ArgumentException>(() => Return(s, refund: 300.01m, items: (0, 1))).Message);
        Assert.Throws<ArgumentException>(() => Return(s, reduce: -1, items: (0, 1)));
        Assert.Throws<ArgumentException>(() => Return(s, refund: -1, items: (0, 1)));
        AssertDues(700, 0);
    }

    [Fact]
    public void Sale_without_a_customer_needs_one_only_when_something_stays_payable()
    {
        var s = Sale(1000, customer: false, lines: Line(Ring, 2, 500, 0));
        Assert.Null(Return(s, items: (0, 1)).PartyId);
        Assert.Contains("Pick a customer", Assert.Throws<ArgumentException>(() => Return(s, refund: 100, items: (0, 1))).Message);
        Assert.Throws<ArgumentException>(() => Return(s, refund: 100, party: Supplier.Id, items: (0, 1)));
        Assert.Equal(Customer.Id, Return(s, refund: 100, party: Customer.Id, items: (0, 1)).PartyId);
        AssertDues(0, 400);
    }

    [Fact]
    public void Unpaid_bill_without_a_customer_never_enters_another_ledger()
    {
        var s = Sale(100, customer: false, lines: Line(Ring, 1, 1000, 0));
        Return(s, reduce: 300, refund: 200, party: Customer.Id, items: (0, 1));
        Assert.Equal((-500m, new PartyDues(0, 500)), (Ledger().Closing, Ledger().DuesNow));
        Assert.Equal(600m, Dashboard.ReceivableBalance);
    }

    [Fact]
    public void Old_item_of_the_sale_is_not_handed_back()
    {
        var s = MixedSale(oldItem: 400);
        var r = Return(s, items: new[] { (0, 3m), (1, 1m) });
        Assert.Equal((0m, s.Total, s.Total), (r.OldItemValue, r.Total, r.PaidAmount));
        Assert.Empty(r.OldItems);
    }

    [Fact]
    public void Sales_are_found_by_number_name_and_phone()
    {
        var s = MixedSale();
        var other = Sale(10, customer: false, lines: Line(Ring, 1, 10, 0));
        Assert.Equal(2, Returns.FindSales(ShopId, "").Count);
        Assert.Equal(s.Id, Assert.Single(Returns.FindSales(ShopId, "meen")).Id);
        Assert.Equal(s.Id, Assert.Single(Returns.FindSales(ShopId, "9800")).Id);
        Assert.Equal(other.Id, Assert.Single(Returns.FindSales(ShopId, other.Number.ToLower())).Id);
    }

    [Fact]
    public void Return_without_a_bill_uses_the_typed_prices_and_can_stay_payable()
    {
        var r = Save(new TxnInput { Type = TxnType.SaleReturn, PartyId = Customer.Id, PaidAmount = 30, Lines = { Line(Ring, 1, 100) } });
        Assert.Equal(((int?)null, 103m, 73m), (r.OriginalTxnId, r.Total, r.OwedToCustomer));
        AssertDues(0, 73);
        Assert.Contains("refund", Assert.Throws<ArgumentException>(() =>
            Save(new TxnInput { Type = TxnType.SaleReturn, PaidAmount = 104, Lines = { Line(Ring, 1, 100) } })).Message);
        Assert.NotNull(TxnService.CustomerNeeded(TxnType.SaleReturn, 103, false, 30));
    }
}

public sealed class PaymentTests : BillingTestBase
{
    [Fact]
    public void Oldest_bill_is_settled_first()
    {
        var newer = Plain(500, 100);
        var older = Plain(300, 0, DateTime.Now.AddDays(-5));
        AssertDues(700, 0);
        var p = Pay(450);
        Assert.Equal("RC-000001", p.Number);
        Assert.Equal(new[] { (older.Number, 300m), (newer.Number, 150m) }, p.Allocations.Select(a => (a.TxnNumber, a.Amount)));
        AssertDues(250, 0);
        Assert.Equal(new TxnBalance(400, 150), Get(newer.Id).Due);
        Assert.Equal((100m, 400m), (Get(newer.Id).PaidAmount, Get(newer.Id).Balance));
        Pay(250);
        AssertDues(0, 0);
        Assert.Contains("Nothing is unpaid", Assert.Throws<ArgumentException>(() => Pay(1)).Message);
    }

    [Fact]
    public void Split_can_be_chosen()
    {
        var a = Plain(300, 0);
        var b = Plain(500, 0);
        Pay(200, split: (b, 200));
        Assert.Equal((300m, 300m), (Get(a.Id).Due!.Current, Get(b.Id).Due!.Current));
        Assert.Contains("add up to", Assert.Throws<ArgumentException>(() => Pay(200, split: (b, 100))).Message);
        Assert.Contains("more than what is unpaid on", Assert.Throws<ArgumentException>(() => Pay(400, split: (b, 400))).Message);
        Assert.Throws<ArgumentException>(() => Pay(100, split: new[] { (a, 200m), (b, -100m) }));
        AssertDues(600, 0);
    }

    [Fact]
    public void Wrong_amounts_and_modes_are_refused()
    {
        Plain(300, 0);
        Assert.Contains("more than what is unpaid", Assert.Throws<ArgumentException>(() => Pay(300.01m)).Message);
        Assert.Throws<ArgumentException>(() => Pay(0));
        Assert.Throws<ArgumentException>(() => Pay(-5));
        Assert.Contains("Nothing", Assert.Throws<ArgumentException>(() => Pay(5, PaymentDirection.PaidOut)).Message);
        Assert.Throws<ArgumentException>(() => Payments.Save(ShopId, T.Owner.Id, new PaymentInput { PartyId = Customer.Id, Amount = 1, Mode = PaymentMode.Credit }));
        Assert.Throws<ArgumentException>(() => Payments.Save(ShopId, T.Owner.Id, new PaymentInput { PartyId = 999, Amount = 1 }));
        AssertDues(300, 0);
    }

    [Fact]
    public void Money_owed_to_the_customer_is_paid_out_with_its_own_numbers()
    {
        Sale(-100, oldItem: 1500, lines: Line(Ring, 1, 1000, 0)); // the shop owes 400
        Save(new TxnInput { Type = TxnType.OldItemPurchase, PartyId = Customer.Id, PaidAmount = 50, OldItems = { new() { Description = "Ring", Value = 250 } } }); // owes 200
        Plain(300, 0); // the customer owes 300: never set off by itself
        AssertDues(300, 600);
        Assert.Equal("PV-000001", Pay(450, PaymentDirection.PaidOut).Number);
        Assert.Equal("RC-000001", Pay(100).Number);
        Assert.Equal("PV-000002", Pay(10, PaymentDirection.PaidOut).Number);
        AssertDues(200, 140);
        Assert.Throws<ArgumentException>(() => Pay(141, PaymentDirection.PaidOut));
    }

    [Fact]
    public void Bill_without_a_customer_cannot_be_settled_and_the_message_says_why()
    {
        var s = Sale(400, customer: false, lines: Line(Ring, 1, 1000, 0));
        Plain(600, 0);
        Assert.Contains("without a customer", Assert.Throws<ArgumentException>(() => Pay(600, split: (s, 600))).Message);
        Assert.Equal(1200m, Dashboard.ReceivableBalance);
        Assert.Equal(600m, Ledger().Closing);
    }

    [Fact]
    public void Supplier_dues_work_the_same_way()
    {
        var p = Save(new TxnInput { Type = TxnType.Purchase, PartyId = Supplier.Id, PaidAmount = 400, Lines = { Line(Ring, 1, 1000, 0) } });
        Save(new TxnInput { Type = TxnType.PurchaseReturn, PartyId = Supplier.Id, PaidAmount = 20, Lines = { Line(Coin, 1, 100, 0) } });
        AssertDues(80, 600, Supplier);
        Assert.Equal((600m, 0m, 0m), (Dashboard.PayableToSuppliers, Dashboard.ReceivableBalance, Dashboard.PayableToCustomers));
        Pay(500, PaymentDirection.PaidOut, Supplier);
        Pay(80, PaymentDirection.Received, Supplier);
        AssertDues(0, 100, Supplier);
        Assert.Equal(-100m, Get(p.Id).Due!.Current);
    }

    [Fact]
    public void Ledger_has_opening_balance_running_balance_and_both_sides()
    {
        var old = DateTime.Today.AddDays(-20);
        Plain(1000, 300, old);
        var s = Plain(500, 100, DateTime.Today.AddDays(-2));
        Pay(200);
        Return(s, items: (0, 1));
        Plain(50, 80); // overpaid plain sale: nothing was recorded as owed
        var l = Ledgers.Get(ShopId, Customer.Id, DateTime.Today.AddDays(-5), DateTime.Today);
        Assert.Equal(700m, l.Opening);
        // 500 billed and 100 paid; the return takes 400 off that bill and 100 is paid back; then 200 received.
        Assert.Equal(new[] { (500m, 100m, 1100m), (100m, 500m, 700m), (50m, 50m, 700m), (0m, 200m, 500m) },
            l.Rows.Select(r => (r.Debit, r.Credit, r.Balance)));
        Assert.Equal((650m, 850m, 500m), (l.TotalDebit, l.TotalCredit, l.Closing));
        AssertDues(500, 0);

        var before = Ledgers.Get(ShopId, Customer.Id, old.AddDays(-1), old);
        Assert.Equal((0m, 700m), (before.Opening, before.Closing));
        Assert.Equal((700m, 0), (Ledgers.Get(ShopId, Customer.Id, old.AddDays(1), old.AddDays(2)).Closing, Ledgers.Get(ShopId, Customer.Id, old.AddDays(1), old.AddDays(2)).Rows.Count));
    }

    [Fact]
    public void Contact_with_bills_or_payments_cannot_be_deleted()
    {
        Plain(10, 0);
        Pay(10);
        Assert.Throws<InvalidOperationException>(() => new PartyService(T.Db).Delete(Customer.Id));
    }
}

public sealed class CancelTests : BillingTestBase
{
    private void Cancel(Txn t, string reason = "Wrong item") => Cancels.CancelBill(ShopId, T.Owner.Id, t.Id, reason);
    private string Blocked(Txn t)
    {
        var message = Assert.Throws<InvalidOperationException>(() => Cancel(t)).Message;
        Assert.Equal(message, Cancels.Problem(ShopId, t.Id));
        Assert.False(Get(t.Id).IsCancelled);
        return message;
    }

    [Fact]
    public void Cancelled_sale_keeps_its_number_and_drops_out_of_everything()
    {
        var s = Sale(400, lines: Line(Ring, 2, 500));
        Assert.Null(Cancels.Problem(ShopId, s.Id));
        Cancel(s, "  Wrong customer ");
        var c = Get(s.Id);
        Assert.Equal((true, "Wrong customer", "Owner", s.Number, s.Total, s.PaidAmount), (c.IsCancelled, c.CancelReason, c.CancelledByName, c.Number, c.Total, c.PaidAmount));
        Assert.Equal(100m, Stock(Ring));
        Assert.Equal((0m, 0, 0m, 0m), (Dashboard.TodaySales, Dashboard.TodayBills, Dashboard.MonthSales, Dashboard.ReceivableBalance));
        AssertDues(0, 0);
        Assert.Empty(Ledger().Rows);
        var shown = Ledgers.Get(ShopId, Customer.Id, DateTime.Today, DateTime.Today, showCancelled: true);
        Assert.Equal((s.Number, true, 0m, 0m), (shown.Rows.Single().Number, shown.Rows[0].Cancelled, shown.Closing, shown.TotalDebit));
        Assert.Contains("CANCELLED: Wrong customer", shown.Rows[0].Description);
        Assert.False(new ProductService(T.Db).Search(ShopId, "Ring").Single().HasSales);

        List<Txn> List(bool? cancelled) => Txns.List(ShopId, DateTime.Today, DateTime.Today, TxnType.Sale, null, cancelled);
        Assert.Equal((1, 1, 0), (List(null).Count, List(true).Count, List(false).Count));
        Assert.Equal(0m, TxnService.Summarize(List(null)).Sales);
        Assert.NotEqual(s.Number, Plain(10, 10).Number); // the number is never used again
        Assert.Contains("already cancelled", Assert.Throws<InvalidOperationException>(() => Cancel(s)).Message);
        Assert.Throws<InvalidOperationException>(() => Returns.GetBill(ShopId, s.Id));
        Assert.DoesNotContain(Returns.FindSales(ShopId, ""), t => t.Id == s.Id);
    }

    [Fact]
    public void Only_the_owner_with_a_reason_can_cancel()
    {
        var s = Plain(100, 0);
        var p = Pay(50);
        Assert.Contains("Only the owner", Assert.Throws<InvalidOperationException>(() => Cancels.CancelBill(ShopId, Staff.Id, s.Id, "x")).Message);
        Assert.Contains("Only the owner", Assert.Throws<InvalidOperationException>(() => Cancels.CancelPayment(ShopId, Staff.Id, p.Id, "x")).Message);
        Assert.Contains("reason", Assert.Throws<ArgumentException>(() => Cancel(s, " ")).Message);
        Assert.Contains("reason", Assert.Throws<ArgumentException>(() => Cancels.CancelPayment(ShopId, T.Owner.Id, p.Id, "")).Message);
        AssertDues(50, 0);
    }

    [Fact]
    public void Returns_and_payments_have_to_be_cancelled_first()
    {
        var s = Sale(0, lines: Line(Ring, 2, 100, 0));
        var p = Pay(50);
        var r = Return(s, items: (0, 1));
        AssertDues(50, 0);
        Assert.Contains(r.Number, Blocked(s));
        Cancel(r);
        Assert.Equal(98m, Stock(Ring));
        AssertDues(150, 0);
        Assert.Contains(p.Number, Blocked(s));
        Cancels.CancelPayment(ShopId, T.Owner.Id, p.Id, "Bounced");
        AssertDues(200, 0);
        Assert.Equal(("Bounced", true), (Payments.Get(p.Id)!.CancelReason, Payments.Get(p.Id)!.IsCancelled));
        Assert.Throws<InvalidOperationException>(() => Cancels.CancelPayment(ShopId, T.Owner.Id, p.Id, "again"));
        Assert.Equal("RC-000002", Pay(10).Number);
        Cancels.CancelPayment(ShopId, T.Owner.Id, Pay(20).Id, "x");
        Assert.NotNull(Cancels.Problem(ShopId, s.Id)); // RC-000002 is still there
    }

    [Fact]
    public void Quantity_of_a_cancelled_return_can_be_returned_again()
    {
        var s = Sale(99.99m, lines: Line(Ring, 3, 33.33m, 0));
        var first = Return(s, items: (0, 1));
        Return(s, items: (0, 1));
        Cancel(first);
        Assert.Equal((2m, 66.66m), (Returns.GetBill(ShopId, s.Id).Lines[0].Left, Return(s, items: (0, 2)).Total));
    }

    [Fact]
    public void Purchase_whose_goods_are_gone_cannot_be_cancelled()
    {
        var gem = NewProduct("Gem");
        var buy = Save(new TxnInput { Type = TxnType.Purchase, PartyId = Supplier.Id, PaidAmount = 10, Lines = { Line(gem, 5, 10, 0) } });
        var sale = Sale(1, lines: Line(gem, 1, 1, 0));
        Assert.Contains("only 4 is there", Blocked(buy));
        Cancel(sale);
        Cancel(buy);
        Assert.Equal(0m, Stock(gem));
        AssertDues(0, 0, Supplier);
        Assert.Equal(200m, TxnService.Summarize(Txns.List(ShopId, DateTime.Today, DateTime.Today)).Purchases); // only the opening one
    }

    [Fact]
    public void Return_whose_goods_were_sold_again_cannot_be_cancelled()
    {
        var gem = NewProduct("Gem");
        Save(new TxnInput { Type = TxnType.Purchase, Lines = { Line(gem, 1, 10, 0) } });
        var r = Return(Sale(20, lines: Line(gem, 1, 20, 0)), items: (0, 1));
        Sale(20, lines: Line(gem, 1, 20, 0));
        Assert.Contains("only 0 is there", Blocked(r));
    }

    [Fact]
    public void Supplier_returns_and_old_item_purchases_can_be_cancelled_and_adjustments_cannot()
    {
        var back = Save(new TxnInput { Type = TxnType.PurchaseReturn, PartyId = Supplier.Id, Lines = { Line(Ring, 10, 1, 0) } });
        var old = Save(new TxnInput { Type = TxnType.OldItemPurchase, PartyId = Customer.Id, OldItems = { new() { Description = "Ring", Value = 250 } } });
        AssertDues(10, 0, Supplier);
        AssertDues(0, 250);
        Cancel(back);
        Cancel(old);
        Assert.Equal(100m, Stock(Ring));
        AssertDues(0, 0, Supplier);
        AssertDues(0, 0);
        Assert.Contains("another adjustment", Blocked(Save(new TxnInput { Type = TxnType.Adjustment, Lines = { Line(Ring, 1, 0) } })));
    }

    [Fact]
    public void User_is_told_the_exact_money_to_give_back_or_collect()
    {
        static string Text(Txn t) => CancelService.WhatToSettle(t, d => d.ToString("0.00"));
        Assert.Equal("Give back 40.50 to the customer.", Text(Plain(100, 40.50m)));
        Assert.Equal("", Text(Plain(100, 0)));
        Assert.Equal("Collect 200.00 from the customer. Hand back the old items taken on this bill (1500.00).",
            Text(Sale(-200, oldItem: 1500, lines: Line(Ring, 1, 1000, 0))));
        Assert.Equal("Collect 7.00 from the supplier.", Text(Save(new TxnInput { Type = TxnType.Purchase, PaidAmount = 7, Lines = { Line(Ring, 1, 10, 0) } })));
        Assert.Equal("Give back 3.00 to the supplier.", Text(Save(new TxnInput { Type = TxnType.PurchaseReturn, PaidAmount = 3, Lines = { Line(Ring, 1, 10, 0) } })));
        Assert.Equal("Collect 40.00 from the customer. 60.00 becomes unpaid again on the original bill.",
            Text(Return(Plain(100, 40), items: (0, 1))));
    }
}

/// <summary>Upgrading to version 6. Bills from before keep every amount and what is unpaid on them.</summary>
public sealed class BillingUpgradeTests : BillingTestBase
{
    /// <summary>Turns the data back into what version 5 or an earlier one had written.</summary>
    private void Downgrade(int version)
    {
        using var db = T.Db.Create();
#pragma warning disable EF1002 // fixed names
        void Sql(string s) => db.Database.ExecuteSqlRaw(s);
        void Drop(string table, params string[] columns) { foreach (var c in columns) Sql($"ALTER TABLE \"{table}\" DROP COLUMN \"{c}\""); }
        Sql("DROP TABLE \"PaymentAllocations\"");
        Sql("DROP TABLE \"Payments\"");
        Sql("DROP INDEX \"IX_Txns_OriginalTxnId\"");
        Drop("Txns", "Format", "GstRegistered", "ShopTaxNumber", "OriginalTxnId", "AdjustedAmount", "CancelledAt", "CancelledByUserId", "CancelReason");
        Drop("TxnLines", "BillDiscount", "OriginalLineId");
        Drop("Shops", "GstRegistered");
        if (version < 5)
        {
            foreach (var t in new[] { "OldItems", "MetalRates", "RateChanges" }) Sql($"DROP TABLE \"{t}\"");
            Drop("Shops", "RatesNoticePending");
            Drop("TxnLines", "RatePerGram");
        }
        if (version < 4) { Drop("Txns", "OldItemValue"); Drop("TxnLines", "MakingPercent"); }
        if (version < 3) Drop("Shops", "Logo");
        if (version < 2)
        {
            Drop("Shops", "StoreType", "UseMakingCharges", "TrackExpiry", "DefaultMakingType", "DefaultMakingValue");
            Drop("Products", "MakingType", "MakingValue");
            Drop("TxnLines", "Weight", "MakingCharge");
        }
        Sql($"UPDATE \"SchemaInfo\" SET \"Version\" = {version}");
#pragma warning restore EF1002
    }

    /// <summary>Writes the amounts version 5 worked out: tax on the full 3 × 1,000 (90), then 100 off, 2,990.</summary>
    private Txn OldSale(decimal paid)
    {
        var id = Sale(paid, 100, lines: Line(Ring, 3, 1000)).Id;
        using var db = T.Db.Create();
        db.Database.ExecuteSql($"UPDATE \"Txns\" SET \"Tax\" = '90.0', \"Total\" = '2990.0' WHERE \"Id\" = {id}");
        db.Database.ExecuteSql($"UPDATE \"TxnLines\" SET \"TaxAmount\" = '90.0', \"LineTotal\" = '3090.0' WHERE \"TxnId\" = {id}");
        return Get(id);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    [InlineData(3)]
    [InlineData(2)]
    [InlineData(1)]
    public void Old_bills_keep_their_amounts_and_can_be_used(int version)
    {
        var s = OldSale(2000);
        var oldReturn = Save(new TxnInput { Type = TxnType.SaleReturn, PartyId = Customer.Id, PaidAmount = 40, Lines = { Line(Coin, 1, 100, 0) } });
        var full = OldSale(2990);
        Downgrade(version);

        T.Db.EnsureCreated();

        Assert.Equal(6, T.Db.GetSchemaVersion());
        Assert.Single(Directory.GetFiles(T.Db.BackupFolder, $"before-upgrade-v{version}-to-v6-*.db"));
        var u = Get(s.Id);
        Assert.Equal((3000m, 100m, 90m, 2990m, 2000m, 990m), (u.Subtotal, u.Discount, u.Tax, u.Total, u.PaidAmount, u.Balance));
        Assert.Equal((BillFormat.Old, (bool?)null, TestDb.Gstin, 3090m), (u.Format, u.GstRegistered, u.ShopTaxNumber, u.Lines[0].LineTotal));
        Assert.True(new ShopService(T.Db).GetShop(ShopId).GstRegistered);
        // The unpaid part of an older return was never counted as owed, and still is not.
        Assert.Equal((60m, 0m), (Get(oldReturn.Id).Balance, Get(oldReturn.Id).Due!.Current));
        AssertDues(990, 0);

        Pay(90);
        AssertDues(900, 0);
        var one = Return(Get(full.Id), items: (0, 1));
        Assert.Equal((1000m, 33.33m, 30m, 996.67m, BillFormat.ReturnOfOldBill), (one.Subtotal, one.Discount, one.Tax, one.Total, one.Format));
        var rest = Return(Get(full.Id), items: (0, 2));
        Assert.Equal((100m, 90m, 2990m), (one.Discount + rest.Discount, one.Tax + rest.Tax, one.Total + rest.Total));
        Cancels.CancelBill(ShopId, T.Owner.Id, rest.Id, "x");
        AssertDues(900, 0);
    }

    [Fact]
    public void Shop_without_a_gstin_becomes_not_answered()
    {
        using (var db = T.Db.Create()) db.Database.ExecuteSqlRaw("UPDATE \"Shops\" SET \"TaxNumber\" = ' '");
        Downgrade(5);
        T.Db.EnsureCreated();
        var shop = new ShopService(T.Db).GetShop(ShopId);
        Assert.Null(shop.GstRegistered);
        Assert.True(shop.ChargesGst);
        new ShopService(T.Db).SetGst(ShopId, false, "");
        T.Db.EnsureCreated(); // the answer stays
        Assert.False(new ShopService(T.Db).GetShop(ShopId).GstRegistered);
    }

    [Fact]
    public void Upgraded_tables_and_indexes_are_the_same_as_new_ones()
    {
        var before = Schema(T.Db);
        Assert.Contains(before, s => s.StartsWith("Payments "));
        Downgrade(5);
        Assert.NotEqual(before, Schema(T.Db));
        T.Db.EnsureCreated();
        Assert.Equal(before, Schema(T.Db));
    }

    private static List<string> Schema(Database database)
    {
        using var db = database.Create();
        return db.Database.SqlQueryRaw<string>(
                "SELECT m.name || ' ' || c.name || ' ' || c.type || ' ' || c.\"notnull\" || ' ' || c.pk AS Value " +
                "FROM sqlite_master m JOIN pragma_table_info(m.name) c WHERE m.type = 'table' " +
                "UNION ALL SELECT m.name || ' -> ' || f.\"table\" || ' ' || f.\"from\" || ' ' || f.on_delete FROM sqlite_master m JOIN pragma_foreign_key_list(m.name) f WHERE m.type = 'table' " +
                "UNION ALL SELECT 'index ' || name || ' ' || coalesce(sql, '') FROM sqlite_master WHERE type = 'index'")
            .ToList().Select(s => s.Replace("IF NOT EXISTS ", "")).OrderBy(s => s, StringComparer.Ordinal).ToList();
    }
}
