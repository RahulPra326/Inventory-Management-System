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
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
}

public class TxnInput
{
    public TxnType Type { get; set; }
    public DateTime Date { get; set; } = DateTime.Now;
    public int? PartyId { get; set; }
    public decimal BillDiscount { get; set; }
    public decimal PaidAmount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public decimal RateUsed { get; set; }
    public string Notes { get; set; } = "";
    public List<TxnLineInput> Lines { get; set; } = new();
}

public record TxnTotals(decimal Subtotal, decimal Tax, decimal Discount, decimal Total);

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
        _ => "ADJ"
    };

    /// <summary>+1 when the transaction adds stock, -1 when it removes it.</summary>
    public static int StockDirection(TxnType type) => type switch
    {
        TxnType.Purchase or TxnType.SaleReturn => 1,
        TxnType.Sale or TxnType.PurchaseReturn => -1,
        _ => 1
    };

    public static decimal LineGross(TxnLineInput l) => Math.Round(Math.Abs(l.Qty) * l.Rate - l.Discount, 2, MidpointRounding.AwayFromZero);
    public static decimal LineTax(TxnLineInput l) => Math.Round(LineGross(l) * l.TaxRate / 100m, 2, MidpointRounding.AwayFromZero);

    public static TxnTotals CalculateTotals(IEnumerable<TxnLineInput> lines, decimal billDiscount)
    {
        var list = lines.ToList();
        var subtotal = list.Sum(LineGross);
        var tax = list.Sum(LineTax);
        return new TxnTotals(subtotal, tax, billDiscount, subtotal + tax - billDiscount);
    }

    /// <summary>Validates and saves a transaction, updating stock. Returns the saved transaction.</summary>
    public Txn Save(int shopId, int userId, TxnInput input, bool allowNegativeStock = false)
    {
        if (input.Lines.Count == 0) throw new ArgumentException("Add at least one item.");
        foreach (var l in input.Lines)
        {
            if (l.Qty == 0) throw new ArgumentException("Quantity cannot be zero.");
            if (input.Type != TxnType.Adjustment && l.Qty < 0) throw new ArgumentException("Quantity must be positive.");
            if (l.Rate < 0 || l.Discount < 0 || l.TaxRate < 0) throw new ArgumentException("Rates, discounts and tax cannot be negative.");
            if (LineGross(l) < 0) throw new ArgumentException("A line discount is larger than the line amount.");
        }
        var totals = CalculateTotals(input.Lines, input.BillDiscount);
        if (input.BillDiscount < 0 || totals.Total < 0) throw new ArgumentException("The bill discount is larger than the bill.");
        if (input.PaidAmount < 0) throw new ArgumentException("Paid amount cannot be negative.");

        using var db = _db.Create();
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
            Total = totals.Total, PaidAmount = input.PaidAmount, PaymentMode = input.PaymentMode,
            RateUsed = input.RateUsed, Notes = input.Notes.Trim(),
            Number = NextNumber(db, shopId, input.Type),
            Lines = input.Lines.Select(l => new TxnLine
            {
                ProductId = l.ProductId,
                Qty = input.Type == TxnType.Adjustment ? l.Qty : direction * l.Qty,
                Rate = l.Rate, Discount = l.Discount, TaxRate = l.TaxRate,
                TaxAmount = LineTax(l), LineTotal = LineGross(l) + LineTax(l)
            }).ToList()
        };
        db.Txns.Add(txn);
        db.SaveChanges();
        tx.Commit();
        return txn;
    }

    private static string NextNumber(AppDbContext db, int shopId, TxnType type)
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
        return db.Txns.AsNoTracking().Include(t => t.Party).Include(t => t.User)
            .Include(t => t.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.FieldValues).ThenInclude(v => v.FieldDef)
            .FirstOrDefault(t => t.Id == txnId);
    }

    public List<Txn> List(int shopId, DateTime from, DateTime to, TxnType? type = null, string? search = null)
    {
        using var db = _db.Create();
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var q = db.Txns.AsNoTracking().Include(t => t.Party).Include(t => t.User)
            .Where(t => t.ShopId == shopId && t.Date >= start && t.Date < end);
        if (type != null) q = q.Where(t => t.Type == type);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(t => t.Number.ToLower().Contains(s) || (t.Party != null && t.Party.Name.ToLower().Contains(s)));
        }
        return q.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).ToList();
    }
}
