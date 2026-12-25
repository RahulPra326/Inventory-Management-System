using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>An item on a bill being entered. Quantity is always positive except for adjustments.</summary>
public class TxnLineInput
{
    public int ProductId { get; set; }
    public decimal Qty { get; set; }
    public decimal Rate { get; set; }
    /// <summary>Pricing weight of one unit (rate-based sales), shown on the bill. 0 when not sold by weight.</summary>
    public decimal Weight { get; set; }
    /// <summary>Rate per gram the item was priced at, shown on the bill. 0 when not sold by weight.</summary>
    public decimal RatePerGram { get; set; }
    /// <summary>Making charge for one unit. It is part of Rate, kept separately to show on the bill.</summary>
    public decimal MakingCharge { get; set; }
    /// <summary>The making charge as a percent of the metal value, shown on the bill.</summary>
    public decimal MakingPercent { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
}

public class TxnInput
{
    public TxnType Type { get; set; }
    public DateTime Date { get; set; } = DateTime.Now;
    public int? PartyId { get; set; }
    public decimal BillDiscount { get; set; }
    /// <summary>
    /// Value of the old item a customer gives in exchange. Only for sales; taken off after tax and discount.
    /// Not used when OldItems has rows: their sum counts then.
    /// </summary>
    public decimal OldItemValue { get; set; }
    /// <summary>Old items one by one: optional on a sale, required on an old item purchase.</summary>
    public List<OldItemInput> OldItems { get; set; } = new();
    /// <summary>
    /// On a sale: positive = received from the customer, negative = paid out to the customer.
    /// On an old item purchase: positive = paid to the customer.
    /// </summary>
    public decimal PaidAmount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public decimal RateUsed { get; set; }
    public string Notes { get; set; } = "";
    public List<TxnLineInput> Lines { get; set; } = new();
}

/// <summary>
/// Total is the bill's sales value; NetPayable is what is left to pay after the old item given in exchange,
/// negative when the shop has to pay the customer.
/// </summary>
public record TxnTotals(decimal Subtotal, decimal Tax, decimal Discount, decimal Total, decimal OldItemValue = 0)
{
    public decimal NetPayable => Total - OldItemValue;
    /// <summary>What tax is worked out on.</summary>
    public decimal Taxable => Subtotal - Discount;
    /// <summary>The same figures for each line, in the order the lines were given.</summary>
    public IReadOnlyList<LineAmounts> Lines { get; init; } = Array.Empty<LineAmounts>();
}

/// <summary>One line of a bill: quantity × rate less the item discount, its share of the bill discount, and the tax on what is left.</summary>
public record LineAmounts(decimal Gross, decimal BillDiscount, decimal Tax)
{
    public decimal Total => Gross - BillDiscount + Tax;
}

/// <summary>Totals for a list of bills. Old item purchases are kept apart from sales and supplier purchases.</summary>
public record TxnListSummary(decimal Sales, decimal Purchases, decimal OldItemPurchases, decimal OldItemsInExchange);

public class TxnService
{
    private readonly Database _db;
    public TxnService(Database db) => _db = db;

    public static string Prefix(TxnType type) => type switch
    {
        TxnType.Sale => "S",
        TxnType.Purchase => "P",
        TxnType.SaleReturn => "SR",
        TxnType.PurchaseReturn => "PR",
        TxnType.OldItemPurchase => "OP",
        _ => "ADJ"
    };

    /// <summary>+1 when the transaction adds stock, -1 when it removes it, 0 when it has no products.</summary>
    public static int StockDirection(TxnType type) => type switch
    {
        TxnType.Purchase or TxnType.SaleReturn => 1,
        TxnType.Sale or TxnType.PurchaseReturn => -1,
        TxnType.OldItemPurchase => 0,
        _ => 1
    };

    internal static decimal Round(decimal d) => Math.Round(d, 2, MidpointRounding.AwayFromZero);

