using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.Helpers;

/// <summary>Builds the printed payment receipt and ledger.</summary>
public static class AccountDocument
{
    private static string Gstin(Shop shop) => shop.ChargesGst ? shop.TaxNumber : "";

    public static FlowDocument Receipt(Payment p, Shop shop)
    {
        string M(decimal d) => $"{shop.CurrencySymbol}{d:N2}";
        var received = p.Direction == PaymentDirection.Received;
        var doc = BillDocument.Start(shop, Gstin(shop), received ? "PAYMENT RECEIPT" : "PAYMENT VOUCHER");
        if (p.IsCancelled) doc.Blocks.Add(BillDocument.CancelledMark(p.CancelledAt!.Value, "", p.CancelReason));
        doc.Blocks.Add(BillDocument.Info(
            ($"No: {p.Number}", $"Date: {p.Date:dd-MM-yyyy}"),
            ($"{(received ? "Received from" : "Paid to")}: {p.Party!.Name}", string.IsNullOrWhiteSpace(p.Party.Phone) ? "" : $"Phone: {p.Party.Phone}")));

        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        table.Columns.Add(new TableColumn());
        table.Columns.Add(new TableColumn { Width = new GridLength(160) });
        var g = new TableRowGroup();
        g.Rows.Add(BillDocument.Head("Against bill", "Amount"));
        foreach (var a in p.Allocations) g.Rows.Add(BillDocument.Row(false, a.TxnNumber, M(a.Amount)));
        g.Rows.Add(BillDocument.Row(true, $"{(received ? "Received" : "Paid")} ({p.Mode.Label()})", M(p.Amount)));
        foreach (var r in g.Rows) r.Cells[1].TextAlignment = TextAlignment.Right;
        table.RowGroups.Add(g);
        doc.Blocks.Add(table);

        if (!string.IsNullOrWhiteSpace(p.Note)) doc.Blocks.Add(new Paragraph(new Run($"Note: {p.Note}")) { Margin = new Thickness(0, 10, 0, 0) });
        doc.Blocks.Add(BillDocument.Signatures($"{(p.Party.Type == PartyType.Supplier ? "Supplier" : "Customer")} signature", $"For {shop.Name}"));
        return doc;
    }

    public static FlowDocument Ledger(Ledger l, Shop shop)
    {
        string M(decimal d) => d == 0 ? "" : $"{d:N2}";
        string B(decimal d) => $"{Math.Abs(d):N2}{(d > 0 ? " Dr" : d < 0 ? " Cr" : "")}";
        var doc = BillDocument.Start(shop, Gstin(shop), "LEDGER");
        doc.Blocks.Add(BillDocument.Info(
            ($"{(l.Party.Type == PartyType.Supplier ? "Supplier" : "Customer")}: {l.Party}", $"{l.From:dd-MM-yyyy} to {l.To:dd-MM-yyyy}")));

        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var w in new[] { 76.0, 80, 190, 92, 92, 110 }) table.Columns.Add(new TableColumn { Width = new GridLength(w) });
        var g = new TableRowGroup();
        g.Rows.Add(BillDocument.Head("Date", "Number", "Details", $"Debit {shop.CurrencySymbol}", $"Credit {shop.CurrencySymbol}", $"Balance {shop.CurrencySymbol}"));
        g.Rows.Add(BillDocument.Row(true, "", "", "Opening balance", "", "", B(l.Opening)));
        foreach (var r in l.Rows)
            g.Rows.Add(BillDocument.Row(false, r.Date.ToString("dd-MM-yyyy"), r.Number, r.Description, M(r.Debit), M(r.Credit), B(r.Balance)));
        g.Rows.Add(BillDocument.Row(true, "", "", "Closing balance", M(l.TotalDebit), M(l.TotalCredit), B(l.Closing)));
        foreach (var r in g.Rows) r.Cells[2].TextAlignment = TextAlignment.Left;
        table.RowGroups.Add(g);
        doc.Blocks.Add(table);
        doc.Blocks.Add(new Paragraph(new Run($"Dr: {l.Party.Name} owes {shop.Name}. Cr: {shop.Name} owes {l.Party.Name}."))
        { Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 10, 0, 0) });
        return doc;
    }
}
