using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>Amounts of a line, or of the part of it that is returned.</summary>
public record ReturnAmounts(decimal Gross, decimal ItemDiscount, decimal BillDiscount, decimal Tax)
{
    public decimal Total => Gross - BillDiscount + Tax;
    public static ReturnAmounts operator +(ReturnAmounts a, ReturnAmounts b) =>
        new(a.Gross + b.Gross, a.ItemDiscount + b.ItemDiscount, a.BillDiscount + b.BillDiscount, a.Tax + b.Tax);
    public static ReturnAmounts operator -(ReturnAmounts a, ReturnAmounts b) =>
        new(a.Gross - b.Gross, a.ItemDiscount - b.ItemDiscount, a.BillDiscount - b.BillDiscount, a.Tax - b.Tax);
    public static ReturnAmounts Zero { get; } = new(0, 0, 0, 0);
}

/// <summary>A line of a sale with what is left of it to return.</summary>
/// <param name="Sold">Quantity on the bill.</param>
/// <param name="Returned">Quantity given back in earlier returns.</param>
/// <param name="Whole">Amounts of the whole line on the bill.</param>
/// <param name="Rest">Amounts of the line that earlier returns have not reversed yet.</param>
public record ReturnableLine(TxnLine Line, decimal Sold, decimal Returned, ReturnAmounts Whole, ReturnAmounts Rest, bool DiscountBeforeTax)
{
    public decimal Left => Sold - Returned;

    /// <summary>
    /// The bill's own amounts for this quantity. The last part gets whatever is left, so all returns together reverse the line exactly.
    /// </summary>
    public ReturnAmounts For(decimal qty)
    {
        if (qty == 0) return ReturnAmounts.Zero;
        if (qty == Left) return Rest;
        decimal Part(decimal whole, decimal rest) => Math.Min(rest, TxnService.Round(whole * qty / Sold));
        var gross = Part(Whole.Gross, Rest.Gross);
        var tax = Part(Whole.Tax, Rest.Tax);
        // Rounding must not leave more discount for the last part than there is amount to take it from.
        var least = Rest.BillDiscount - (Rest.Gross - gross) - (DiscountBeforeTax ? 0 : Rest.Tax - tax);
        return new(gross, Part(Whole.ItemDiscount, Rest.ItemDiscount), Math.Max(least, Part(Whole.BillDiscount, Rest.BillDiscount)), tax);
    }
}

/// <summary>A sale that items can be returned from.</summary>
/// <param name="Due">What the customer still owes on it.</param>
public record ReturnableBill(Txn Bill, IReadOnlyList<ReturnableLine> Lines, decimal Due)
{
    /// <summary>Totals for the quantities to return, by the sale's line id.</summary>
    public ReturnAmounts Calculate(IReadOnlyDictionary<int, decimal> quantities) =>
        Lines.Aggregate(ReturnAmounts.Zero, (sum, l) => sum + l.For(Math.Clamp(quantities.GetValueOrDefault(l.Line.Id), 0, l.Left)));
}

public class ReturnInput
{
    public int OriginalTxnId { get; set; }
    public DateTime Date { get; set; } = DateTime.Now;
    /// <summary>Quantity to return by the sale's line id.</summary>
    public Dictionary<int, decimal> Quantities { get; set; } = new();
    /// <summary>How much to take off what is unpaid on the bill. Null = as much as possible.</summary>
    public decimal? ReduceDue { get; set; }
    /// <summary>Money given back now. Null = all that is left after ReduceDue. Anything less stays payable to the customer.</summary>
    public decimal? Refund { get; set; }
    public PaymentMode PaymentMode { get; set; }
    /// <summary>The customer, used only when the sale was saved without one and not everything is given back now.</summary>
    public int? PartyId { get; set; }
    public string Notes { get; set; } = "";
}

/// <summary>Customer returns made from the original bill, at that bill's price, discounts and tax and never at today's rate.</summary>
public class ReturnService
{
    private readonly Database _db;
    public ReturnService(Database db) => _db = db;

