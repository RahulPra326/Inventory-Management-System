using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

/// <summary>The returns page: a customer return from its bill (the usual way), one without a bill, or a return to a supplier.</summary>
public partial class ReturnsViewModel : ObservableObject
{
    [ObservableProperty] private ObservableObject _current;

    public bool FromBill { get => Current is ReturnFromBillViewModel; set { if (value && !FromBill) Current = new ReturnFromBillViewModel(null); } }
    public bool WithoutBill { get => IsBilling(TxnType.SaleReturn); set { if (value && !WithoutBill) Current = new BillingViewModel(TxnType.SaleReturn); } }
    public bool ToSupplier { get => IsBilling(TxnType.PurchaseReturn); set { if (value && !ToSupplier) Current = new BillingViewModel(TxnType.PurchaseReturn); } }

    /// <param name="saleId">A sale to start with.</param>
    public ReturnsViewModel(int? saleId = null) => _current = new ReturnFromBillViewModel(saleId);

    private bool IsBilling(TxnType type) => Current is BillingViewModel b && b.Type == type;

    partial void OnCurrentChanged(ObservableObject value)
    {
        foreach (var n in new[] { nameof(FromBill), nameof(WithoutBill), nameof(ToSupplier) }) OnPropertyChanged(n);
    }
}

/// <summary>An item of the original bill with the quantity that comes back.</summary>
public partial class ReturnLineViewModel : ObservableObject
{
    public ReturnableLine Item { get; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Amount))] private decimal _qty;

    public ReturnLineViewModel(ReturnableLine item) => Item = item;

    public string Name => Item.Line.Product?.ToString() ?? "";
    /// <summary>What this quantity cost on the bill, with its share of the discount and tax.</summary>
    public decimal Amount => Item.For(Math.Clamp(Qty, 0, Item.Left)).Total;
}

