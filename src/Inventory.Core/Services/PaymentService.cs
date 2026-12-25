using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>A bill with something still unpaid. Due is always positive; the payment's direction says who owes it.</summary>
public record OpenBill(int TxnId, string Number, DateTime Date, TxnType Type, decimal Total, decimal Due);

public class PaymentInput
{
    public int PartyId { get; set; }
    public PaymentDirection Direction { get; set; }
    public DateTime Date { get; set; } = DateTime.Now;
    public decimal Amount { get; set; }
    public PaymentMode Mode { get; set; }
    public string Note { get; set; } = "";
    /// <summary>How much goes to which bill. Leave empty to settle the oldest bills first.</summary>
    public Dictionary<int, decimal> Allocations { get; set; } = new();
}

/// <summary>What a customer or supplier owes the shop, and what the shop owes them. The two are kept apart.</summary>
public record PartyDues(decimal OwesShop, decimal OwedByShop);

/// <summary>Payments of old balances: money received from customers and suppliers, and money paid out to them.</summary>
public class PaymentService
{
    private readonly Database _db;
    public PaymentService(Database db) => _db = db;

    public static string Prefix(PaymentDirection direction) => direction == PaymentDirection.Received ? "RC-" : "PV-";

    /// <summary>The ways a payment can be made. Credit is not one: it means that nothing was paid.</summary>
    public static IReadOnlyList<PaymentMode> Modes { get; } = Enum.GetValues<PaymentMode>().Where(m => m != PaymentMode.Credit).ToList();

    /// <summary>Bills a payment in this direction can settle, oldest first.</summary>
    public List<OpenBill> OpenBills(int shopId, int partyId, PaymentDirection direction)
    {
        using var db = _db.Create();
        return OpenBills(db, shopId, partyId, direction);
    }

    private static List<OpenBill> OpenBills(AppDbContext db, int shopId, int partyId, PaymentDirection direction)
    {
        var sign = direction == PaymentDirection.Received ? 1 : -1;
        var due = BalanceService.Load(db, shopId, partyId);
        return db.Txns.AsNoTracking().Where(t => t.ShopId == shopId && t.PartyId == partyId)
            .Select(t => new { t.Id, t.Number, t.Date, t.Type, t.Total }).AsEnumerable()
            .Select(t => new OpenBill(t.Id, t.Number, t.Date, t.Type, t.Total, sign * due[t.Id].Current))
            .Where(b => b.Due > 0).OrderBy(b => b.Date).ThenBy(b => b.TxnId).ToList();
    }

    /// <summary>Dues of every party that has bills.</summary>
    public Dictionary<int, PartyDues> Dues(int shopId)
    {
        using var db = _db.Create();
        var due = BalanceService.Load(db, shopId);
        return db.Txns.Where(t => t.ShopId == shopId && t.PartyId != null).Select(t => new { t.Id, t.PartyId }).AsEnumerable()
            .GroupBy(t => t.PartyId!.Value, t => due[t.Id].Current)
            .ToDictionary(g => g.Key, g => new PartyDues(g.Sum(d => Math.Max(0, d)), g.Sum(d => Math.Max(0, -d))));
    }

    /// <summary>Settles the bills in the order given (oldest first) until the amount is used up.</summary>
    public static Dictionary<int, decimal> Allocate(IEnumerable<OpenBill> bills, decimal amount)
    {
        var result = new Dictionary<int, decimal>();
        foreach (var b in bills)
        {
            if (amount <= 0) break;
            result[b.TxnId] = Math.Min(amount, b.Due);
            amount -= result[b.TxnId];
        }
        return result;
    }

