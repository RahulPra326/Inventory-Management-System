using System.Windows;
using Inventory.Core.Services;

namespace Inventory.App.Dialogs;

/// <summary>Shows every row of an import sheet with its problems, and imports the good rows.</summary>
public partial class ImportPreviewWindow : Window
{
    private readonly List<ProductImportRow> _rows;

    public ImportPreviewWindow(List<ProductImportRow> rows, string fileName)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _rows = rows;
        var added = rows.Count(r => r.Action == ImportAction.New);
        var updated = rows.Count(r => r.Action == ImportAction.Update);
        var bad = rows.Count(r => !r.IsValid);
        var stock = rows.Where(r => r.Action == ImportAction.New).Sum(r => r.OpeningStock);

        Heading.Text = $"{fileName}: {rows.Count} rows";
        var parts = new List<string>();
        if (added > 0) parts.Add($"{added} new products");
        if (updated > 0) parts.Add($"{updated} existing products will be updated");
        if (stock > 0) parts.Add($"opening stock of {stock:0.###} will be added");
        var summary = parts.Count > 0 ? string.Join(", ", parts) + "." : "Nothing can be imported yet.";
        if (bad > 0) summary += $" {bad} rows have problems and will be skipped. Fix them in Excel and import again, or import the good rows now.";
        SummaryText.Text = summary;
        ProblemsOnly.IsEnabled = bad > 0;
        ImportButton.Content = $"Import {added + updated} products";
        ImportButton.IsEnabled = added + updated > 0;
        Grid.ItemsSource = rows;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) =>
        Grid.ItemsSource = ProblemsOnly.IsChecked == true ? _rows.Where(r => !r.IsValid).ToList() : _rows;

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        ProductImportResult? result = null;
        var s = AppServices.Session;
        if (!Ui.Try(() => result = AppServices.ProductImport.Import(s.ShopId, s.UserId, _rows))) return;
        var msg = $"Added {result!.Added} and updated {result.Updated} products.";
        if (result.StockNumber != null) msg += $"\n\nOpening stock was saved as stock adjustment {result.StockNumber}.";
        if (result.Skipped > 0) msg += $"\n\n{result.Skipped} rows with problems were skipped.";
        Ui.Info(msg);
        DialogResult = true;
    }
}
