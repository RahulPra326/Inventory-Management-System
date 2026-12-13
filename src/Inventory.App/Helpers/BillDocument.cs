using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.Helpers;

/// <summary>Builds a printable bill as a FlowDocument.</summary>
public static class BillDocument
{
    public static FlowDocument Build(Txn txn, Shop shop)
    {
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"), FontSize = 12, PagePadding = new Thickness(40),
            ColumnWidth = double.PositiveInfinity
        };
        string M(decimal d) => $"{shop.CurrencySymbol}{d:N2}";

        doc.Blocks.Add(new Paragraph(new Bold(new Run(shop.Name))) { FontSize = 20, TextAlignment = TextAlignment.Center, Margin = new Thickness(0) });
        var header = string.Join("\n", new[]
        {
            shop.Address, string.IsNullOrWhiteSpace(shop.Phone) ? "" : $"Phone: {shop.Phone}",
            string.IsNullOrWhiteSpace(shop.TaxNumber) ? "" : $"GSTIN: {shop.TaxNumber}"
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (header.Length > 0)
            doc.Blocks.Add(new Paragraph(new Run(header)) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });

        doc.Blocks.Add(new Paragraph(new Bold(new Run(TitleFor(txn.Type))))
        { FontSize = 15, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 8) });

        var info = new Table { CellSpacing = 0 };
        info.Columns.Add(new TableColumn());
        info.Columns.Add(new TableColumn());
        var infoGroup = new TableRowGroup();
        infoGroup.Rows.Add(Row(false, $"No: {txn.Number}", $"Date: {txn.Date:dd-MM-yyyy HH:mm}"));
        if (txn.Party != null)
            infoGroup.Rows.Add(Row(false, $"{(txn.Party.Type == PartyType.Supplier ? "Supplier" : "Customer")}: {txn.Party.Name}",
                string.IsNullOrWhiteSpace(txn.Party.Phone) ? "" : $"Phone: {txn.Party.Phone}"));
        if (txn.RateUsed > 0) infoGroup.Rows.Add(Row(false, $"Rate used: {M(txn.RateUsed)} per unit weight", ""));
        info.RowGroups.Add(infoGroup);
        ((TableCell)infoGroup.Rows[0].Cells[1]).TextAlignment = TextAlignment.Right;
        doc.Blocks.Add(info);

        var items = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var w in new[] { 30.0, 260, 60, 90, 60, 100 }) items.Columns.Add(new TableColumn { Width = new GridLength(w) });
        var g = new TableRowGroup();
        var head = Row(true, "#", "Item", "Qty", "Rate", "Tax %", "Amount");
        head.Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF1, 0xF4));
        g.Rows.Add(head);
        var i = 0;
        foreach (var l in txn.Lines)
        {
            var details = l.Product?.FieldValues.Where(v => v.FieldDef?.ShowOnBill == true)
                .OrderBy(v => v.FieldDef!.SortOrder).Select(v => $"{v.FieldDef!.Name}: {v.Value}") ?? Enumerable.Empty<string>();
            var name = l.Product?.Name ?? "";
            var detailText = string.Join(", ", details);
            var discount = l.Discount > 0 ? $"\nDiscount: {M(l.Discount)}" : "";
            g.Rows.Add(Row(false, (++i).ToString(),
                $"{name}  [{l.Product?.Sku}]{(detailText.Length > 0 ? "\n" + detailText : "")}{discount}",
                $"{Math.Abs(l.Qty):0.###} {l.Product?.Unit}", l.Rate.ToString("N2"), l.TaxRate.ToString("0.##"), l.LineTotal.ToString("N2")));
        }
        items.RowGroups.Add(g);
        doc.Blocks.Add(items);

        var totals = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        totals.Columns.Add(new TableColumn());
        totals.Columns.Add(new TableColumn { Width = new GridLength(160) });
        var tg = new TableRowGroup();
        tg.Rows.Add(Row(false, "Subtotal", M(txn.Subtotal)));
        if (txn.Tax > 0 && string.IsNullOrWhiteSpace(shop.TaxNumber))
            tg.Rows.Add(Row(false, "Tax", M(txn.Tax)));
        else if (txn.Tax > 0)
        {
            tg.Rows.Add(Row(false, "CGST", M(Math.Round(txn.Tax / 2, 2))));
            tg.Rows.Add(Row(false, "SGST", M(txn.Tax - Math.Round(txn.Tax / 2, 2))));
        }
        if (txn.Discount > 0) tg.Rows.Add(Row(false, "Discount", "-" + M(txn.Discount)));
        tg.Rows.Add(Row(true, "Total", M(txn.Total)));
        if (txn.Type != TxnType.Adjustment)
        {
            tg.Rows.Add(Row(false, $"Paid ({txn.PaymentMode})", M(txn.PaidAmount)));
            if (txn.Balance != 0) tg.Rows.Add(Row(true, "Balance due", M(txn.Balance)));
        }
        foreach (var r in tg.Rows) foreach (var c in r.Cells) c.TextAlignment = TextAlignment.Right;
        totals.RowGroups.Add(tg);
        doc.Blocks.Add(totals);

        if (!string.IsNullOrWhiteSpace(txn.Notes))
            doc.Blocks.Add(new Paragraph(new Run($"Notes: {txn.Notes}")) { Margin = new Thickness(0, 10, 0, 0) });
        if (txn.Type == TxnType.Sale && !string.IsNullOrWhiteSpace(shop.BillFooter))
            doc.Blocks.Add(new Paragraph(new Italic(new Run(shop.BillFooter))) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 20, 0, 0) });
        return doc;
    }

    private static string TitleFor(TxnType t) => t switch
    {
        TxnType.Sale => "TAX INVOICE",
        TxnType.Purchase => "PURCHASE",
        TxnType.SaleReturn => "SALES RETURN",
        TxnType.PurchaseReturn => "PURCHASE RETURN",
        _ => "STOCK ADJUSTMENT"
    };

    private static TableRow Row(bool bold, params string[] cells)
    {
        var row = new TableRow();
        for (var i = 0; i < cells.Length; i++)
        {
            Inline run = bold ? new Bold(new Run(cells[i])) : new Run(cells[i]);
            var cell = new TableCell(new Paragraph(run) { Margin = new Thickness(0) })
            {
                Padding = new Thickness(4, 3, 4, 3),
                BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 0.5)
            };
            if (i >= 2 && cells.Length > 3) cell.TextAlignment = TextAlignment.Right;
            row.Cells.Add(cell);
        }
        return row;
    }
}
