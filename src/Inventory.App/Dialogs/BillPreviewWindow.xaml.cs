using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Inventory.App.Helpers;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class BillPreviewWindow : Window
{
    private readonly Func<FlowDocument> _build;

    /// <param name="build">Makes the document. It is called again for printing, sized to the chosen paper.</param>
    public BillPreviewWindow(string title, Func<FlowDocument> build)
    {
        InitializeComponent();
        // Never taller than the screen, so the shop name at the top stays visible.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 40);
        _build = build;
        Title = title;
        Viewer.Document = build();
    }

    private static void Show(string title, Func<FlowDocument> build) =>
        new BillPreviewWindow(title, build) { Owner = Ui.Owner }.ShowDialog();

    public static void ShowFor(int txnId)
    {
        var txn = AppServices.Txns.Get(txnId);
        if (txn == null) { Ui.Error("Bill not found."); return; }
        Show($"Bill {txn.Number}", () => BillDocument.Build(txn, AppServices.Session.Shop!));
    }

    public static void ShowPayment(int paymentId)
    {
        var payment = AppServices.Payments.Get(paymentId);
        if (payment == null) { Ui.Error("Payment not found."); return; }
        Show($"Receipt {payment.Number}", () => AccountDocument.Receipt(payment, AppServices.Session.Shop!));
    }

    public static void ShowLedger(Inventory.Core.Services.Ledger ledger) =>
        Show($"Ledger of {ledger.Party.Name}", () => AccountDocument.Ledger(ledger, AppServices.Session.Shop!));

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;
        // Build a fresh document sized to the chosen paper.
        var doc = _build();
        doc.PageWidth = dlg.PrintableAreaWidth;
        doc.PageHeight = dlg.PrintableAreaHeight;
        dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, Title);
    }
}
