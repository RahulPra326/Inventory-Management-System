using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>
/// One bill or payment in a ledger. Debit = the party owes the shop more, credit = less. A bill that was partly paid when it was
/// made has both. Balance runs on: positive = the party owes the shop, negative = the shop owes the party.
/// </summary>
public record LedgerRow(DateTime Date, string Number, string Description, decimal Debit, decimal Credit, decimal Balance, int? TxnId, int? PaymentId,
    bool Cancelled = false);

public record Ledger(Party Party, DateTime From, DateTime To, decimal Opening, IReadOnlyList<LedgerRow> Rows, PartyDues DuesNow)
{
    public decimal Closing => Rows.Count > 0 ? Rows[^1].Balance : Opening;
    public decimal TotalDebit => Rows.Sum(r => r.Debit);
    public decimal TotalCredit => Rows.Sum(r => r.Credit);
}

/// <summary>The account of one customer or supplier. Cancelled bills and payments are left out, or on request shown without an amount.</summary>
public class LedgerService
{
    private readonly Database _db;
    public LedgerService(Database db) => _db = db;

    public Ledger Get(int shopId, int partyId, DateTime from, DateTime to, bool showCancelled = false)
    {
        using var db = _db.Create();
        var party = db.Parties.AsNoTracking().First(p => p.Id == partyId && p.ShopId == shopId);
        var bills = db.Txns.AsNoTracking().Where(t => t.ShopId == shopId && t.PartyId == partyId && (showCancelled || t.CancelledAt == null)).ToList();
        var ids = bills.Select(t => t.Id).ToHashSet();
        var payments = db.Payments.AsNoTracking().Where(p => p.ShopId == shopId && p.PartyId == partyId && (showCancelled || p.CancelledAt == null)).ToList();
        static string Mark(string text, decimal amount, string reason) => $"{text} {amount:N2}, CANCELLED: {reason}";
        var rows = bills.Select(t =>
            {
                if (t.IsCancelled) return (Order: 0, t.Id, Row: new LedgerRow(t.Date, t.Number, Mark(t.Type.Label(), t.Total, t.CancelReason), 0, 0, 0, t.Id, null, true));
                var (debit, credit) = Amounts(t);
                // The bill it was taken off has no customer, so that part was never in anyone's ledger.
                if (t.OriginalTxnId is { } original && !ids.Contains(original)) credit -= t.AdjustedAmount;
                return (Order: 0, t.Id, Row: new LedgerRow(t.Date, t.Number, t.Type.Label(), debit, credit, 0, t.Id, null));
            })
            .Concat(payments.Select(p => (Order: 1, p.Id, Row: p.IsCancelled
                ? new LedgerRow(p.Date, p.Number, Mark(p.Direction.Label(), p.Amount, p.CancelReason), 0, 0, 0, null, p.Id, true)
                : new LedgerRow(p.Date, p.Number, $"{p.Direction.Label()} ({p.Mode.Label()})",
                p.Direction == PaymentDirection.PaidOut ? p.Amount : 0, p.Direction == PaymentDirection.Received ? p.Amount : 0, 0, null, p.Id))))
            // A date picked by hand has no time, so within a day bills come before payments.
            .OrderBy(x => x.Row.Date.Date).ThenBy(x => x.Order).ThenBy(x => x.Row.Date).ThenBy(x => x.Id).Select(x => x.Row);

        decimal balance = 0, opening = 0;
        var shown = new List<LedgerRow>();
        foreach (var r in rows)
        {
            if (r.Date.Date > to.Date) break;
            balance += r.Debit - r.Credit;
            if (r.Date.Date < from.Date) opening = balance;
            else shown.Add(r with { Balance = balance });
        }
        var now = BalanceService.Load(db, shopId, partyId).Values.Select(b => b.Current).ToList();
        return new Ledger(party, from.Date, to.Date, opening, shown, new PartyDues(now.Sum(d => Math.Max(0, d)), now.Sum(d => Math.Max(0, -d))));
    }

    /// <summary>
    /// What a bill adds to each side, so that the ledger always ends at what is unpaid now. Where a bill has more paid than was due
    /// (allowed on plain bills), or an older return has less paid than was due, nothing was recorded as owed, so it counts as settled.
    /// </summary>
    private static (decimal debit, decimal credit) Amounts(Txn t)
    {
        switch (t.Type)
        {
            case TxnType.Sale:
                var debit = t.Total + Math.Max(0, -t.PaidAmount);
                return (debit, debit - t.SavedDue);
            case TxnType.PurchaseReturn:
                return (t.Total, t.Total - t.SavedDue);
            case TxnType.Purchase or TxnType.OldItemPurchase or TxnType.SaleReturn:
                // What a return took off the original bill is on the credit side only: it lowers what the customer owes.
                return (t.Total - t.AdjustedAmount + t.SavedDue, t.Total);
            default:
                return (0, 0);
        }
    }
}
