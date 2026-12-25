using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Inventory.Core.Services;

namespace Inventory.App.Dialogs;

/// <summary>One old item: weights, buying rate and deduction give its value, or the value is typed.</summary>
public partial class OldItemEditWindow : Window
{
    public OldItemInput Item { get; }
    private bool _syncing = true;

    public OldItemEditWindow(OldItemInput item, bool isNew)
    {
        InitializeComponent();
        Item = item;
        Title = isNew ? "Add old item" : "Edit old item";
        // May open on top of the exchange details window.
        Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;

        MetalBox.ItemsSource = ViewModels.FieldChoices.Metals();
        PurityBox.ItemsSource = ViewModels.FieldChoices.Purities();
        MetalBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateSuggestion()));
        PurityBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateSuggestion()));
        DescriptionBox.Text = item.Description;
        MetalBox.Text = item.Metal;
        PurityBox.Text = item.Purity;
        GrossBox.Text = Show(item.GrossWeight, "0.###");
        LessBox.Text = Show(item.LessWeight, "0.###");
        RateBox.Text = Show(item.Rate, "0.##");
        DeductionBox.Text = Show(item.DeductionPercent, "0.##");
        ValueBox.Text = Show(item.Value, "0.00");
        UpdateNet();
        UpdateSuggestion();
        _syncing = false;
        DescriptionBox.Focus();
    }

    private readonly RateBook _rates = AppServices.Rates.GetBook(AppServices.Session.ShopId);
    private decimal _suggested;

    /// <summary>Offers the shop's rate for this metal and purity. It is never filled in by itself: shops often pay less for old items.</summary>
    private void UpdateSuggestion()
    {
        var need = _rates.Find(MetalBox.Text, PurityBox.Text);
        _suggested = need.IsOther ? 0 : need.Rate;
        SuggestButton.Visibility = _suggested > 0 ? Visibility.Visible : Visibility.Hidden;
        SuggestButton.Content = $"Use today's {need.Label} selling rate: {Helpers.Format.Money(_suggested)}";
    }

    private void Suggest_Click(object sender, RoutedEventArgs e) => RateBox.Text = _suggested.ToString("0.##", CultureInfo.CurrentCulture);

    private static string Show(decimal d, string format) => d == 0 ? "" : d.ToString(format, CultureInfo.CurrentCulture);

    private static bool TryNumber(TextBox box, out decimal value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(box.Text) || decimal.TryParse(box.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out value);
    }

    private void Number_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (TryNumber(GrossBox, out var gross)) Item.GrossWeight = gross;
        if (TryNumber(LessBox, out var less)) Item.LessWeight = less;
        if (TryNumber(RateBox, out var rate)) Item.Rate = rate;
        if (TryNumber(DeductionBox, out var deduction)) Item.DeductionPercent = deduction;
        UpdateNet();
        if (Item.IsValueTyped) return;
        _syncing = true;
        ValueBox.Text = Show(Item.Value, "0.00");
        _syncing = false;
    }

    private void Value_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_syncing && TryNumber(ValueBox, out var value)) Item.Value = value;
    }

    private void UpdateNet() => NetText.Text = $"Net weight: {Item.NetWeight:0.###} g";

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        foreach (var (box, label) in new[] { (GrossBox, "Gross weight"), (LessBox, "Less weight"), (RateBox, "Rate"), (DeductionBox, "Deduction %"), (ValueBox, "Value") })
            if (!TryNumber(box, out _)) { Ui.Error($"{label} must be a number."); box.Focus(); return; }
        Item.Description = DescriptionBox.Text.Trim();
        Item.Metal = MetalBox.Text.Trim();
        Item.Purity = PurityBox.Text.Trim();
        if (Item.Description.Length == 0) { Ui.Error("Enter a description, for example Old gold ring."); DescriptionBox.Focus(); return; }
        if (!Ui.Try(Item.Validate)) return;
        if (Item.Value == 0) { Ui.Error("Enter the weight and rate, or type the value."); ValueBox.Focus(); return; }
        DialogResult = true;
    }
}
