using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class ProductEditWindow : Window
{
    private readonly Product _product;
    private readonly Dictionary<int, string> _values;
    private readonly Dictionary<int, Func<string>> _readers = new();
    private static readonly Category NoCategory = new() { Id = 0, Name = "(none)" };

    public ProductEditWindow(Product product)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 20;
        Owner = Application.Current.MainWindow;
        _product = product;
        _values = product.FieldValues.ToDictionary(v => v.FieldDefId, v => v.Value);
        Title = product.Id == 0 ? "Add product" : $"Edit {product.Name}";

        var shop = AppServices.Session.Shop!;
        if (shop.PricingMode == PricingMode.RateBased)
            SaleLabel.Text = shop.UseMakingCharges
                ? "Sale price (used only when the item has no weight; otherwise weight × today's rate + making charge)"
                : "Sale price (used only when the item has no weight; otherwise weight × today's rate)";
        // Not GST registered: hidden, but the saved rate is kept for the day the shop registers.
        TaxPanel.Visibility = shop.ChargesGst ? Visibility.Visible : Visibility.Collapsed;
        CostPanel.Visibility = AppServices.Session.IsOwner ? Visibility.Visible : Visibility.Collapsed;

        var categories = new List<Category> { NoCategory };
        categories.AddRange(AppServices.Shops.GetCategories(product.ShopId));
        CategoryBox.ItemsSource = categories;
        UnitBox.ItemsSource = new[] { "pcs", "g", "kg", "m", "l", "ml", "box", "pair", "set" };

        NameBox.Text = product.Name;
        SkuBox.Text = product.Sku;
        UnitBox.Text = product.Unit;
        CostBox.Text = product.CostPrice.ToString("0.##");
        SaleBox.Text = product.SalePrice.ToString("0.##");
        TaxBox.Text = product.TaxRate.ToString("0.##");
        ReorderBox.Text = product.ReorderLevel.ToString("0.###");
        ActiveBox.IsChecked = product.IsActive;
        CategoryBox.SelectedItem = categories.FirstOrDefault(c => c.Id == product.CategoryId) ?? NoCategory;
        BuildFields();
        NameBox.Focus();
    }

    private int? SelectedCategoryId => CategoryBox.SelectedItem is Category { Id: > 0 } c ? c.Id : null;

    private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        CaptureFieldValues();
        BuildFields();
    }

    private void CaptureFieldValues()
    {
        foreach (var (id, read) in _readers) _values[id] = read();
    }

    /// <summary>Creates an input for each custom field that applies to the chosen category.</summary>
    private void BuildFields()
    {
        FieldsPanel.Children.Clear();
        _readers.Clear();
        var defs = AppServices.Shops.GetFieldsFor(_product.ShopId, SelectedCategoryId);
        NoFieldsText.Visibility = defs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var def in defs)
        {
            FieldsPanel.Children.Add(new TextBlock
            {
                Text = def.Name + (def.IsRequired ? " *" : ""), Style = (Style)FindResource("FieldLabel")
            });
            _values.TryGetValue(def.Id, out var current);
            current ??= "";

            switch (def.Type)
            {
                case CustomFieldType.List:
                    var combo = new ComboBox { ItemsSource = new[] { "" }.Concat(def.OptionList).ToList(), SelectedItem = current };
                    if (combo.SelectedItem == null) combo.SelectedIndex = 0;
                    FieldsPanel.Children.Add(combo);
                    _readers[def.Id] = () => combo.SelectedItem as string ?? "";
                    break;
                case CustomFieldType.Date:
                    var picker = new DatePicker
                    {
                        SelectedDate = DateTime.TryParse(current, CultureInfo.CurrentCulture, DateTimeStyles.None, out var d) ? d : null
                    };
                    FieldsPanel.Children.Add(picker);
                    _readers[def.Id] = () => picker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
                    break;
                default:
                    var box = new TextBox { Text = current };
                    FieldsPanel.Children.Add(box);
                    _readers[def.Id] = () => box.Text;
                    break;
            }
        }
    }

    private static bool TryDecimal(TextBox box, string label, out decimal value)
    {
        var text = box.Text.Trim();
        if (text.Length == 0) { value = 0; return true; }
        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) && value >= 0) return true;
        Ui.Error($"{label} must be a number of 0 or more.");
        box.Focus();
        return false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryDecimal(CostBox, "Cost price", out var cost) || !TryDecimal(SaleBox, "Sale price", out var sale) ||
            !TryDecimal(TaxBox, "Tax %", out var tax) || !TryDecimal(ReorderBox, "Reorder level", out var reorder))
            return;
        CaptureFieldValues();

        var p = new Product
        {
            Id = _product.Id, ShopId = _product.ShopId, Name = NameBox.Text, Sku = SkuBox.Text,
            CategoryId = SelectedCategoryId, Unit = UnitBox.Text, CostPrice = cost, SalePrice = sale,
            TaxRate = tax, ReorderLevel = reorder, IsActive = ActiveBox.IsChecked == true,
            // Making charge is entered on the bill; the product keeps its saved one (or the shop default when new) as the starting value.
            MakingType = _product.MakingType, MakingValue = _product.MakingValue
        };
        if (Ui.Try(() => AppServices.Products.Save(p, _values))) DialogResult = true;
    }
}
