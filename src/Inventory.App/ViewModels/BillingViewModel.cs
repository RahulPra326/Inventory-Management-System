using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

/// <summary>One item on the bill being entered.</summary>
public partial class BillLineViewModel : ObservableObject
{
    public Product Product { get; }
    public decimal StockAvailable { get; }
    public string Details { get; }

    [ObservableProperty] private decimal _qty = 1;
    [ObservableProperty] private decimal _rate;
    [ObservableProperty] private decimal _discount;
    [ObservableProperty] private decimal _taxRate;

    public BillLineViewModel(Product product, decimal stock, decimal rate)
    {
        Product = product;
        StockAvailable = stock;
        Rate = rate;
        TaxRate = product.TaxRate;
        Details = string.Join(", ", product.FieldValues
            .Where(v => v.FieldDef?.ShowOnBill == true)
            .OrderBy(v => v.FieldDef!.SortOrder)
            .Select(v => $"{v.FieldDef!.Name}: {v.Value}"));
    }

    public TxnLineInput ToInput() => new()
    {
        ProductId = Product.Id, Qty = Qty, Rate = Rate, Discount = Discount, TaxRate = TaxRate
    };

    public decimal Amount => TxnService.LineGross(ToInput()) + TxnService.LineTax(ToInput());

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Qty) or nameof(Rate) or nameof(Discount) or nameof(TaxRate))
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Amount)));
    }
}

public record TypeOption(TxnType Type, string Label);

public partial class BillingViewModel : ObservableObject
{
    private readonly AppSession _s = AppServices.Session;
    private bool _paidEdited;
    private bool _settingPaid;

