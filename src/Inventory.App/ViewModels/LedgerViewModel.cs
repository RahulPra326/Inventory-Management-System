using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

/// <summary>The account of one customer or supplier: bills, payments and what is unpaid.</summary>
public partial class LedgerViewModel : ObservableObject
{
    private readonly AppSession _s = AppServices.Session;
    private readonly Party _party;

    [ObservableProperty] private DateTime _from = DateTime.Today.AddYears(-1);
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private bool _showCancelled;
    [ObservableProperty] private Ledger _ledger = null!;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(CancelCommand))] private LedgerRow? _selected;

    public bool IsOwner => _s.IsOwner;
    public string Title => $"Ledger of {_party.Name}";
    public string PayLabel => _party.Type == PartyType.Supplier ? "Pay supplier" : "Pay customer";
    public string OpeningText => $"Opening balance {BalanceText(Ledger.Opening)}";
    public string ClosingText => $"Closing balance {BalanceText(Ledger.Closing)}";
    public string TotalsText => $"Debit {Helpers.Format.Money(Ledger.TotalDebit)}  ·  Credit {Helpers.Format.Money(Ledger.TotalCredit)}";
    public string DuesText
    {
        get
        {
            var d = Ledger.DuesNow;
            var owes = $"{_party.Name} owes you {Helpers.Format.Money(d.OwesShop)}.";
            var owed = $"You owe {_party.Name} {Helpers.Format.Money(d.OwedByShop)}.";
            return d.OwesShop > 0 && d.OwedByShop > 0 ? $"{owes} {owed}" : d.OwesShop > 0 ? owes : d.OwedByShop > 0 ? owed : "Nothing is unpaid.";
        }
    }

    public static string BalanceText(decimal balance) =>
        Helpers.Format.Money(Math.Abs(balance)) + (balance > 0 ? " Dr" : balance < 0 ? " Cr" : "");

    public LedgerViewModel(Party party)
    {
        _party = party;
        Refresh();
    }

    partial void OnFromChanged(DateTime value) => Refresh();
    partial void OnToChanged(DateTime value) => Refresh();
    partial void OnShowCancelledChanged(bool value) => Refresh();

    private void Refresh()
    {
        Ledger = AppServices.Ledgers.Get(_s.ShopId, _party.Id, From, To, ShowCancelled);
        foreach (var n in new[] { nameof(OpeningText), nameof(ClosingText), nameof(TotalsText), nameof(DuesText) }) OnPropertyChanged(n);
        ReceiveCommand.NotifyCanExecuteChanged();
        PayCommand.NotifyCanExecuteChanged();
    }

    private bool CanReceive => Ledger.DuesNow.OwesShop > 0;
    private bool CanPay => Ledger.DuesNow.OwedByShop > 0;

    [RelayCommand(CanExecute = nameof(CanReceive))]
    private void Receive() { if (PaymentWindow.Show(_party, PaymentDirection.Received)) Refresh(); }

    [RelayCommand(CanExecute = nameof(CanPay))]
    private void Pay() { if (PaymentWindow.Show(_party, PaymentDirection.PaidOut)) Refresh(); }

    private bool HasSelection => Selected != null;
    private bool CanCancel => Selected is { Cancelled: false };

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open()
    {
        if (Selected!.PaymentId is { } payment) BillPreviewWindow.ShowPayment(payment);
        else BillPreviewWindow.ShowFor(Selected.TxnId!.Value);
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        var done = Selected!.PaymentId is { } payment
            ? CancelWindow.Payment(AppServices.Payments.Get(payment)!)
            : CancelWindow.Bill(AppServices.Txns.Get(Selected.TxnId!.Value)!);
        if (done) Refresh();
    }

    [RelayCommand] private void Print() => BillPreviewWindow.ShowLedger(Ledger);
}
