using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

public record TxnFilter(TxnType? Type, string Label);
public record StatusFilter(bool? Cancelled, string Label);

/// <summary>A bill in the history list, with the direction of the money spelled out.</summary>
public record TxnRow(Txn Txn)
{
    private static string Money(decimal d) => Helpers.Format.Money(d);
    /// <summary>Old item taken in exchange on a sale; blank otherwise.</summary>
    public string OldItemText => Txn.Type == TxnType.Sale && Txn.OldItemValue > 0 ? Money(Txn.OldItemValue) : "";
    public string PaidText =>
        Txn.Type == TxnType.OldItemPurchase && Txn.PaidAmount > 0 ? $"Out {Money(Txn.PaidAmount)}"
        : Txn.PaidAmount < 0 ? $"Out {Money(-Txn.PaidAmount)}"
        : Money(Txn.PaidAmount);
    public string TypeText => Txn.Type.Label() + (Txn.IsCancelled ? " - CANCELLED" : "");
    /// <summary>What is unpaid now, after later payments and returns.</summary>
    public string BalanceText => Txn.IsCancelled ? "Cancelled"
        : Txn.Due is not { Saved: not 0 } due ? Money(Txn.Balance)
        : due.Current > 0 ? $"Due {Money(due.Current)}"
        : due.Current < 0 ? $"To pay {Money(-due.Current)}"
        : Money(0);
}

public partial class TransactionsViewModel : ObservableObject
{
    public List<TxnFilter> Filters { get; } = new()
    {
        new(null, "All types"), new(TxnType.Sale, "Sales"), new(TxnType.Purchase, "Purchases"),
        new(TxnType.SaleReturn, "Customer returns"), new(TxnType.PurchaseReturn, "Supplier returns"),
        new(TxnType.Adjustment, "Adjustments"), new(TxnType.OldItemPurchase, "Old item purchases")
    };

    public List<StatusFilter> Statuses { get; } = new() { new(null, "With cancelled"), new(false, "Without cancelled"), new(true, "Only cancelled") };

    private readonly Action<int> _startReturn;
    [ObservableProperty] private StatusFilter _status;
    [ObservableProperty] private DateTime _from = DateTime.Today.AddDays(-30);
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private TxnFilter _filter;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private List<TxnRow> _items = new();
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(SettleCommand), nameof(ReturnCommand), nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(SettleLabel))] private TxnRow? _selected;
    [ObservableProperty] private string _summary = "";

    public bool IsOwner => AppServices.Session.IsOwner;
    private decimal SelectedDue => Selected?.Txn.Due?.Current ?? 0;
    public string SettleLabel => SelectedDue >= 0 ? "Receive payment" : Selected!.Txn.Type == TxnType.Purchase ? "Pay supplier" : "Pay customer";

    /// <param name="startReturn">Opens the returns page with a sale.</param>
    public TransactionsViewModel(Action<int> startReturn)
    {
        _startReturn = startReturn;
        _status = Statuses[0];
        _filter = Filters[0];
        Refresh();
    }

    partial void OnFromChanged(DateTime value) => Refresh();
    partial void OnToChanged(DateTime value) => Refresh();
    partial void OnFilterChanged(TxnFilter value) => Refresh();
    partial void OnStatusChanged(StatusFilter value) => Refresh();
    partial void OnSearchTextChanged(string value) => Refresh();

    private void Refresh()
    {
        var txns = AppServices.Txns.List(AppServices.Session.ShopId, From, To, Filter.Type, SearchText, Status.Cancelled);
        Items = txns.Select(t => new TxnRow(t)).ToList();
        var sum = TxnService.Summarize(txns);
        Summary = $"{Items.Count} entries · sales {Helpers.Format.Money(sum.Sales)} · purchases {Helpers.Format.Money(sum.Purchases)}";
        if (AppServices.Session.Shop!.BuysOldItems || sum.OldItemPurchases > 0)
            Summary += $" · old item purchases {Helpers.Format.Money(sum.OldItemPurchases)}";
        if (sum.OldItemsInExchange > 0) Summary += $" · old items in exchange {Helpers.Format.Money(sum.OldItemsInExchange)}";
    }

    private bool HasSelection => Selected != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open() => BillPreviewWindow.ShowFor(Selected!.Txn.Id);

    /// <summary>Refreshes the list and keeps the same bill selected.</summary>
    private void Reload()
    {
        var id = Selected?.Txn.Id;
        Refresh();
        Selected = Items.FirstOrDefault(i => i.Txn.Id == id);
    }

    private bool CanSettle => SelectedDue != 0;

    /// <summary>Receives or pays what is still unpaid on the selected bill.</summary>
    [RelayCommand(CanExecute = nameof(CanSettle))]
    private void Settle()
    {
        var txn = Selected!.Txn;
        if (txn.Party == null) { Ui.Error(PaymentService.NoParty(txn.Number)); return; }
        if (PaymentWindow.Show(txn.Party, SelectedDue > 0 ? PaymentDirection.Received : PaymentDirection.PaidOut, txn.Id)) Reload();
    }

    private bool CanReturn => Selected is { Txn: { Type: TxnType.Sale, IsCancelled: false } };

    [RelayCommand(CanExecute = nameof(CanReturn))]
    private void Return() => _startReturn(Selected!.Txn.Id);

    private bool CanCancel => IsOwner && Selected is { Txn: { IsCancelled: false } };

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        if (CancelWindow.Bill(Selected!.Txn)) Reload();
    }
}
