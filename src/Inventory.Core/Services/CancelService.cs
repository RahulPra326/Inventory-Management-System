using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>
/// Cancels wrong bills and payments. They keep their number and stay in the history, but no longer count in stock, sales, tax or
/// balances. Only the owner may do it, and a reason is needed.
/// </summary>
public class CancelService
{
    private readonly Database _db;
    public CancelService(Database db) => _db = db;

    internal static string UserName(AppDbContext db, int userId) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.FullName != "" ? u.FullName : u.Username).FirstOrDefault() ?? "";

    private static string Check(AppDbContext db, int shopId, int userId, string reason)
    {
        if (!db.Users.Any(u => u.Id == userId && u.ShopId == shopId && u.IsActive && u.Role == UserRole.Owner))
            throw new InvalidOperationException("Only the owner can cancel.");
        reason = reason.Trim();
        return reason.Length > 0 ? reason : throw new ArgumentException("Enter the reason for cancelling.");
    }

    /// <summary>
    /// The money that changed hands on this bill and has to go back: positive = give back to the customer or supplier, negative =
    /// collect from them, 0 = nothing.
    /// </summary>
    public static decimal MoneyToGiveBack(Txn txn) => txn.Type switch
    {
        TxnType.Sale or TxnType.PurchaseReturn => txn.PaidAmount,
        TxnType.Purchase or TxnType.SaleReturn or TxnType.OldItemPurchase => -txn.PaidAmount,
        _ => 0
    };

    /// <summary>What the user has to do by hand after cancelling, in words, or "" when nothing.</summary>
    public static string WhatToSettle(Txn txn, Func<decimal, string> money)
    {
        var who = txn.Type is TxnType.Purchase or TxnType.PurchaseReturn ? "the supplier" : "the customer";
        var back = MoneyToGiveBack(txn);
        var text = back > 0 ? $"Give back {money(back)} to {who}." : back < 0 ? $"Collect {money(-back)} from {who}." : "";
        if (txn.OldItemValue > 0) text += $" Hand back the old items taken on this bill ({money(txn.OldItemValue)}).";
        if (txn.AdjustedAmount > 0) text += $" {money(txn.AdjustedAmount)} becomes unpaid again on the original bill.";
        return text.Trim();
    }

    /// <summary>Why this bill cannot be cancelled now, or null when it can.</summary>
    public string? Problem(int shopId, int txnId)
    {
        using var db = _db.Create();
        var txn = db.Txns.AsNoTracking().Include(t => t.Lines).FirstOrDefault(t => t.Id == txnId && t.ShopId == shopId);
        return txn == null ? "Bill not found." : Problem(db, txn);
    }

    private static string? Problem(AppDbContext db, Txn txn)
    {
        if (txn.IsCancelled) return $"{txn.Number} is already cancelled.";
        if (txn.Type == TxnType.Adjustment) return "A stock adjustment cannot be cancelled. Make another adjustment the other way instead.";
        var returns = db.Txns.Where(t => t.OriginalTxnId == txn.Id && t.CancelledAt == null).Select(t => t.Number).ToList();
        if (returns.Count > 0) return $"Items from {txn.Number} were returned. Cancel the return first: {string.Join(", ", returns)}.";
        var payments = db.PaymentAllocations.Where(a => a.TxnId == txn.Id)
            .Join(db.Payments.Where(p => p.CancelledAt == null), a => a.PaymentId, p => p.Id, (a, p) => p.Number).Distinct().ToList();
        if (payments.Count > 0) return $"{txn.Number} has later payments. Cancel them first, in the ledger: {string.Join(", ", payments)}.";

        var stock = ProductService.GetStockLevels(db, txn.ShopId);
        foreach (var g in txn.Lines.GroupBy(l => l.ProductId))
        {
            var change = -g.Sum(l => l.Qty);
            var now = stock.GetValueOrDefault(g.Key);
            if (change < 0 && now + change < 0)
                return $"{txn.Number} cannot be cancelled: {-change:0.###} of {db.Products.Where(p => p.Id == g.Key).Select(p => p.Name).First()} would have to " +
                       $"leave the stock, but only {now:0.###} is there. Some of it was already sold or given out.";
        }
        return null;
    }

    public void CancelBill(int shopId, int userId, int txnId, string reason)
    {
        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        reason = Check(db, shopId, userId, reason);
        var txn = db.Txns.Include(t => t.Lines).FirstOrDefault(t => t.Id == txnId && t.ShopId == shopId) ?? throw new InvalidOperationException("Bill not found.");
        if (Problem(db, txn) is { } problem) throw new InvalidOperationException(problem);
        (txn.CancelledAt, txn.CancelledByUserId, txn.CancelReason) = (DateTime.Now, userId, reason);
        db.SaveChanges();
        tx.Commit();
    }

    /// <summary>Cancels a payment; what it settled is unpaid again.</summary>
    public void CancelPayment(int shopId, int userId, int paymentId, string reason)
    {
        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        reason = Check(db, shopId, userId, reason);
        var p = db.Payments.FirstOrDefault(x => x.Id == paymentId && x.ShopId == shopId) ?? throw new InvalidOperationException("Payment not found.");
        if (p.IsCancelled) throw new InvalidOperationException($"{p.Number} is already cancelled.");
        (p.CancelledAt, p.CancelledByUserId, p.CancelReason) = (DateTime.Now, userId, reason);
        db.SaveChanges();
        tx.Commit();
    }
}