    /// <summary>What a line comes to before the bill discount and tax.</summary>
    public static decimal LineGross(TxnLineInput l) => Round(Math.Abs(l.Qty) * l.Rate - l.Discount);

    /// <summary>
    /// The bill discount is part of the price, so it comes off before tax (CGST Act s.15(3)(a)): it is spread over the lines, and each
    /// line is taxed at its own rate on what is left. An old item is a payment in goods and comes off after tax.
    /// </summary>
    /// <param name="chargeTax">False for sales of a shop that is not GST registered: no line is taxed, whatever its tax rate says.</param>
    public static TxnTotals CalculateTotals(IEnumerable<TxnLineInput> lines, decimal billDiscount, decimal oldItemValue = 0, bool chargeTax = true)
    {
        var list = lines.ToList();
        var discount = Round(billDiscount);
        var gross = list.Select(LineGross).ToList();
        var shares = Spread(discount, gross);
        var amounts = list.Select((l, i) =>
            new LineAmounts(gross[i], shares[i], chargeTax ? Round((gross[i] - shares[i]) * l.TaxRate / 100m) : 0)).ToList();
        var subtotal = gross.Sum();
        var tax = amounts.Sum(a => a.Tax);
        return new TxnTotals(subtotal, tax, discount, subtotal - discount + tax, oldItemValue) { Lines = amounts };
    }

    /// <summary>
    /// Splits a discount in proportion to the amounts, to the paisa. The last line with an amount takes the rounding difference, so
    /// the shares add up exactly. No share is more than its line; a discount larger than all lines together is only spread that far.
    /// </summary>
    public static IReadOnlyList<decimal> Spread(decimal discount, IReadOnlyList<decimal> amounts)
    {
        var shares = new decimal[amounts.Count];
        var total = amounts.Where(a => a > 0).Sum();
        if (discount <= 0 || total <= 0) return shares;
        var last = amounts.Count - 1;
        while (amounts[last] <= 0) last--;
        var left = Math.Min(discount, total);
        for (var i = 0; i <= last; i++)
        {
            if (amounts[i] <= 0) continue;
            shares[i] = Math.Min(Math.Min(amounts[i], left), i == last ? left : Round(discount * amounts[i] / total));
            left -= shares[i];
        }
        // Only when the discount is nearly the whole bill can the last line be too small for the difference: earlier lines take it.
        for (var i = last; i >= 0 && left > 0; i--)
        {
            var more = Math.Min(left, Math.Max(0, amounts[i] - shares[i]));
            shares[i] += more;
            left -= more;
        }
        return shares;
    }

    /// <summary>Whether tax can be on this kind of bill. A supplier may charge GST to a shop that is not registered itself.</summary>
    public static bool HasTax(TxnType type, Shop shop) => type is not (TxnType.Sale or TxnType.SaleReturn) || shop.ChargesGst;

    /// <summary>
    /// Why this payment does not fit the bill, or null when it does. Money must go the way the bill says: from the customer
    /// when something is payable, to the customer when the old item is worth more, and never more than the difference.
    /// Bills without an old item may be overpaid, as before.
    /// </summary>
    public static string? PaymentProblem(TxnType type, decimal netPayable, bool hasOldItem, decimal paid)
    {
        if (type == TxnType.OldItemPurchase)
            return paid < 0 ? "Paid amount cannot be negative."
                : paid > netPayable ? $"The amount paid to the customer ({paid:N2}) is more than the value of the old items ({netPayable:N2})."
                : null;
        if (type == TxnType.SaleReturn && paid > netPayable)
            return $"The refund ({paid:N2}) is more than what is to be given back ({netPayable:N2}).";
        if (type != TxnType.Sale || !hasOldItem) return paid < 0 ? "Paid amount cannot be negative." : null;
        if (netPayable >= 0)
            return paid < 0 ? "The old item is not worth more than the bill, so there is nothing to pay to the customer."
                : paid > netPayable ? $"The amount received ({paid:N2}) is more than the net payable ({netPayable:N2})."
                : null;
        return paid > 0 ? "The old item is worth more than the bill, so the shop pays the customer and no money is received."
            : paid < netPayable ? $"The amount paid to the customer ({-paid:N2}) is more than what is payable to them ({-netPayable:N2})."
            : null;
    }

