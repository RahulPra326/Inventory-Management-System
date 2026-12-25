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
    [ObservableProperty] private decimal _discount;
    [ObservableProperty] private decimal _taxRate;

    private readonly LinePrice _price = new();

    /// <summary>Weight of one piece when priced by weight × rate; 0 otherwise.</summary>
    public decimal Weight => _price.Weight;
    /// <summary>True when this line is priced as weight × rate (+ making charge).</summary>
    public bool HasWeight => _price.HasWeight;
    /// <summary>Price of one piece. On weight-priced lines, editing it changes the making charge.</summary>
    public decimal Rate { get => _price.Rate; set { if (value != _price.Rate) { _price.SetRate(value); PriceChanged(); } } }
    /// <summary>Making charge for one piece, in money.</summary>
    public decimal MakingCharge { get => _price.Making; set { if (value != _price.Making) { _price.SetMaking(value); PriceChanged(); } } }
    /// <summary>Making charge as a percent of the metal value.</summary>
    public decimal MakingPercent { get => _price.MakingPercent; set { if (value != _price.MakingPercent) { _price.SetPercent(value); PriceChanged(); } } }
    /// <summary>Short second line used when the window is too narrow for the weight, stock and unit columns.</summary>
    public string ShortDetails => (HasWeight ? $"{Weight:0.###} g · " : "") + $"stock {StockAvailable:0.###} {Product.Unit}";

    /// <summary>The metal rate this item is priced at; null when it is not priced by weight.</summary>
    public RateNeed? RateNeed { get; private set; }
    public decimal RatePerGram => HasWeight ? RateNeed?.Rate ?? 0 : 0;
    /// <summary>Its metal has no rate yet and no price was typed.</summary>
    public bool NeedsPrice => _price.NeedsPrice;

    public BillLineViewModel(Product product, decimal stock, decimal rate)
    {
        Product = product;
        StockAvailable = stock;
        _price.SetRate(rate);
        TaxRate = product.TaxRate;
        Details = string.Join(", ", product.FieldValues
            .Where(v => v.FieldDef?.ShowOnBill == true)
            .OrderBy(v => v.FieldDef!.SortOrder)
            .Select(v => $"{v.FieldDef!.Name}: {v.Value}"));
    }

    /// <summary>
    /// Prices the item at this rate. A making % or amount typed on the bill is kept. Without a rate, an item with a metal gets
    /// no price; an item without one uses its fixed sale price.
    /// </summary>
    public void ApplyRate(RateNeed need, PriceBreakdown? b)
    {
        RateNeed = need;
        if (need.IsMissing) _price.SetRateMissing();
        else
        {
            _price.Reprice(b);
            if (b == null) _price.SetRate(Product.SalePrice);
        }
        PriceChanged();
    }

    private void PriceChanged()
    {
        OnPropertyChanged(nameof(Weight));
        OnPropertyChanged(nameof(HasWeight));
        OnPropertyChanged(nameof(NeedsPrice));
        OnPropertyChanged(nameof(ShortDetails));
        OnPropertyChanged(nameof(MakingPercent));
        OnPropertyChanged(nameof(MakingCharge));
        OnPropertyChanged(nameof(Rate));
    }

    public TxnLineInput ToInput() => new()
    {
        ProductId = Product.Id, Qty = Qty, Rate = Rate, Discount = Discount, TaxRate = TaxRate,
        Weight = HasWeight ? Weight : 0, RatePerGram = RatePerGram, MakingCharge = HasWeight ? Math.Min(MakingCharge, Rate) : 0,
        MakingPercent = MakingPercent
    };

    /// <summary>Before the bill discount and tax, so the lines add up to the subtotal, like on the printed bill.</summary>
    public decimal Amount => TxnService.LineGross(ToInput());

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Qty) or nameof(Rate) or nameof(Discount) or nameof(TaxRate))
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Amount)));
    }
}

/// <summary>A rate used by the items on the bill. Changing it reprices only those items; it is saved for later bills with this one.</summary>
public class BillRateViewModel : ObservableObject
{
    private readonly Action<RateNeed, decimal> _changed;
    private RateNeed _need;

    public BillRateViewModel(RateNeed need, Action<RateNeed, decimal> changed) => (_need, _changed) = (need, changed);

    public string Key => _need.Key;
    public string Label => _need.Label;
    public bool IsMissing => _need.IsMissing;
    public string Warning => $"Enter today's {Label} rate";
    /// <summary>"Other items" without a rate: these use the fixed sale price, as before rates were split by metal.</summary>
    public bool UsesSalePrice => _need.IsOther && _need.Rate <= 0;

