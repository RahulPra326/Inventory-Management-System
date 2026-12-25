using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.Helpers;

/// <summary>Builds a printable bill as a FlowDocument.</summary>
public static class BillDocument
{
    /// <summary>The shop's logo, name and address, and the title of the document.</summary>
    internal static FlowDocument Start(Shop shop, string gstin, string title)
    {
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"), FontSize = 12, PagePadding = new Thickness(40),
            ColumnWidth = double.PositiveInfinity
        };

        if (LogoImage.ToImage(shop.Logo) is { } logo)
        {
            // Logo above the shop name, at most 70 px tall (keeps its shape).
            var height = Math.Min(70.0, logo.Height);
            var image = new System.Windows.Controls.Image { Source = logo, Height = height, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            doc.Blocks.Add(new BlockUIContainer(image) { Margin = new Thickness(0, 0, 0, 6) });
        }
        doc.Blocks.Add(new Paragraph(new Bold(new Run(shop.Name))) { FontSize = 20, TextAlignment = TextAlignment.Center, Margin = new Thickness(0) });
        var header = string.Join("\n", new[]
        {
            shop.Address, string.IsNullOrWhiteSpace(shop.Phone) ? "" : $"Phone: {shop.Phone}",
            string.IsNullOrWhiteSpace(gstin) ? "" : $"GSTIN: {gstin}"
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (header.Length > 0)
            doc.Blocks.Add(new Paragraph(new Run(header)) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });

        doc.Blocks.Add(new Paragraph(new Bold(new Run(title)))
        { FontSize = 15, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 8) });
        return doc;
    }

    /// <summary>Lines with something on the left and something on the right, like number and date.</summary>
    internal static Table Info(params (string left, string right)[] rows)
    {
        var info = new Table { CellSpacing = 0 };
        info.Columns.Add(new TableColumn());
        info.Columns.Add(new TableColumn());
        var g = new TableRowGroup();
        foreach (var (left, right) in rows) g.Rows.Add(Row(false, left, right));
        g.Rows[0].Cells[1].TextAlignment = TextAlignment.Right;
        info.RowGroups.Add(g);
        return info;
    }

    internal static Paragraph CancelledMark(DateTime at, string by, string reason)
    {
        var mark = new Paragraph { TextAlignment = TextAlignment.Center, Foreground = Brushes.Firebrick, BorderBrush = Brushes.Firebrick,
            BorderThickness = new Thickness(2), Padding = new Thickness(8, 4, 8, 6), Margin = new Thickness(0, 8, 0, 10) };
        mark.Inlines.Add(new Bold(new Run("CANCELLED")) { FontSize = 26 });
        mark.Inlines.Add(new LineBreak());
        mark.Inlines.Add(new Run($"{at:dd-MM-yyyy HH:mm}{(by.Length > 0 ? $" by {by}" : "")}. Reason: {reason}"));
        return mark;
    }