    /// <summary>Why a customer has to be picked (something stays unpaid, in either direction), or null when it is not needed.</summary>
    public static string? CustomerNeeded(TxnType type, decimal netPayable, bool hasOldItem, decimal paid)
    {
        var balance = netPayable - paid;
        if (type == TxnType.Sale && balance > 0)
            return "This bill is not fully paid. Pick a customer so the balance due is recorded against them.";
        if ((type == TxnType.OldItemPurchase && balance > 0) || (type == TxnType.Sale && hasOldItem && balance < 0))
            return "The customer is not fully paid. Pick a customer so the amount you still have to pay is recorded against them.";
        if (type == TxnType.SaleReturn && balance > 0)
            return "The customer is not fully refunded. Pick a customer so the amount you still have to pay is recorded against them.";
        if (type == TxnType.PurchaseReturn && balance > 0)
            return "The supplier has not paid everything back. Pick the supplier so the amount they still owe is recorded against them.";
        return null;
    }

    /// <summary>
    /// Validates and saves a transaction, updating stock. Returns the saved transaction. A customer return saved here is one without
    /// a bill; ReturnService makes returns from the original bill.
    /// </summary>
    public Txn Save(int shopId, int userId, TxnInput input, bool allowNegativeStock = false)
    {
        foreach (var o in input.OldItems) o.Validate();
        var oldItemValue = input.OldItems.Count > 0 ? input.OldItems.Sum(o => o.Value) : input.OldItemValue;
        if (input.Type == TxnType.OldItemPurchase) return SaveOldItemPurchase(shopId, userId, input, oldItemValue);

        if (input.Lines.Count == 0)
            throw new ArgumentException(input.Type == TxnType.Sale && oldItemValue > 0
                ? "Add at least one new item to the sale. To buy an old item for money only, use Old item purchase."
                : "Add at least one item.");
        foreach (var l in input.Lines)
        {
            if (l.Qty == 0) throw new ArgumentException("Quantity cannot be zero.");
            if (input.Type != TxnType.Adjustment && l.Qty < 0) throw new ArgumentException("Quantity must be positive.");
            if (l.MakingCharge < 0 || l.Weight < 0 || l.RatePerGram < 0) throw new ArgumentException("Weight and making charge cannot be negative.");
            if (l.MakingPercent < 0) throw new ArgumentException("The making charge % cannot be negative.");
            if (l.MakingCharge > l.Rate) throw new ArgumentException("The making charge cannot be more than the item's rate.");
            if (l.Rate < 0 || l.Discount < 0 || l.TaxRate < 0) throw new ArgumentException("Rates, discounts and tax cannot be negative.");
            if (LineGross(l) < 0) throw new ArgumentException("A line discount is larger than the line amount.");
        }
        using var db = _db.Create();
        var shop = db.Shops.AsNoTracking().First(s => s.Id == shopId);
        var hasTax = HasTax(input.Type, shop);
        var totals = CalculateTotals(input.Lines, input.BillDiscount, oldItemValue, hasTax);
        if (input.BillDiscount < 0) throw new ArgumentException("The bill discount cannot be negative.");
        if (totals.Discount > totals.Subtotal) throw new ArgumentException("The bill discount is larger than the bill.");
        if (oldItemValue < 0) throw new ArgumentException("The old item price cannot be negative.");
        if ((oldItemValue > 0 || input.OldItems.Count > 0) && input.Type != TxnType.Sale)
            throw new ArgumentException("An old item price can only be entered on a sale.");
        if (PaymentProblem(input.Type, totals.NetPayable, oldItemValue > 0, input.PaidAmount) is { } problem)
            throw new ArgumentException(problem);
        // The billing screen asks for a customer on every unpaid sale; money the shop owes is never saved without one.
        if (input.PartyId == null && totals.NetPayable < input.PaidAmount &&
            CustomerNeeded(input.Type, totals.NetPayable, oldItemValue > 0, input.PaidAmount) is { } needed)
            throw new ArgumentException(needed);

        using var tx = db.Database.BeginTransaction();

        var productIds = input.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = db.Products.Where(p => p.ShopId == shopId && productIds.Contains(p.Id)).ToDictionary(p => p.Id);
        if (products.Count != productIds.Count) throw new InvalidOperationException("An item on the bill no longer exists.");

        var direction = StockDirection(input.Type);
        if (!allowNegativeStock)
        {
            var stock = ProductService.GetStockLevels(db, shopId);
            foreach (var g in input.Lines.GroupBy(l => l.ProductId))
            {
                var change = g.Sum(l => input.Type == TxnType.Adjustment ? l.Qty : direction * l.Qty);
                var after = stock.GetValueOrDefault(g.Key) + change;
                if (change < 0 && after < 0)
                    throw new InvalidOperationException(
                        $"Not enough stock for {products[g.Key].Name}: {stock.GetValueOrDefault(g.Key):0.###} available.");
            }
        }

        var txn = new Txn
        {
            ShopId = shopId, UserId = userId, Type = input.Type, Date = input.Date,
            PartyId = input.PartyId, Subtotal = totals.Subtotal, Tax = totals.Tax, Discount = totals.Discount,
            Total = totals.Total, OldItemValue = totals.OldItemValue, PaidAmount = input.PaidAmount, PaymentMode = input.PaymentMode,
            RateUsed = input.RateUsed, Notes = input.Notes.Trim(),
            Number = NextNumber(db, shopId, input.Type),
            Format = BillFormat.Current, GstRegistered = shop.GstRegistered, ShopTaxNumber = shop.ChargesGst ? shop.TaxNumber : "",
            Lines = input.Lines.Select((l, i) => new TxnLine
            {
                ProductId = l.ProductId,
                Qty = input.Type == TxnType.Adjustment ? l.Qty : direction * l.Qty,
                Rate = l.Rate, Weight = l.Weight, RatePerGram = l.RatePerGram, MakingCharge = l.MakingCharge, MakingPercent = l.MakingPercent, Discount = l.Discount, TaxRate = hasTax ? l.TaxRate : 0,
                TaxAmount = totals.Lines[i].Tax, BillDiscount = totals.Lines[i].BillDiscount, LineTotal = totals.Lines[i].Total
            }).ToList(),
            OldItems = input.OldItems.Select(o => o.ToEntity()).ToList()
        };
        db.Txns.Add(txn);
        db.SaveChanges();
        tx.Commit();
        return txn;
    }