    public decimal Rate
    {
        get => _need.Rate;
        set
        {
            if (value == _need.Rate) return;
            if (value < 0) Ui.Error("The rate cannot be negative.");
            else if (!RateService.IsUnusualChange(_need.Rate, value) ||
                     Ui.Confirm($"This is a change of more than 20%:\n\n{Label}: {Helpers.Format.Money(_need.Rate)} to {Helpers.Format.Money(value)}\n\nIs it right?"))
            {
                _need = _need with { Rate = value };
                _changed(_need, value);
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsMissing));
            OnPropertyChanged(nameof(UsesSalePrice));
        }
    }
}

public partial class BillingViewModel : ObservableObject
{
    private readonly AppSession _s = AppServices.Session;
    private bool _paidEdited;
    private bool _settingPaid;

    public ObservableCollection<BillLineViewModel> Lines { get; } = new();
    public ObservableCollection<ProductStock> Matches { get; } = new();
    public Array PaymentModes { get; } = Enum.GetValues(typeof(PaymentMode));

    [ObservableProperty] private List<Party> _parties = new();
    [ObservableProperty] private Party? _selectedParty;
    [ObservableProperty] private DateTime _date = DateTime.Now;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private ProductStock? _selectedMatch;
    [ObservableProperty] private decimal _billDiscount;
    /// <summary>Value of the old item the customer gives in exchange (sales only).</summary>
    [ObservableProperty] private decimal _oldItemValue;
    [ObservableProperty] private decimal _paidAmount;
    [ObservableProperty] private PaymentMode _paymentMode = PaymentMode.Cash;
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private TxnTotals _totals = new(0, 0, 0, 0);

    public TxnType Type { get; }
    public string Title => Type switch
    {
        TxnType.Sale => "New sale",
        TxnType.Purchase => "New purchase",
        TxnType.SaleReturn => "Return without a bill",
        TxnType.PurchaseReturn => "Return to supplier",
        _ => "Stock adjustment"
    };
    public string Hint => Type == TxnType.Adjustment
        ? "Enter a positive quantity to add stock, or a negative quantity to remove it (damage, loss, counting error)."
        : Type == TxnType.SaleReturn
        ? "Only for goods sold before this app was used. There is no bill to check against: type the price, discount and tax from the customer's own bill. The prices filled in are today's."
        : ShowMaking
            ? "Scan or type a tag number or name, then press Enter. Price = weight × today's rate + making charge; you can change the making % on each item."
            : "Scan or type a product code or name, then press Enter.";
    public bool HasParty => Type != TxnType.Adjustment;
    public string PartyLabel => Type is TxnType.Purchase or TxnType.PurchaseReturn ? "Supplier" : "Customer (optional)";
    public bool IsRateBased => _s.Shop!.PricingMode == PricingMode.RateBased;
    public bool ShowRate => IsRateBased && Type is (TxnType.Sale or TxnType.SaleReturn);
    /// <summary>Weight and making charge columns on the bill (jewelry sales and returns).</summary>
    public bool ShowMaking => ShowRate && _s.Shop!.UseMakingCharges;
    public bool ShowPayment => Type != TxnType.Adjustment;
    public bool ShowOldItem => Type == TxnType.Sale;
    /// <summary>A shop that is not GST registered has no tax on its sales; a supplier may still charge it.</summary>
    public bool ShowTax => ShowPayment && TxnService.HasTax(Type, _s.Shop!);
    /// <summary>The big figure is what the customer has to pay, so it is renamed when an old item is taken off.</summary>
    public string TotalLabel => PaysOut ? "Pay to customer" : Totals.OldItemValue > 0 ? "Net payable" : "Total";
    /// <summary>The old item is worth more than the bill: the shop pays the difference to the customer.</summary>
    public bool PaysOut => Totals.OldItemValue > 0 && Totals.NetPayable < 0;
    public decimal AmountToPay => Totals.OldItemValue > 0 ? Math.Abs(Totals.NetPayable) : Totals.NetPayable;
    public string PaidLabel => PaysOut ? "Paid to customer" : Totals.OldItemValue > 0 || Type == TxnType.PurchaseReturn ? "Amount received"
        : Type == TxnType.SaleReturn ? "Refunded now" : "Amount paid";
    /// <summary>The amount box always holds a positive number; money paid out to the customer is saved as negative.</summary>
    private decimal SignedPaid => PaysOut ? -PaidAmount : PaidAmount;
    public string BalanceText => PaysOut
        ? $"To pay customer: {Helpers.Format.Money(AmountToPay - PaidAmount)}"
        : Type == TxnType.SaleReturn ? $"To pay customer: {Helpers.Format.Money(Totals.NetPayable - PaidAmount)}"
        : $"Balance due: {Helpers.Format.Money(Totals.NetPayable - PaidAmount)}";