    /// <summary>Sales that are not cancelled, newest first, by bill number, customer name or phone.</summary>
    public List<Txn> FindSales(int shopId, string? text, int take = 30)
    {
        using var db = _db.Create();
        var q = db.Txns.AsNoTracking().Include(t => t.Party).Where(t => t.ShopId == shopId && t.Type == TxnType.Sale && t.CancelledAt == null);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var s = text.Trim().ToLower();
            q = q.Where(t => t.Number.ToLower().Contains(s) || (t.Party != null && (t.Party.Name.ToLower().Contains(s) || t.Party.Phone.Contains(s))));
        }
        return q.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).Take(take).ToList();
    }

    public ReturnableBill GetBill(int shopId, int txnId)
    {
        using var db = _db.Create();
        return GetBill(db, shopId, txnId);
    }

    private static ReturnableBill GetBill(AppDbContext db, int shopId, int txnId)
    {
        var bill = TxnService.Load(db, txnId);
        if (bill == null || bill.ShopId != shopId || bill.Type != TxnType.Sale) throw new InvalidOperationException("The sale was not found.");
        if (bill.IsCancelled) throw new InvalidOperationException($"{bill.Number} is cancelled, so nothing can be returned from it.");

        var earlier = db.Txns.AsNoTracking().Where(t => t.OriginalTxnId == txnId && t.CancelledAt == null).SelectMany(t => t.Lines).ToList()
            .Where(l => l.OriginalLineId != null).ToLookup(l => l.OriginalLineId!.Value);
        // An old bill has its discount only on the whole bill, after tax: spread it over what each line came to with tax.
        var old = bill.Format == BillFormat.Old;
        var oldShares = old ? TxnService.Spread(bill.Discount, bill.Lines.Select(l => l.LineTotal).ToList()) : null;
        var lines = bill.Lines.Select((l, i) =>
        {
            var whole = Amounts(l) with { BillDiscount = oldShares?[i] ?? l.BillDiscount };
            var before = earlier[l.Id].ToList();
            return new ReturnableLine(l, Math.Abs(l.Qty), before.Sum(b => Math.Abs(b.Qty)), whole,
                before.Aggregate(whole, (rest, b) => rest - Amounts(b)), !old);
        }).ToList();
        return new ReturnableBill(bill, lines, Math.Max(0, bill.Due!.Current));
    }

    private static ReturnAmounts Amounts(TxnLine l) => new(l.Gross, l.Discount, l.BillDiscount, l.TaxAmount);

    /// <summary>Saves the return and puts the goods back into stock. Old items taken in exchange on the sale are not touched.</summary>
    public Txn Save(int shopId, int userId, ReturnInput input)
    {
        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        var source = GetBill(db, shopId, input.OriginalTxnId);
        var bill = source.Bill;

        var quantities = input.Quantities.Where(q => q.Value != 0).ToDictionary(q => q.Key, q => q.Value);
        if (quantities.Count == 0) throw new ArgumentException("Enter the quantity to return for at least one item.");
        foreach (var (lineId, qty) in quantities)
        {
            var line = source.Lines.FirstOrDefault(l => l.Line.Id == lineId) ?? throw new ArgumentException($"An item is not on {bill.Number}.");
            if (qty < 0) throw new ArgumentException("Quantity must be positive.");
            if (qty > line.Left)
                throw new ArgumentException($"{line.Line.Product?.Name}: {line.Sold:0.###} sold on {bill.Number}" +
                    (line.Returned > 0 ? $" and {line.Returned:0.###} already returned" : "") + $", so at most {line.Left:0.###} can be returned.");
        }

        var totals = source.Calculate(quantities);
        var reduce = TxnService.Round(input.ReduceDue ?? Math.Min(source.Due, totals.Total));
        if (reduce < 0) throw new ArgumentException("The amount taken off the unpaid balance cannot be negative.");
        if (reduce > source.Due) throw new ArgumentException($"Only {source.Due:N2} is unpaid on {bill.Number}.");
        if (reduce > totals.Total) throw new ArgumentException($"The returned items come to {totals.Total:N2}, so no more than that can be taken off.");
        var toRefund = totals.Total - reduce;
        var refund = TxnService.Round(input.Refund ?? toRefund);
        if (TxnService.PaymentProblem(TxnType.SaleReturn, toRefund, false, refund) is { } problem) throw new ArgumentException(problem);
        var partyId = bill.PartyId ?? (refund < toRefund ? input.PartyId : null);
        if (partyId == null && TxnService.CustomerNeeded(TxnType.SaleReturn, toRefund, false, refund) is { } needed) throw new ArgumentException(needed);
        if (bill.PartyId == null && partyId != null && !db.Parties.Any(p => p.Id == partyId && p.ShopId == shopId && p.Type == PartyType.Customer))
            throw new ArgumentException("Pick a customer, not a supplier.");

        var txn = new Txn
        {
            ShopId = shopId, UserId = userId, Type = TxnType.SaleReturn, Date = input.Date, PartyId = partyId, OriginalTxnId = bill.Id,
            Format = bill.Format == BillFormat.Old ? BillFormat.ReturnOfOldBill : BillFormat.Current,
            // The return reverses the tax of that bill, whatever the shop's GST setting is today.
            GstRegistered = bill.GstRegistered, ShopTaxNumber = bill.ShopTaxNumber,
            Subtotal = totals.Gross, Discount = totals.BillDiscount, Tax = totals.Tax, Total = totals.Total,
            AdjustedAmount = reduce, PaidAmount = refund, PaymentMode = input.PaymentMode, RateUsed = bill.RateUsed, Notes = input.Notes.Trim(),
            Number = TxnService.NextNumber(db, shopId, TxnType.SaleReturn),
            Lines = source.Lines.Where(l => quantities.ContainsKey(l.Line.Id)).Select(l =>
            {
                var qty = quantities[l.Line.Id];
                var a = l.For(qty);
                return new TxnLine
                {
                    ProductId = l.Line.ProductId, OriginalLineId = l.Line.Id, Qty = qty, Rate = l.Line.Rate, Weight = l.Line.Weight,
                    RatePerGram = l.Line.RatePerGram, MakingCharge = l.Line.MakingCharge, MakingPercent = l.Line.MakingPercent,
                    TaxRate = l.Line.TaxRate, Discount = a.ItemDiscount, BillDiscount = a.BillDiscount, TaxAmount = a.Tax, LineTotal = a.Total
                };
            }).ToList()
        };
        db.Txns.Add(txn);
        db.SaveChanges();
        tx.Commit();
        return txn;
    }
}
