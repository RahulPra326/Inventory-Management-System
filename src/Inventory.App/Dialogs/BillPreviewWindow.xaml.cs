using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Inventory.App.Helpers;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class BillPreviewWindow : Window
{
    private readonly Txn _txn;

    public BillPreviewWindow(Txn txn)
    {
        InitializeComponent();
        // Never taller than the screen, so the shop name at the top stays visible.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 40);
        _txn = txn;
        Title = $"Bill {txn.Number}";
        Viewer.Document = BillDocument.Build(txn, AppServices.Session.Shop!);
    }

    public static void ShowFor(int txnId)
    {
        var txn = AppServices.Txns.Get(txnId);
        if (txn == null) { Ui.Error("Bill not found."); return; }
        new BillPreviewWindow(txn) { Owner = Application.Current.MainWindow }.ShowDialog();
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;
        // Build a fresh document sized to the chosen paper.
        var doc = BillDocument.Build(_txn, AppServices.Session.Shop!);
        doc.PageWidth = dlg.PrintableAreaWidth;
        doc.PageHeight = dlg.PrintableAreaHeight;
        dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, $"Bill {_txn.Number}");
    }
}