public partial class ReturnFromBillViewModel : ObservableObject
{
    private readonly AppSession _s = AppServices.Session;
    private bool _reduceEdited, _refundEdited, _setting;

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private List<Txn> _sales = new();
    [ObservableProperty] private Txn? _selectedSale;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasBill), nameof(BillText), nameof(HasOldItem), nameof(OldItemNote), nameof(CanReduce),
        nameof(ReduceLabel), nameof(ShowTax))] private ReturnableBill? _source;
    [ObservableProperty] private List<ReturnLineViewModel> _lines = new();
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PayableText), nameof(NeedsCustomer))] private ReturnAmounts _totals = ReturnAmounts.Zero;
    /// <summary>Taken off what is unpaid on the bill.</summary>
    [ObservableProperty] private decimal _reduceDue;
    [ObservableProperty] private decimal _refund;
    [ObservableProperty] private PaymentMode _paymentMode = PaymentMode.Cash;
    [ObservableProperty] private DateTime _date = DateTime.Now;
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private List<Party> _customers = new();
    [ObservableProperty] private Party? _customer;

    public IReadOnlyList<PaymentMode> PaymentModes => PaymentService.Modes;
    public bool HasBill => Source != null;
    public bool ShowTax => Source is { Bill.Tax: > 0 };
    public string BillText => Source is { } s
        ? $"{s.Bill.Number}  ·  {s.Bill.Date:dd-MM-yyyy}  ·  {s.Bill.Party?.Name ?? "no customer name"}  ·  total {Helpers.Format.Money(s.Bill.Total)}  ·  unpaid {Helpers.Format.Money(s.Due)}" : "";
    public bool HasOldItem => Source is { Bill.OldItemValue: > 0 };
    public string OldItemNote => Source == null ? "" :
        $"An old item worth {Helpers.Format.Money(Source.Bill.OldItemValue)} was taken on this bill. It is not handed back automatically: the return gives back money for the new items only.";
    public bool CanReduce => Source is { Due: > 0 };
    public string ReduceLabel => $"Take off the unpaid {Helpers.Format.Money(Source?.Due ?? 0)}";
    private decimal Payable => Totals.Total - ReduceDue - Refund;
    public string PayableText => $"Stays payable to customer: {Helpers.Format.Money(Payable)}";
    /// <summary>Something stays payable, and the bill does not say to whom.</summary>
    public bool NeedsCustomer => Source is { Bill.PartyId: null } && Payable > 0;

    public ReturnFromBillViewModel(int? saleId)
    {
        Search();
        if (saleId != null) Load(saleId.Value);
    }

    partial void OnSearchTextChanged(string value) => Search();
    partial void OnSelectedSaleChanged(Txn? value) { if (value != null) Load(value.Id); }

    private void Search() => Sales = AppServices.Returns.FindSales(_s.ShopId, SearchText);

    /// <summary>Enter in the search box: the exact number, or the only sale found.</summary>
    [RelayCommand]
    private void Pick()
    {
        var text = SearchText.Trim();
        var pick = Sales.FirstOrDefault(t => string.Equals(t.Number, text, StringComparison.OrdinalIgnoreCase)) ?? (Sales.Count == 1 ? Sales[0] : null);
        if (pick != null) Load(pick.Id);
        else if (Sales.Count == 0) Ui.Error($"No sale found for '{text}'.");
    }

    private void Load(int saleId)
    {
        ReturnableBill? bill = null;
        if (!Ui.Try(() => bill = AppServices.Returns.GetBill(_s.ShopId, saleId))) return;
        Reset();
        if (bill!.Bill.PartyId == null) Customers = AppServices.Parties.List(_s.ShopId, PartyType.Customer);
        Source = bill;
        Lines = bill.Lines.Select(l => new ReturnLineViewModel(l)).ToList();
        foreach (var l in Lines) l.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(l.Qty)) Recalculate(); };
        Recalculate();
    }

    private void Reset()
    {
        (Source, Lines, Customer, Notes, Date) = (null, new(), null, "", DateTime.Now);
        (_reduceEdited, _refundEdited) = (false, false);
        Recalculate();
    }

    partial void OnReduceDueChanged(decimal value) { if (!_setting) { _reduceEdited = true; Recalculate(); } }
    partial void OnRefundChanged(decimal value) { if (!_setting) { _refundEdited = true; Recalculate(); } }

    private Dictionary<int, decimal> Quantities => Lines.ToDictionary(l => l.Item.Line.Id, l => l.Qty);

    private void Recalculate()
    {
        _setting = true;
        Totals = Source?.Calculate(Quantities) ?? ReturnAmounts.Zero;
        // The customer's own unpaid balance comes first; the rest is given back.
        if (!_reduceEdited) ReduceDue = Math.Min(Source?.Due ?? 0, Totals.Total);
        if (!_refundEdited) Refund = Math.Max(0, Totals.Total - ReduceDue);
        _setting = false;
        OnPropertyChanged(nameof(PayableText));
        OnPropertyChanged(nameof(NeedsCustomer));
    }

    [RelayCommand]
    private void ReturnAll() { foreach (var l in Lines) l.Qty = l.Item.Left; }

    [RelayCommand]
    private void ChangeBill()
    {
        Reset();
        SelectedSale = null;
        Search();
    }

    [RelayCommand]
    private void NewCustomer()
    {
        var dlg = new PartyEditWindow(new Party { ShopId = _s.ShopId, Type = PartyType.Customer });
        if (dlg.ShowDialog() != true) return;
        Customers = AppServices.Parties.List(_s.ShopId, PartyType.Customer);
        Customer = Customers.FirstOrDefault(p => p.Id == dlg.Party.Id);
    }

    [RelayCommand] private void Save() => SaveReturn(print: false);
    [RelayCommand] private void SaveAndPrint() => SaveReturn(print: true);

    private void SaveReturn(bool print)
    {
        Txn? saved = null;
        if (!Ui.Try(() => saved = AppServices.Returns.Save(_s.ShopId, _s.UserId, new ReturnInput
            {
                OriginalTxnId = Source!.Bill.Id, Date = Date, Quantities = Quantities, ReduceDue = ReduceDue, Refund = Refund,
                PaymentMode = PaymentMode, PartyId = Customer?.Id, Notes = Notes
            }))) return;
        if (print) BillPreviewWindow.ShowFor(saved!.Id);
        else Ui.Info($"Saved {saved!.Number}.");
        ChangeBill();
    }
}
