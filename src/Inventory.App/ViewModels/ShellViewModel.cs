using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.Core.Models;

namespace Inventory.App.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    [ObservableProperty] private object? _currentView;
    [ObservableProperty] private string _shopName = "";
    /// <summary>Key of the page on show, e.g. "Sale"; the window highlights the matching menu item.</summary>
    [ObservableProperty] private string _currentPage = "";

    public string UserLine { get; }
    public bool IsOwner => AppServices.Session.IsOwner;
    public string WindowTitle => $"{ShopName} - Inventory Management";

    public ShellViewModel()
    {
        var user = AppServices.Session.User!;
        ShopName = AppServices.Session.Shop!.Name;
        UserLine = $"{(string.IsNullOrEmpty(user.FullName) ? user.Username : user.FullName)} · {user.Role}";
        Navigate("Dashboard");
    }

    partial void OnShopNameChanged(string value) => OnPropertyChanged(nameof(WindowTitle));

    [RelayCommand]
    private void Navigate(string page)
    {
        CurrentPage = page;
        CurrentView = page switch
        {
            "Sale" => new BillingViewModel(TxnType.Sale),
            "Purchase" => new BillingViewModel(TxnType.Purchase),
            "SaleReturn" => new BillingViewModel(TxnType.SaleReturn),
            "Adjustment" when IsOwner => new BillingViewModel(TxnType.Adjustment),
            "Products" => new ProductsViewModel(lowStockOnly: false),
            "LowStock" => new ProductsViewModel(lowStockOnly: true),
            "Transactions" => new TransactionsViewModel(),
            "Parties" => new PartiesViewModel(),
            "Settings" when IsOwner => new SettingsViewModel(() => ShopName = AppServices.Session.Shop!.Name),
            _ => new DashboardViewModel(() => Navigate("Dashboard")),
        };
    }
}