    public Payment Save(int shopId, int userId, PaymentInput input)
    {
        var amount = TxnService.Round(input.Amount);
        if (amount <= 0) throw new ArgumentException("Enter an amount above zero.");
        if (!Modes.Contains(input.Mode)) throw new ArgumentException("Choose how the money was paid: cash, card, UPI or bank transfer.");

        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        if (!db.Parties.Any(p => p.Id == input.PartyId && p.ShopId == shopId)) throw new ArgumentException("Pick the customer or supplier.");
        var open = OpenBills(db, shopId, input.PartyId, input.Direction);
        var split = input.Allocations.Where(a => a.Value != 0).ToDictionary(a => a.Key, a => TxnService.Round(a.Value));
        foreach (var (txnId, part) in split)
        {
            if (part < 0) throw new ArgumentException("An amount set against a bill cannot be negative.");
            var bill = open.FirstOrDefault(b => b.TxnId == txnId) ?? throw new ArgumentException(NotOpen(db, shopId, txnId));
            if (part > bill.Due) throw new ArgumentException($"{part:N2} is more than what is unpaid on {bill.Number} ({bill.Due:N2}).");
        }
        var outstanding = open.Sum(b => b.Due);
        if (amount > outstanding)
            throw new ArgumentException(outstanding == 0 ? "Nothing is unpaid, so there is nothing to settle."
                : $"The amount ({amount:N2}) is more than what is unpaid ({outstanding:N2}).");
        if (split.Count == 0) split = Allocate(open, amount);
        if (split.Values.Sum() != amount)
            throw new ArgumentException($"The amounts set against the bills add up to {split.Values.Sum():N2}, but the payment is {amount:N2}.");

        var payment = new Payment
        {
            ShopId = shopId, UserId = userId, PartyId = input.PartyId, Direction = input.Direction, Date = input.Date, Amount = amount,
            Mode = input.Mode, Note = input.Note.Trim(), Number = NextNumber(db, shopId, input.Direction),
            Allocations = split.Select(a => new PaymentAllocation { TxnId = a.Key, Amount = a.Value }).ToList()
        };
        db.Payments.Add(payment);
        db.SaveChanges();
        tx.Commit();
        return payment;
    }

    /// <summary>Why a payment cannot go to this bill.</summary>
    private static string NotOpen(AppDbContext db, int shopId, int txnId)
    {
        var bill = db.Txns.Where(t => t.Id == txnId && t.ShopId == shopId).Select(t => new { t.Number, t.PartyId, t.CancelledAt }).FirstOrDefault();
        return bill == null ? "Bill not found."
            : bill.CancelledAt != null ? $"{bill.Number} is cancelled."
            : bill.PartyId == null ? NoParty(bill.Number)
            : $"{bill.Number} is not a bill of this customer or supplier, or nothing is unpaid on it.";
    }

    /// <summary>A bill without a customer cannot be settled later, because there is no ledger the payment could go into.</summary>
    public static string NoParty(string number) =>
        $"{number} was saved without a customer, so a payment cannot be recorded against it. " +
        "The owner can cancel it and make the bill again with the customer's name.";

    private static string NextNumber(AppDbContext db, int shopId, PaymentDirection direction)
    {
        var prefix = Prefix(direction);
        var last = db.Payments.Where(p => p.ShopId == shopId && p.Direction == direction)
            .OrderByDescending(p => p.Id).Select(p => p.Number).FirstOrDefault();
        var n = last != null && int.TryParse(last.AsSpan(prefix.Length), out var x) ? x : 0;
        return $"{prefix}{n + 1:D6}";
    }

    public Payment? Get(int paymentId)
    {
        using var db = _db.Create();
        var p = db.Payments.AsNoTracking().Include(x => x.Party).Include(x => x.User).Include(x => x.Allocations).FirstOrDefault(x => x.Id == paymentId);
        if (p == null) return null;
        var ids = p.Allocations.Select(a => a.TxnId).ToList();
        var numbers = db.Txns.Where(t => ids.Contains(t.Id)).ToDictionary(t => t.Id, t => t.Number);
        foreach (var a in p.Allocations) a.TxnNumber = numbers.GetValueOrDefault(a.TxnId, "");
        return p;
    }
}
