using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

/// <summary>Buying old items from a customer for money, with no new item sold.</summary>
public partial class OldItemPurchaseViewModel : ObservableObject
{
    private readonly AppSession _s = AppServices.Session;
    private bool _paidEdited;
    private bool _settingPaid;

    public OldItemsViewModel OldItems { get; } = new();
    public Array PaymentModes { get; } = Enum.GetValues(typeof(PaymentMode));

    [ObservableProperty] private List<Party> _parties = new();
    [ObservableProperty] private Party? _selectedParty;
    [ObservableProperty] private DateTime _date = DateTime.Now;
    [ObservableProperty] private PaymentMode _paymentMode = PaymentMode.Cash;
    [ObservableProperty] private decimal _paidAmount;
    [ObservableProperty] private string _notes = "";

    public decimal Total => OldItems.Total;
    public string BalanceText => $"To pay customer: {Helpers.Format.Money(Total - PaidAmount)}";

    public OldItemPurchaseViewModel()
    {
        LoadParties();
        OldItems.Items.CollectionChanged += (_, _) => Recalculate();
    }

    private void LoadParties() => Parties = AppServices.Parties.List(_s.ShopId, PartyType.Customer);

    partial void OnPaidAmountChanged(decimal value)
    {
        if (!_settingPaid) _paidEdited = true;
        OnPropertyChanged(nameof(BalanceText));
    }

    private void Recalculate()
    {
        if (!_paidEdited)
        {
            _settingPaid = true;
            PaidAmount = Total;
            _settingPaid = false;
        }
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(BalanceText));
    }

    [RelayCommand] private void Save() => SaveVoucher(print: false);
    [RelayCommand] private void SaveAndPrint() => SaveVoucher(print: true);

    private void SaveVoucher(bool print)
    {
        var input = new TxnInput
        {
            Type = TxnType.OldItemPurchase, Date = Date, PartyId = SelectedParty?.Id, OldItems = OldItems.Items.ToList(),
            PaidAmount = PaidAmount, PaymentMode = PaymentMode, Notes = Notes
        };
        Txn? saved = null;
        if (!Ui.Try(() => saved = AppServices.Txns.Save(_s.ShopId, _s.UserId, input))) return;
        if (print) BillPreviewWindow.ShowFor(saved!.Id);
        else Ui.Info($"Saved {saved!.Number}.");
        Clear();
    }

    [RelayCommand]
    private void Clear()
    {
        OldItems.Items.Clear();
        SelectedParty = null;
        Notes = "";
        Date = DateTime.Now;
        PaymentMode = PaymentMode.Cash;
        _paidEdited = false;
        Recalculate();
    }

    [RelayCommand]
    private void NewParty()
    {
        var dlg = new PartyEditWindow(new Party { ShopId = _s.ShopId, Type = PartyType.Customer });
        if (dlg.ShowDialog() != true) return;
        LoadParties();
        SelectedParty = Parties.FirstOrDefault(p => p.Id == dlg.Party.Id);
    }
}