    /// <summary>Old items bought from a customer for money. There are no products and no tax, and stock does not change.</summary>
    private Txn SaveOldItemPurchase(int shopId, int userId, TxnInput input, decimal value)
    {
        if (input.Lines.Count > 0) throw new ArgumentException("An old item purchase cannot have products. Use New sale when the customer takes a new item.");
        if (input.OldItems.Count == 0 || value <= 0) throw new ArgumentException("Add at least one old item with a value.");
        if (input.BillDiscount != 0) throw new ArgumentException("An old item purchase has no discount.");
        if (PaymentProblem(input.Type, value, true, input.PaidAmount) is { } problem) throw new ArgumentException(problem);
        if (input.PartyId == null && CustomerNeeded(input.Type, value, true, input.PaidAmount) is { } needed) throw new ArgumentException(needed);

        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        if (input.PartyId != null && !db.Parties.Any(p => p.Id == input.PartyId && p.ShopId == shopId && p.Type == PartyType.Customer))
            throw new ArgumentException("Pick a customer for an old item purchase, not a supplier.");
        var shop = db.Shops.AsNoTracking().First(s => s.Id == shopId);
        var txn = new Txn
        {
            Format = BillFormat.Current, GstRegistered = shop.GstRegistered, ShopTaxNumber = shop.ChargesGst ? shop.TaxNumber : "",
            ShopId = shopId, UserId = userId, Type = input.Type, Date = input.Date, PartyId = input.PartyId,
            Subtotal = value, Total = value, OldItemValue = value, PaidAmount = input.PaidAmount, PaymentMode = input.PaymentMode,
            Notes = input.Notes.Trim(), Number = NextNumber(db, shopId, input.Type),
            OldItems = input.OldItems.Select(o => o.ToEntity()).ToList()
        };
        db.Txns.Add(txn);
        db.SaveChanges();
        tx.Commit();
        return txn;
    }