    /// <summary>Old items entered one by one. While there are any, the old item price is their sum and cannot be typed.</summary>
    public List<OldItemInput> OldItems { get; private set; } = new();
    public bool HasOldItemRows => OldItems.Count > 0;

    private RateBook _rates;
    /// <summary>The rates for the metals and purities on this bill.</summary>
    public ObservableCollection<BillRateViewModel> BillRates { get; } = new();

    public BillingViewModel(TxnType type)
    {
        Type = type;
        _rates = AppServices.Rates.GetBook(_s.ShopId);
        LoadParties();
        Lines.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null)
                foreach (BillLineViewModel l in e.NewItems) l.PropertyChanged += (_, _) => Recalculate();
            UpdateBillRates();
            Recalculate();
        };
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
        // A sale only offers what is in stock; purchases, returns and adjustments can pick any item.
        foreach (var m in AppServices.Products.Search(_s.ShopId, value, inStockOnly: Type == TxnType.Sale).Take(25)) Matches.Add(m);
        SelectedMatch = Matches.FirstOrDefault();
    }

    /// <summary>Shows a rate box for each metal and purity on the bill, and removes the ones no longer needed.</summary>
    private void UpdateBillRates()
    {
        var needs = Lines.Where(l => l.RateNeed != null).Select(l => l.RateNeed!).GroupBy(n => n.Key).Select(g => g.First()).ToList();
        foreach (var gone in BillRates.Where(r => needs.All(n => n.Key != r.Key)).ToList()) BillRates.Remove(gone);
        foreach (var n in needs.Where(n => BillRates.All(r => r.Key != n.Key))) BillRates.Add(new BillRateViewModel(n, OnRateChanged));
    }

    private void OnRateChanged(RateNeed need, decimal rate)
    {
        _rates.Set(need, rate);
        foreach (var line in Lines.Where(l => l.RateNeed?.Key == need.Key)) Price(line);
    }

    /// <summary>Prices an item sold by weight at the rate of its own metal and purity.</summary>
    private void Price(BillLineViewModel line)
    {
        if (!ShowRate || _rates.For(line.Product, _s.Shop!.PricingMode) is not { } need) return;
        line.ApplyRate(need, PricingService.GetBreakdown(line.Product, _s.Shop.PricingMode, need.Rate, _s.Shop.UseMakingCharges));
    }

    partial void OnBillDiscountChanged(decimal value) => Recalculate();
    partial void OnOldItemValueChanged(decimal value) => Recalculate();

    partial void OnPaidAmountChanged(decimal value)
    {
        if (!_settingPaid) _paidEdited = true;
        OnPropertyChanged(nameof(BalanceText));
    }

    private void Recalculate()
    {
        var paidOut = PaysOut;
        Totals = TxnService.CalculateTotals(Lines.Select(l => l.ToInput()), BillDiscount, ShowOldItem ? OldItemValue : 0,
            TxnService.HasTax(Type, _s.Shop!));
        // When the money starts to go the other way, an amount typed for the old direction means nothing any more.
        if (PaysOut != paidOut) _paidEdited = false;
        if (!_paidEdited)
        {
            _settingPaid = true;
            PaidAmount = Math.Max(0, AmountToPay);
            _settingPaid = false;
        }
        foreach (var name in new[] { nameof(PaysOut), nameof(TotalLabel), nameof(AmountToPay), nameof(PaidLabel), nameof(BalanceText) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void EditOldItems()
    {
        // A price typed before opening the details becomes the first row, so it is not lost.
        var start = HasOldItemRows ? OldItems
            : OldItemValue > 0 ? new List<OldItemInput> { new() { Description = "Old item", Value = OldItemValue } } : new();
        var dlg = new OldItemsWindow(start);
        if (dlg.ShowDialog() != true) return;
        SetOldItems(dlg.Result);
    }

    private void SetOldItems(List<OldItemInput> rows)
    {
        OldItems = rows;
        OnPropertyChanged(nameof(HasOldItemRows));
        OldItemValue = rows.Sum(r => r.Value);
    }

    /// <summary>Adds the exact code match, the only match, or the highlighted match.</summary>
    [RelayCommand]
    private void AddFromSearch()
    {
        var text = SearchText.Trim();
        if (text.Length == 0) return;
        var exact = Matches.FirstOrDefault(m => string.Equals(m.Product.Sku, text, StringComparison.OrdinalIgnoreCase));
        if (exact == null && Type == TxnType.Sale && OutOfStockMessage(text) is { } message)
        {
            Ui.Error(message);
            SearchText = ""; // ready for the next scan
            return;
        }
        var pick = exact ?? (Matches.Count == 1 ? Matches[0] : SelectedMatch);
        if (pick == null)
        {
            Ui.Error($"No product found for '{text}'.");
            return;
        }
        AddProduct(pick);
    }

    /// <summary>
    /// Explains why a typed code or name cannot be sold: the exact code, or everything that matches, has no stock.
    /// Null when the search has something to sell or finds nothing at all.
    /// </summary>
    private string? OutOfStockMessage(string text)
    {
        static string For(ProductStock p) => $"{p.Product} is out of stock{(p.HasSales ? " (already sold)" : "")}.";
        var found = AppServices.Products.Search(_s.ShopId, text);
        var exact = found.FirstOrDefault(p => string.Equals(p.Product.Sku, text, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact.Stock <= 0 ? For(exact) : null;
        if (found.Count == 0 || found.Any(p => p.Stock > 0)) return null;
        return found.Count == 1 ? For(found[0]) : $"All {found.Count} items matching '{text}' are out of stock.";
    }

    [RelayCommand]
    private void AddProduct(ProductStock? item)
    {
        if (item == null) return;
        var existing = Lines.FirstOrDefault(l => l.Product.Id == item.Product.Id);
        if (existing != null && item.Product.Unit == "pcs" && Type != TxnType.Adjustment)
            existing.Qty += 1;
        else if (existing == null)
        {
            var line = new BillLineViewModel(item.Product, item.Stock,
                Type is TxnType.Sale or TxnType.SaleReturn ? item.Product.SalePrice : item.Product.CostPrice);
            Price(line);
            Lines.Add(line);
        }
        SearchText = "";
    }

    [RelayCommand]
    private void RemoveLine(BillLineViewModel? line)
    {
        if (line != null) Lines.Remove(line);
    }

    [RelayCommand] private void Save() => SaveBill(print: false);
    [RelayCommand] private void SaveAndPrint() => SaveBill(print: true);

    private void SaveBill(bool print)
    {
        if (Lines.FirstOrDefault(l => l.NeedsPrice) is { } unpriced)
        {
            Ui.Error($"Enter today's {unpriced.RateNeed!.Label} rate, or type a price for {unpriced.Product}.");
            return;
        }
        if (Type is TxnType.Purchase && SelectedParty == null &&
            !Ui.Confirm("No supplier is selected. Save the purchase anyway?")) return;
        if (Type == TxnType.SaleReturn && Lines.Count > 0 &&
            !Ui.Confirm($"This return has no bill in the app, so nothing can check it.\n\nAre the prices, discount and tax the ones on the customer's own bill? The refund comes to {Helpers.Format.Money(Totals.Total)}.")) return;
        if (Lines.Count > 0 && TxnService.PaymentProblem(Type, Totals.NetPayable, Totals.OldItemValue > 0, SignedPaid) is { } problem)
        {
            Ui.Error(problem);
            return;
        }
        if (Lines.Count > 0 && SelectedParty == null &&
            TxnService.CustomerNeeded(Type, Totals.NetPayable, Totals.OldItemValue > 0, SignedPaid) is { } needed)
        {
            Ui.Error(needed);
            return;
        }

        var input = new TxnInput
        {
            Type = Type, Date = Date, PartyId = HasParty ? SelectedParty?.Id : null,
            BillDiscount = BillDiscount, OldItemValue = ShowOldItem ? OldItemValue : 0,
            OldItems = ShowOldItem ? OldItems : new(), PaidAmount = ShowPayment ? SignedPaid : 0, PaymentMode = PaymentMode,
            RateUsed = SingleRate(), Notes = Notes,
            Lines = Lines.Select(l => l.ToInput()).ToList()
        };

        Txn? saved = null;
        if (!Ui.Try(() => saved = AppServices.Txns.Save(_s.ShopId, _s.UserId, input))) return;

        // Rates changed on this bill become today's rates.
        // A rate typed for a return without a bill is an old one, so it is not kept.
        if (Type == TxnType.Sale && ShowRate && _rates.Changes() is { Count: > 0 } changes &&
            Ui.Try(() => AppServices.Rates.Save(_s.ShopId, _s.UserId, changes))) AppServices.RefreshShop();

        if (print) BillPreviewWindow.ShowFor(saved!.Id);
        else Ui.Info($"Saved {saved!.Number}.");
        Clear();
    }

    /// <summary>The rate per gram when every item on the bill has the same one, else 0.</summary>
    private decimal SingleRate()
    {
        var rates = Lines.Select(l => l.RatePerGram).Where(r => r > 0).Distinct().ToList();
        return rates.Count == 1 ? rates[0] : 0;
    }

    [RelayCommand]
    private void Clear()
    {
        Lines.Clear();
        _rates = AppServices.Rates.GetBook(_s.ShopId);
        SelectedParty = null;
        BillDiscount = 0;
        SetOldItems(new());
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
