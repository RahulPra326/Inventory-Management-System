using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Helpers;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

public record StatTile(string Label, string Value, bool Warn = false);

public partial class DashboardViewModel : ObservableObject
{
    public string Greeting { get; }
    public List<StatTile> Tiles { get; }
    public List<ProductStock> LowStock { get; }
    /// <summary>True for an owner whose shop has no products yet: offers sample data.</summary>
    public bool ShowSampleOffer { get; }

    private readonly Action? _reload;

    public DashboardViewModel(Action? reload = null)
    {
        _reload = reload;
        var s = AppServices.Session;
        var d = AppServices.Reports.GetDashboard(s.ShopId, DateTime.Now);
        Greeting = $"{DateTime.Now:dddd, d MMMM yyyy}";
        Tiles = new List<StatTile>
        {
            new("Today's sales", Format.Money(d.TodaySales)),
            new("Bills today", d.TodayBills.ToString()),
            new("This month's sales", Format.Money(d.MonthSales)),
            new("Active products", d.ProductCount.ToString()),
            new("Low-stock items", d.LowStockCount.ToString(), d.LowStockCount > 0),
            new("Balance due from customers", Format.Money(d.ReceivableBalance), d.ReceivableBalance > 0),
        };
        if (s.IsOwner) Tiles.Insert(4, new("Stock value (at cost)", Format.Money(d.StockValue)));
        LowStock = AppServices.Products.Search(s.ShopId, lowStockOnly: true).Take(10).ToList();
        ShowSampleOffer = s.IsOwner && d.ProductCount == 0;
    }

    [RelayCommand]
    private void LoadSampleData()
    {
        if (SampleData.Load()) _reload?.Invoke();
    }
}
