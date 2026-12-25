using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

public record DashboardSummary(decimal TodaySales, int TodayBills, decimal MonthSales, int ProductCount,
    int LowStockCount, decimal StockValue, decimal ReceivableBalance,
    decimal PayableToCustomers, decimal PayableToSuppliers = 0);

public class ReportService
{
    private readonly Database _db;
    public ReportService(Database db) => _db = db;

    public DashboardSummary GetDashboard(int shopId, DateTime today)
    {
        using var db = _db.Create();
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var sales = db.Txns.AsNoTracking()
            .Where(t => t.ShopId == shopId && t.Type == TxnType.Sale && t.Date >= monthStart && t.CancelledAt == null)
            .Select(t => new { t.Date, t.Total, t.PaidAmount }).ToList();
        var returns = db.Txns.AsNoTracking()
            .Where(t => t.ShopId == shopId && t.Type == TxnType.SaleReturn && t.Date >= monthStart && t.CancelledAt == null)
            .Select(t => new { t.Date, t.Total }).ToList();
        var todays = sales.Where(s => s.Date.Date == today.Date).ToList();

        // What customers owe and what the shop owes them are kept apart, never set off against each other.
        var types = db.Txns.Where(t => t.ShopId == shopId).Select(t => new { t.Id, t.Type }).ToDictionary(t => t.Id, t => t.Type);
        var due = BalanceService.Load(db, shopId).Select(b => (Type: types[b.Key], b.Value.Current)).ToList();
        var customers = due.Where(d => d.Type is not (TxnType.Purchase or TxnType.PurchaseReturn)).Select(d => d.Current).ToList();

        var stock = ProductService.GetStockLevels(db, shopId);
        var products = db.Products.AsNoTracking().Where(p => p.ShopId == shopId && p.IsActive)
            .Select(p => new { p.Id, p.CostPrice, p.ReorderLevel }).ToList();

        return new DashboardSummary(
            todays.Sum(s => s.Total) - returns.Where(r => r.Date.Date == today.Date).Sum(r => r.Total),
            todays.Count,
            sales.Sum(s => s.Total) - returns.Sum(r => r.Total),
            products.Count,
            products.Count(p => p.ReorderLevel > 0 && stock.GetValueOrDefault(p.Id) <= p.ReorderLevel),
            products.Sum(p => Math.Max(0, stock.GetValueOrDefault(p.Id)) * p.CostPrice),
            customers.Sum(d => Math.Max(0, d)),
            customers.Sum(d => Math.Max(0, -d)),
            due.Where(d => d.Type == TxnType.Purchase).Sum(d => -d.Current));
    }
}
