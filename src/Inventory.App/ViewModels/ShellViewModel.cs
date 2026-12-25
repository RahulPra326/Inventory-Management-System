using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.Core.Models;

namespace Inventory.App.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    [ObservableProperty] private object? _currentView;
    [ObservableProperty] private string _shopName = "";
    [ObservableProperty] private byte[]? _shopLogo;
    /// <summary>Key of the page on show, e.g. "Sale"; the window highlights the matching menu item.</summary>
    [ObservableProperty] private string _currentPage = "";

    public string UserLine { get; }
    public bool IsOwner => AppServices.Session.IsOwner;
    public bool BuysOldItems => AppServices.Session.Shop?.BuysOldItems == true;
    /// <summary>Tells everyone at the counter that today's backup failed or went to another folder.</summary>
    public string? BackupWarning => AppServices.BackupWarning;
    public bool HasBackupWarning => !string.IsNullOrEmpty(BackupWarning);

    /// <summary>The owner has not said yet whether the shop is GST registered; bills are taxed as before until then.</summary>
    public bool GstUnanswered => AppServices.Session.Shop is { GstRegistered: null };
    public string GstNotice => IsOwner
        ? "Is your shop registered for GST? Until you answer, tax is added to sales as before. A shop that is not registered may not charge GST."
        : "The owner has to answer whether this shop is registered for GST. Until then, tax is added to sales as before. Please tell the owner.";

    [RelayCommand]
    private void AnswerGst()
    {
        if (new Dialogs.GstWindow { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog() != true) return;
        OnPropertyChanged(nameof(GstUnanswered));
        Navigate("Dashboard"); // so that an open page does not go on with the earlier answer
    }

    [RelayCommand]
    private void CloseBackupWarning()
    {
        AppServices.BackupWarning = null;
        OnPropertyChanged(nameof(HasBackupWarning));
    }

    public string WindowTitle => $"{ShopName} - Inventory Management";

    public ShellViewModel()
    {
        var user = AppServices.Session.User!;
        ShopName = AppServices.Session.Shop!.Name;
        ShopLogo = AppServices.Session.Shop!.Logo;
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
            "OldItemPurchase" => new OldItemPurchaseViewModel(),
            "SaleReturn" => new ReturnsViewModel(),
            "Adjustment" when IsOwner => new BillingViewModel(TxnType.Adjustment),
            "Products" => new ProductsViewModel(lowStockOnly: false),
            "LowStock" => new ProductsViewModel(lowStockOnly: true),
            "Transactions" => new TransactionsViewModel(StartReturn),
            "Parties" => new PartiesViewModel(),
            "Settings" when IsOwner => new SettingsViewModel(() =>
            {
                ShopName = AppServices.Session.Shop!.Name;
                ShopLogo = AppServices.Session.Shop!.Logo;
                OnPropertyChanged(nameof(BuysOldItems));
                OnPropertyChanged(nameof(GstUnanswered));
            }),
            _ => new DashboardViewModel(() => Navigate("Dashboard")),
        };
    }

    /// <summary>Opens the returns page with this sale already picked.</summary>
    private void StartReturn(int saleId)
    {
        CurrentPage = "SaleReturn";
        CurrentView = new ReturnsViewModel(saleId);
    }
}
