using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

public record DashboardSummary(decimal TodaySales, int TodayBills, decimal MonthSales, int ProductCount,
    int LowStockCount, decimal StockValue, decimal ReceivableBalance);

public class ReportService
{
    private readonly Database _db;
    public ReportService(Database db) => _db = db;

    public DashboardSummary GetDashboard(int shopId, DateTime today)
    {
        using var db = _db.Create();
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var sales = db.Txns.AsNoTracking()
            .Where(t => t.ShopId == shopId && t.Type == TxnType.Sale && t.Date >= monthStart)
            .Select(t => new { t.Date, t.Total, t.PaidAmount }).ToList();
        var returns = db.Txns.AsNoTracking()
            .Where(t => t.ShopId == shopId && t.Type == TxnType.SaleReturn && t.Date >= monthStart)
            .Select(t => new { t.Date, t.Total }).ToList();
        var todays = sales.Where(s => s.Date.Date == today.Date).ToList();

        var receivable = db.Txns.AsNoTracking().Where(t => t.ShopId == shopId && t.Type == TxnType.Sale)
            .Select(t => new { t.Total, t.PaidAmount }).AsEnumerable().Sum(t => t.Total - t.PaidAmount);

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
            receivable);
    }
}
