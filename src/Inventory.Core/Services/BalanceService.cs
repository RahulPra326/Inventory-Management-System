using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>
/// The one place where it is worked out what is unpaid now: what was unpaid when the bill was saved, less later payments and less
/// what customer returns took off. The dashboard, history, ledger, payments and prints all use it. Saved bills are never changed.
/// </summary>
public static class BalanceService
{
    /// <summary>The balance of every bill of the shop, or only of one party's bills or one bill. A cancelled bill has none.</summary>
    internal static Dictionary<int, TxnBalance> Load(AppDbContext db, int shopId, int? partyId = null, int? txnId = null)
    {
        var bills = db.Txns.AsNoTracking().Where(t => t.ShopId == shopId);
        if (partyId != null) bills = bills.Where(t => t.PartyId == partyId);
        if (txnId != null) bills = bills.Where(t => t.Id == txnId);

        // Decimals are stored as TEXT in SQLite, so sums are done here to stay exact.
        var paid = db.PaymentAllocations.Where(a => txnId == null || a.TxnId == txnId)
            .Join(db.Payments.Where(p => p.ShopId == shopId && p.CancelledAt == null), a => a.PaymentId, p => p.Id, (a, p) => new { a.TxnId, a.Amount })
            .AsEnumerable().GroupBy(a => a.TxnId).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
        var returned = db.Txns.Where(t => t.ShopId == shopId && t.OriginalTxnId != null && t.CancelledAt == null && (txnId == null || t.OriginalTxnId == txnId))
            .Select(t => new { t.OriginalTxnId, t.AdjustedAmount })
            .AsEnumerable().GroupBy(t => t.OriginalTxnId!.Value).ToDictionary(g => g.Key, g => g.Sum(t => t.AdjustedAmount));

        return bills.Select(t => new Txn
            {
                Id = t.Id, Type = t.Type, Format = t.Format, PartyId = t.PartyId, Total = t.Total, OldItemValue = t.OldItemValue,
                AdjustedAmount = t.AdjustedAmount, PaidAmount = t.PaidAmount, CancelledAt = t.CancelledAt
            }).AsEnumerable()
            .ToDictionary(t => t.Id, t => t.IsCancelled ? new TxnBalance(0)
                : new TxnBalance(t.SavedDue, paid.GetValueOrDefault(t.Id), returned.GetValueOrDefault(t.Id)));
    }
}
