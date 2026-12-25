using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

/// <summary>An unpaid bill and the part of the payment that goes to it.</summary>
public partial class PaymentBillRow : ObservableObject
{
    public OpenBill Bill { get; }
    [ObservableProperty] private decimal _part;
    public PaymentBillRow(OpenBill bill) => Bill = bill;
}

/// <summary>Receiving an old due from a customer or supplier, or paying one out. The amount and its split over the bills always agree.</summary>
public partial class PaymentViewModel : ObservableObject
{
    private readonly AppSession _s = AppServices.Session;
    private readonly PaymentDirection _direction;
    private readonly int? _firstBill;
    private bool _splitting;

    public Party Party { get; }
    public List<PaymentBillRow> Bills { get; }
    public IReadOnlyList<PaymentMode> Modes => PaymentService.Modes;
    public string Title => _direction == PaymentDirection.Received ? $"Receive payment from {Party.Name}" : $"Pay {Party.Name}";
    public string AmountLabel => _direction == PaymentDirection.Received ? "Amount received *" : "Amount paid *";
    public string UnpaidText => _direction == PaymentDirection.Received
        ? $"{Party.Name} owes you {Helpers.Format.Money(Outstanding)}." : $"You owe {Party.Name} {Helpers.Format.Money(Outstanding)}.";
    public decimal Outstanding => Bills.Sum(b => b.Bill.Due);
    public string LeftText => $"Still unpaid after this: {Helpers.Format.Money(Outstanding - Amount)}";

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LeftText))] private decimal _amount;
    [ObservableProperty] private DateTime _date = DateTime.Now;
    [ObservableProperty] private PaymentMode _mode = PaymentMode.Cash;
    [ObservableProperty] private string _note = "";

    /// <summary>The saved payment.</summary>
    public int? SavedId { get; private set; }

    /// <param name="billId">The bill it was opened from: the amount starts as what is unpaid on it, and it is settled first.</param>
    public PaymentViewModel(Party party, PaymentDirection direction, int? billId)
    {
        (Party, _direction, _firstBill) = (party, direction, billId);
        Bills = AppServices.Payments.OpenBills(_s.ShopId, party.Id, direction).Select(b => new PaymentBillRow(b)).ToList();
        foreach (var row in Bills) row.PropertyChanged += (_, _) => PartChanged();
        if (Bills.FirstOrDefault(b => b.Bill.TxnId == billId) is { } first) Amount = first.Bill.Due;
    }

    partial void OnAmountChanged(decimal value) { if (!_splitting) OldestFirst(); }

    /// <summary>Splits the amount again: the bill this was opened from first, then the oldest.</summary>
    [RelayCommand]
    private void OldestFirst()
    {
        var split = PaymentService.Allocate(Bills.Select(b => b.Bill).OrderByDescending(b => b.TxnId == _firstBill), Amount);
        _splitting = true;
        foreach (var b in Bills) b.Part = split.GetValueOrDefault(b.Bill.TxnId);
        _splitting = false;
    }

    private void PartChanged()
    {
        if (_splitting) return;
        _splitting = true;
        Amount = Bills.Sum(b => b.Part);
        _splitting = false;
    }

    public bool Save() => Ui.Try(() => SavedId = AppServices.Payments.Save(_s.ShopId, _s.UserId, new PaymentInput
    {
        PartyId = Party.Id, Direction = _direction, Date = Date, Amount = Amount, Mode = Mode, Note = Note,
        Allocations = Bills.ToDictionary(b => b.Bill.TxnId, b => b.Part)
    }).Id);
}