    public ObservableCollection<BillLineViewModel> Lines { get; } = new();
    public ObservableCollection<ProductStock> Matches { get; } = new();
    public List<TypeOption> TypeOptions { get; }
    public bool ShowTypeChoice => TypeOptions.Count > 1;
    public Array PaymentModes { get; } = Enum.GetValues(typeof(PaymentMode));

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Title), nameof(PartyLabel), nameof(HasParty),
        nameof(ShowRate), nameof(ShowPayment), nameof(Hint), nameof(NeedsRate))]
    private TypeOption _selectedType;

    [ObservableProperty] private List<Party> _parties = new();
    [ObservableProperty] private Party? _selectedParty;
    [ObservableProperty] private DateTime _date = DateTime.Now;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private ProductStock? _selectedMatch;
    [ObservableProperty] private decimal _currentRate;
    [ObservableProperty] private decimal _billDiscount;
    [ObservableProperty] private decimal _paidAmount;
    [ObservableProperty] private PaymentMode _paymentMode = PaymentMode.Cash;
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private TxnTotals _totals = new(0, 0, 0, 0);

    public TxnType Type => SelectedType.Type;
    public string Title => Type switch
    {
        TxnType.Sale => "New sale",
        TxnType.Purchase => "New purchase",
        TxnType.SaleReturn => "Return from customer",
        TxnType.PurchaseReturn => "Return to supplier",
        _ => "Stock adjustment"
    };
    public string Hint => Type == TxnType.Adjustment
        ? "Enter a positive quantity to add stock, or a negative quantity to remove it (damage, loss, counting error)."
        : "Scan or type a product code or name, then press Enter.";
    public bool HasParty => Type != TxnType.Adjustment;
    public string PartyLabel => Type is TxnType.Purchase or TxnType.PurchaseReturn ? "Supplier" : "Customer (optional)";
    public bool IsRateBased => _s.Shop!.PricingMode == PricingMode.RateBased;
    public bool ShowRate => IsRateBased && Type is TxnType.Sale or TxnType.SaleReturn;
    public bool ShowPayment => Type != TxnType.Adjustment;
    public decimal Balance => Totals.Total - PaidAmount;
    /// <summary>Rate-based shop with no rate entered yet: show a reminder.</summary>
    public bool NeedsRate => ShowRate && CurrentRate <= 0;

    public BillingViewModel(TxnType type)
    {
        TypeOptions = type == TxnType.SaleReturn
            ? new() { new(TxnType.SaleReturn, "Customer returned items"), new(TxnType.PurchaseReturn, "Returning items to supplier") }
            : new() { new(type, "") };
        _selectedType = TypeOptions[0];
        CurrentRate = _s.Shop!.CurrentRate;
        LoadParties();
        Lines.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null)
                foreach (BillLineViewModel l in e.NewItems) l.PropertyChanged += (_, _) => Recalculate();
            Recalculate();
        };
    }

    partial void OnSelectedTypeChanged(TypeOption value)
    {
        LoadParties();
        Lines.Clear();
    }

    private void LoadParties()
    {
        var partyType = Type is TxnType.Purchase or TxnType.PurchaseReturn ? PartyType.Supplier : PartyType.Customer;
        Parties = AppServices.Parties.List(_s.ShopId, partyType);
        SelectedParty = null;
    }

    partial void OnSearchTextChanged(string value)
    {
        Matches.Clear();
        if (string.IsNullOrWhiteSpace(value)) return;
        foreach (var m in AppServices.Products.Search(_s.ShopId, value).Take(25)) Matches.Add(m);
        SelectedMatch = Matches.FirstOrDefault();
    }

    partial void OnCurrentRateChanged(decimal value)
    {
        OnPropertyChanged(nameof(NeedsRate));
        if (!ShowRate) return;
        foreach (var line in Lines) line.Rate = PricingService.GetSaleRate(line.Product, PricingMode.RateBased, value);
    }

    partial void OnBillDiscountChanged(decimal value) => Recalculate();

    partial void OnPaidAmountChanged(decimal value)
    {
        if (!_settingPaid) _paidEdited = true;
        OnPropertyChanged(nameof(Balance));
    }

    private void Recalculate()
    {
        Totals = TxnService.CalculateTotals(Lines.Select(l => l.ToInput()), BillDiscount);
        if (!_paidEdited)
        {
            _settingPaid = true;
            PaidAmount = Totals.Total;
            _settingPaid = false;
        }
        OnPropertyChanged(nameof(Balance));
    }

    /// <summary>Adds the exact code match, the only match, or the highlighted match.</summary>
    [RelayCommand]
    private void AddFromSearch()
    {
        var text = SearchText.Trim();
        if (text.Length == 0) return;
        var exact = Matches.FirstOrDefault(m => string.Equals(m.Product.Sku, text, StringComparison.OrdinalIgnoreCase));
        var pick = exact ?? (Matches.Count == 1 ? Matches[0] : SelectedMatch);
        if (pick == null)
        {
            Ui.Error($"No product found for '{text}'.");
            return;
        }
        AddProduct(pick);
    }

    [RelayCommand]
    private void AddProduct(ProductStock? item)
    {
        if (item == null) return;
        var existing = Lines.FirstOrDefault(l => l.Product.Id == item.Product.Id);
        if (existing != null && item.Product.Unit == "pcs" && Type != TxnType.Adjustment)
            existing.Qty += 1;
        else if (existing == null)
            Lines.Add(new BillLineViewModel(item.Product, item.Stock, DefaultRate(item.Product)));
        SearchText = "";
    }

    private decimal DefaultRate(Product p) => Type switch
    {
        TxnType.Sale or TxnType.SaleReturn => PricingService.GetSaleRate(p, _s.Shop!.PricingMode, CurrentRate),
        _ => p.CostPrice
    };

    [RelayCommand]
    private void RemoveLine(BillLineViewModel? line)
    {
        if (line != null) Lines.Remove(line);
    }

    [RelayCommand] private void Save() => SaveBill(print: false);
    [RelayCommand] private void SaveAndPrint() => SaveBill(print: true);

    private void SaveBill(bool print)
    {
        if (Type is TxnType.Purchase && SelectedParty == null &&
            !Ui.Confirm("No supplier is selected. Save the purchase anyway?")) return;
        if (Totals.Total > PaidAmount && SelectedParty == null && Type == TxnType.Sale)
        {
            Ui.Error("This bill is not fully paid. Pick a customer so the balance due is recorded against them.");
            return;
        }

        var input = new TxnInput
        {
            Type = Type, Date = Date, PartyId = HasParty ? SelectedParty?.Id : null,
            BillDiscount = BillDiscount, PaidAmount = ShowPayment ? PaidAmount : 0, PaymentMode = PaymentMode,
            RateUsed = ShowRate ? CurrentRate : 0, Notes = Notes,
            Lines = Lines.Select(l => l.ToInput()).ToList()
        };

        Txn? saved = null;
        if (!Ui.Try(() => saved = AppServices.Txns.Save(_s.ShopId, _s.UserId, input))) return;

        if (ShowRate && CurrentRate != _s.Shop!.CurrentRate)
        {
            AppServices.Shops.SetCurrentRate(_s.ShopId, CurrentRate);
            _s.Shop.CurrentRate = CurrentRate;
        }

        if (print) BillPreviewWindow.ShowFor(saved!.Id);
        else Ui.Info($"Saved {saved!.Number}.");
        Clear();
    }

    [RelayCommand]
    private void Clear()
    {
        Lines.Clear();
        SelectedParty = null;
        BillDiscount = 0;
        Notes = "";
        Date = DateTime.Now;
        _paidEdited = false;
        Recalculate();
    }

    [RelayCommand]
    private void NewParty()
    {
        var partyType = Type is TxnType.Purchase or TxnType.PurchaseReturn ? PartyType.Supplier : PartyType.Customer;
        var dlg = new PartyEditWindow(new Party { ShopId = _s.ShopId, Type = partyType });
        if (dlg.ShowDialog() != true) return;
        LoadParties();
        SelectedParty = Parties.FirstOrDefault(p => p.Id == dlg.Party.Id);
    }
}
