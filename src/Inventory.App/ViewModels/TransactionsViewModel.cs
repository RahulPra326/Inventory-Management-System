using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;

namespace Inventory.App.ViewModels;

public record TxnFilter(TxnType? Type, string Label);

public partial class TransactionsViewModel : ObservableObject
{
    public List<TxnFilter> Filters { get; } = new()
    {
        new(null, "All types"), new(TxnType.Sale, "Sales"), new(TxnType.Purchase, "Purchases"),
        new(TxnType.SaleReturn, "Customer returns"), new(TxnType.PurchaseReturn, "Supplier returns"),
        new(TxnType.Adjustment, "Adjustments")
    };

    [ObservableProperty] private DateTime _from = DateTime.Today.AddDays(-30);
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private TxnFilter _filter;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private List<Txn> _items = new();
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(OpenCommand))] private Txn? _selected;
    [ObservableProperty] private string _summary = "";

    public TransactionsViewModel()
    {
        _filter = Filters[0];
        Refresh();
    }

    partial void OnFromChanged(DateTime value) => Refresh();
    partial void OnToChanged(DateTime value) => Refresh();
    partial void OnFilterChanged(TxnFilter value) => Refresh();
    partial void OnSearchTextChanged(string value) => Refresh();

    private void Refresh()
    {
        Items = AppServices.Txns.List(AppServices.Session.ShopId, From, To, Filter.Type, SearchText);
        var sales = Items.Where(t => t.Type == TxnType.Sale).Sum(t => t.Total);
        var purchases = Items.Where(t => t.Type == TxnType.Purchase).Sum(t => t.Total);
        Summary = $"{Items.Count} entries · sales {Helpers.Format.Money(sales)} · purchases {Helpers.Format.Money(purchases)}";
    }

    private bool HasSelection => Selected != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open() => BillPreviewWindow.ShowFor(Selected!.Id);
}
