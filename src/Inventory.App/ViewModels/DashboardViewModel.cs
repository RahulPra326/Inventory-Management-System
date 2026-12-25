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
    /// <summary>In-stock items expiring within 30 days (shops with expiry tracking switched on).</summary>
    public List<ExpiringItem> Expiring { get; } = new();
    public bool ShowExpiring { get; }
    /// <summary>True for an owner whose shop has no products yet: offers sample data.</summary>
    public bool ShowSampleOffer { get; }

    /// <summary>Today's rates, for shops that price by weight. Staff can change them too.</summary>
    public RatesViewModel? Rates { get; }
    public bool ShowRates => Rates != null;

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
        if (s.Shop!.BuysOldItems || d.PayableToCustomers > 0)
            Tiles.Add(new("Payable to customers", Format.Money(d.PayableToCustomers), d.PayableToCustomers > 0));
        if (d.PayableToSuppliers > 0) Tiles.Add(new("Payable to suppliers", Format.Money(d.PayableToSuppliers), true));
        if (s.IsOwner) Tiles.Insert(4, new("Stock value (at cost)", Format.Money(d.StockValue)));
        LowStock = AppServices.Products.Search(s.ShopId, lowStockOnly: true).Take(10).ToList();
        if (s.Shop.TrackExpiry)
        {
            Expiring = AppServices.Products.ExpiringSoon(s.ShopId, DateTime.Today, 30);
            ShowExpiring = true;
            Tiles.Add(new("Expiring in 30 days", Expiring.Count.ToString(), Expiring.Count > 0));
        }
        if (s.Shop.PricingMode == Inventory.Core.Models.PricingMode.RateBased)
            Rates = new RatesViewModel(canEditRows: false);
        ShowSampleOffer = s.IsOwner && d.ProductCount == 0;
    }

    [RelayCommand]
    private void LoadSampleData()
    {
        if (SampleData.Load()) _reload?.Invoke();
    }
}