    public static TxnListSummary Summarize(IEnumerable<Txn> txns)
    {
        var list = txns.Where(t => !t.IsCancelled).ToList();
        decimal Total(TxnType type) => list.Where(t => t.Type == type).Sum(t => t.Total);
        return new TxnListSummary(Total(TxnType.Sale), Total(TxnType.Purchase), Total(TxnType.OldItemPurchase),
            list.Where(t => t.Type == TxnType.Sale).Sum(t => t.OldItemValue));
    }

    internal static string NextNumber(AppDbContext db, int shopId, TxnType type)
    {
        var prefix = Prefix(type) + "-";
        var last = db.Txns.Where(t => t.ShopId == shopId && t.Type == type)
            .OrderByDescending(t => t.Id).Select(t => t.Number).FirstOrDefault();
        var n = last != null && int.TryParse(last.AsSpan(prefix.Length), out var x) ? x : 0;
        return $"{prefix}{n + 1:D6}";
    }

    public Txn? Get(int txnId)
    {
        using var db = _db.Create();
        return Load(db, txnId);
    }

    /// <summary>One bill with everything shown on it, including what is unpaid now.</summary>
    internal static Txn? Load(AppDbContext db, int txnId)
    {
        var txn = db.Txns.AsNoTracking().Include(t => t.Party).Include(t => t.User).Include(t => t.OldItems)
            .Include(t => t.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.FieldValues).ThenInclude(v => v.FieldDef)
            .FirstOrDefault(t => t.Id == txnId);
        if (txn == null) return null;
        txn.Due = BalanceService.Load(db, txn.ShopId, txnId: txnId)[txnId];
        if (txn.OriginalTxnId != null) txn.OriginalNumber = db.Txns.Where(t => t.Id == txn.OriginalTxnId).Select(t => t.Number).FirstOrDefault() ?? "";
        if (txn.CancelledByUserId != null) txn.CancelledByName = CancelService.UserName(db, txn.CancelledByUserId.Value);
        return txn;
    }

    /// <param name="cancelled">True for cancelled bills only, false for the others only, null for both.</param>
    public List<Txn> List(int shopId, DateTime from, DateTime to, TxnType? type = null, string? search = null, bool? cancelled = null)
    {
        using var db = _db.Create();
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var q = db.Txns.AsNoTracking().Include(t => t.Party).Include(t => t.User)
            .Where(t => t.ShopId == shopId && t.Date >= start && t.Date < end);
        if (type != null) q = q.Where(t => t.Type == type);
        if (cancelled == true) q = q.Where(t => t.CancelledAt != null);
        if (cancelled == false) q = q.Where(t => t.CancelledAt == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(t => t.Number.ToLower().Contains(s) || (t.Party != null && t.Party.Name.ToLower().Contains(s)));
        }
        var list = q.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).ToList();
        var balances = BalanceService.Load(db, shopId);
        foreach (var t in list) t.Due = balances[t.Id];
        return list;
    }
}