    internal static TableRow Head(params string[] cells)
    {
        var head = Row(true, cells);
        head.Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF1, 0xF4));
        return head;
    }

    /// <summary>
    /// A bill is printed as it was saved: with the GSTIN and GST answer it was made with, and an older bill in its own layout, where
    /// the discount came off after tax.
    /// </summary>
    public static FlowDocument Build(Txn txn, Shop shop)
    {
        string M(decimal d) => $"{shop.CurrencySymbol}{d:N2}";
        var isNew = txn.Format == BillFormat.Current;
        var doc = Start(shop, txn.ShopTaxNumber, TitleFor(txn));
        if (txn.IsCancelled) doc.Blocks.Add(CancelledMark(txn.CancelledAt!.Value, txn.CancelledByName, txn.CancelReason));

        var info = new Table { CellSpacing = 0 };
        info.Columns.Add(new TableColumn());
        info.Columns.Add(new TableColumn());
        var infoGroup = new TableRowGroup();
        infoGroup.Rows.Add(Row(false, $"No: {txn.Number}", $"Date: {txn.Date:dd-MM-yyyy HH:mm}"));
        if (txn.Party != null)
            infoGroup.Rows.Add(Row(false, $"{(txn.Party.Type == PartyType.Supplier ? "Supplier" : "Customer")}: {txn.Party.Name}",
                string.IsNullOrWhiteSpace(txn.Party.Phone) ? "" : $"Phone: {txn.Party.Phone}"));
        if (txn.Type == TxnType.OldItemPurchase && !string.IsNullOrWhiteSpace(txn.Party?.Address))
            infoGroup.Rows.Add(Row(false, $"Address: {txn.Party.Address}", ""));
        // Newer bills print each item's own rate in the table; older ones only have one rate for the whole bill.
        var ownRates = txn.Lines.Any(l => l.RatePerGram > 0);
        if (txn.RateUsed > 0 && !ownRates) infoGroup.Rows.Add(Row(false, $"Rate used: {M(txn.RateUsed)} per gram", ""));
        if (txn.Type == TxnType.SaleReturn && txn.Format != BillFormat.Old)
            infoGroup.Rows.Add(Row(false, txn.OriginalNumber.Length > 0 ? $"Original bill: {txn.OriginalNumber}" : "Returned without a bill", ""));
        info.RowGroups.Add(infoGroup);
        ((TableCell)infoGroup.Rows[0].Cells[1]).TextAlignment = TextAlignment.Right;
        doc.Blocks.Add(info);

        if (txn.Type == TxnType.OldItemPurchase)
        {
            AddOldItemPurchase(doc, txn, shop, M);
            return doc;
        }

        // A shop that is not GST registered has no tax column on its sales. A supplier may still have charged tax.
        var showTax = txn.GstRegistered != false || txn.Tax > 0;
        // Jewelry bills (items sold by weight) show weight, metal value and making charge separately.
        var byWeight = txn.Lines.Any(l => l.Weight > 0);
        var items = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        var widths = ownRates ? new[] { 24.0, 140, 32, 50, 66, 80, 100, 40, 80 }
            : byWeight ? new[] { 26.0, 180, 38, 56, 80, 106, 44, 80 } : new[] { 30.0, 260, 60, 90, 60, 100 };
        // Without the tax column (always the last but one) the item's name gets its room.
        IEnumerable<T> Cells<T>(IReadOnlyList<T> all) => showTax ? all : all.Where((_, n) => n != all.Count - 2);
        if (!showTax) widths[1] += widths[^2];
        foreach (var w in Cells(widths)) items.Columns.Add(new TableColumn { Width = new GridLength(w) });
        var g = new TableRowGroup();
        g.Rows.Add(Head(Cells(ownRates
            ? new[] { "#", "Item", "Qty", "Wt (g)", "Rate/g", "Metal value", "Making", "Tax %", "Amount" }
            : byWeight
            ? new[] { "#", "Item", "Qty", "Wt (g)", "Metal value", "Making", "Tax %", "Amount" }
            : new[] { "#", "Item", "Qty", "Rate", "Tax %", "Amount" }).ToArray()));
        var i = 0;
        foreach (var l in txn.Lines)
        {
            var details = l.Product?.FieldValues.Where(v => v.FieldDef?.ShowOnBill == true)
                .OrderBy(v => v.FieldDef!.SortOrder).Select(v => $"{v.FieldDef!.Name}: {v.Value}") ?? Enumerable.Empty<string>();
            var name = l.Product?.Name ?? "";
            var detailText = string.Join(", ", details);
            var discount = l.Discount > 0 ? $"\nDiscount: {M(l.Discount)}" : "";
            var itemText = $"{name}  [{l.Product?.Sku}]{(detailText.Length > 0 ? "\n" + detailText : "")}{discount}";
            var qty = Math.Abs(l.Qty);
            // New bills: before the bill discount and tax, so the column adds up to the subtotal. Older layout: with tax.
            var amount = isNew ? l.Gross : l.LineTotal + l.BillDiscount;
            if (byWeight)
            {
                var cells = new List<string>
                {
                    (++i).ToString(), itemText, $"{qty:0.###}", l.Weight > 0 ? (l.Weight * qty).ToString("0.###") : "",
                    ((l.Rate - l.MakingCharge) * qty).ToString("N2"),
                    l.MakingCharge > 0 ? (l.MakingCharge * qty).ToString("N2") + (l.MakingPercent > 0 ? $" ({l.MakingPercent:0.##}%)" : "") : "",
                    l.TaxRate.ToString("0.##"), amount.ToString("N2")
                };
                if (ownRates) cells.Insert(4, l.RatePerGram > 0 ? l.RatePerGram.ToString("N2") : "");
                g.Rows.Add(Row(false, Cells(cells).ToArray()));
            }
            else
                g.Rows.Add(Row(false, Cells(new[] { (++i).ToString(), itemText,
                    $"{qty:0.###} {l.Product?.Unit}", l.Rate.ToString("N2"), l.TaxRate.ToString("0.##"), amount.ToString("N2") }).ToArray()));
        }
        items.RowGroups.Add(g);
        doc.Blocks.Add(items);

        if (txn.OldItems.Count > 0)
        {
            doc.Blocks.Add(new Paragraph(new Bold(new Run("Old items received"))) { Margin = new Thickness(0, 12, 0, 4) });
            doc.Blocks.Add(OldItemsTable(txn));
        }

        var totals = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        totals.Columns.Add(new TableColumn());
        totals.Columns.Add(new TableColumn { Width = new GridLength(160) });
        var tg = new TableRowGroup();
        if (byWeight)
        {
            var making = txn.Lines.Sum(l => l.MakingCharge * Math.Abs(l.Qty));
            tg.Rows.Add(Row(false, "Metal value", M(txn.Lines.Sum(l => (l.Rate - l.MakingCharge) * Math.Abs(l.Qty)))));
            if (making > 0) tg.Rows.Add(Row(false, "Making charges", M(making)));
            var lineDiscounts = txn.Lines.Sum(l => l.Discount);
            if (lineDiscounts > 0) tg.Rows.Add(Row(false, "Item discounts", "-" + M(lineDiscounts)));
        }
        tg.Rows.Add(Row(false, "Subtotal", M(txn.Subtotal)));
        if (isNew && txn.Discount > 0) tg.Rows.Add(Row(false, "Discount", "-" + M(txn.Discount)));
        // Some items may have no tax; only the rest is the taxable value.
        if (isNew && txn.Tax > 0) tg.Rows.Add(Row(false, "Taxable value", M(txn.Lines.Where(l => l.TaxRate > 0).Sum(l => l.Gross - l.BillDiscount))));
        if (txn.Tax > 0 && string.IsNullOrWhiteSpace(txn.ShopTaxNumber))
            tg.Rows.Add(Row(false, "Tax", M(txn.Tax)));
        else if (txn.Tax > 0)
        {
            tg.Rows.Add(Row(false, "CGST", M(Math.Round(txn.Tax / 2, 2))));
            tg.Rows.Add(Row(false, "SGST", M(txn.Tax - Math.Round(txn.Tax / 2, 2))));
        }
        if (!isNew && txn.Discount > 0) tg.Rows.Add(Row(false, "Discount", "-" + M(txn.Discount)));
        tg.Rows.Add(Row(true, "Total", M(txn.Total)));
        if (txn.OldItemValue > 0)
        {
            tg.Rows.Add(Row(false, "Old item", "-" + M(txn.OldItemValue)));
            tg.Rows.Add(txn.NetPayable < 0
                ? Row(true, "Payable to customer", M(-txn.NetPayable))
                : Row(true, "Net payable", M(txn.NetPayable)));
        }
        if (txn.NetPayable < 0 && txn.OldItemValue > 0)
        {
            tg.Rows.Add(Row(false, $"Paid to customer ({txn.PaymentMode.Label()})", M(-txn.PaidAmount)));
            if (txn.OwedToCustomer > 0) tg.Rows.Add(Row(true, "Balance payable to customer", M(txn.OwedToCustomer)));
        }
        else if (txn.Type == TxnType.SaleReturn && txn.Format != BillFormat.Old)
        {
            if (txn.AdjustedAmount > 0) tg.Rows.Add(Row(false, $"Taken off the unpaid balance of {txn.OriginalNumber}", M(txn.AdjustedAmount)));
            tg.Rows.Add(Row(false, $"Refunded ({txn.PaymentMode.Label()})", M(txn.PaidAmount)));
            if (txn.OwedToCustomer > 0) tg.Rows.Add(Row(true, "Balance payable to customer", M(txn.OwedToCustomer)));
        }
        else if (txn.Type != TxnType.Adjustment)
        {
            tg.Rows.Add(Row(false, $"Paid ({txn.PaymentMode.Label()})", M(txn.PaidAmount)));
            if (txn.Balance != 0) tg.Rows.Add(Row(true, "Balance due", M(txn.Balance)));
        }
        AddLater(tg, txn, M);
        foreach (var r in tg.Rows) foreach (var c in r.Cells) c.TextAlignment = TextAlignment.Right;
        totals.RowGroups.Add(tg);
        doc.Blocks.Add(totals);

        if (!string.IsNullOrWhiteSpace(txn.Notes))
            doc.Blocks.Add(new Paragraph(new Run($"Notes: {txn.Notes}")) { Margin = new Thickness(0, 10, 0, 0) });
        if (txn.Type == TxnType.Sale && !string.IsNullOrWhiteSpace(shop.BillFooter))
            doc.Blocks.Add(new Paragraph(new Italic(new Run(shop.BillFooter))) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 20, 0, 0) });
        return doc;
    }

    /// <summary>Voucher body for old items bought for money: the items, what was paid, and lines to sign on.</summary>
    private static void AddOldItemPurchase(FlowDocument doc, Txn txn, Shop shop, Func<decimal, string> money)
    {
        doc.Blocks.Add(OldItemsTable(txn));

        var totals = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        totals.Columns.Add(new TableColumn());
        totals.Columns.Add(new TableColumn { Width = new GridLength(160) });
        var tg = new TableRowGroup();
        tg.Rows.Add(Row(true, "Total", money(txn.Total)));
        tg.Rows.Add(Row(false, $"Paid to customer ({txn.PaymentMode.Label()})", money(txn.PaidAmount)));
        if (txn.OwedToCustomer > 0) tg.Rows.Add(Row(true, "Balance payable to customer", money(txn.OwedToCustomer)));
        AddLater(tg, txn, money);
        foreach (var r in tg.Rows) foreach (var c in r.Cells) c.TextAlignment = TextAlignment.Right;
        totals.RowGroups.Add(tg);
        doc.Blocks.Add(totals);

        if (!string.IsNullOrWhiteSpace(txn.Notes))
            doc.Blocks.Add(new Paragraph(new Run($"Notes: {txn.Notes}")) { Margin = new Thickness(0, 10, 0, 0) });

        doc.Blocks.Add(Signatures("Customer signature", $"For {shop.Name}"));
    }

    /// <summary>What was settled after the bill was made, and what is unpaid now. Nothing when nothing changed since.</summary>
    private static void AddLater(TableRowGroup rows, Txn txn, Func<decimal, string> money)
    {
        if (txn.Due is not { IsSettledLater: true } due) return;
        if (due.Returned > 0) rows.Rows.Add(Row(false, "Taken off for returned items", "-" + money(due.Returned)));
        if (due.Paid > 0) rows.Rows.Add(Row(false, "Paid later", "-" + money(due.Paid)));
        rows.Rows.Add(Row(true, $"Unpaid on {DateTime.Today:dd-MM-yyyy}", money(Math.Abs(due.Current))));
    }

    /// <summary>Two lines to sign on.</summary>
    internal static Table Signatures(string left, string right)
    {
        var sign = new Table { CellSpacing = 0, Margin = new Thickness(0, 60, 0, 0) };
        sign.Columns.Add(new TableColumn());
        sign.Columns.Add(new TableColumn());
        var sg = new TableRowGroup();
        var line = new string('_', 28);
        var row = Row(false, $"{line}\n{left}", $"{line}\n{right}");
        foreach (var c in row.Cells) c.BorderThickness = new Thickness(0);
        row.Cells[1].TextAlignment = TextAlignment.Right;
        sg.Rows.Add(row);
        sign.RowGroups.Add(sg);
        return sign;
    }

    private static Table OldItemsTable(Txn txn)
    {
        var table = new Table { CellSpacing = 0 };
        foreach (var w in new[] { 26.0, 146, 74, 56, 50, 56, 72, 50, 80 }) table.Columns.Add(new TableColumn { Width = new GridLength(w) });
        var g = new TableRowGroup();
        g.Rows.Add(Head("#", "Old item", "Purity", "Gross", "Less", "Net (g)", "Rate", "Ded %", "Value"));
        var i = 0;
        foreach (var o in txn.OldItems)
        {
            // Items entered by value only have no weights or rate to show.
            string N(decimal d, string format) => d == 0 ? "" : d.ToString(format);
            g.Rows.Add(Row(false, (++i).ToString(), o.Metal.Length > 0 ? $"{o.Description}\n{o.Metal}" : o.Description, o.Purity,
                N(o.GrossWeight, "0.###"), N(o.LessWeight, "0.###"), N(o.NetWeight, "0.###"), N(o.Rate, "N2"),
                N(o.DeductionPercent, "0.##"), o.Value.ToString("N2")));
        }
        foreach (var r in g.Rows) r.Cells[2].TextAlignment = TextAlignment.Left;
        table.RowGroups.Add(g);
        return table;
    }

    private static string TitleFor(Txn txn) => txn.Type switch
    {
        // Only a shop that is GST registered may issue a tax invoice.
        TxnType.Sale => txn.GstRegistered == false ? "INVOICE" : "TAX INVOICE",
        TxnType.Purchase => "PURCHASE",
        TxnType.SaleReturn => "SALES RETURN",
        TxnType.PurchaseReturn => "PURCHASE RETURN",
        TxnType.OldItemPurchase => "OLD ITEM PURCHASE",
        _ => "STOCK ADJUSTMENT"
    };

    internal static TableRow Row(bool bold, params string[] cells)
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
