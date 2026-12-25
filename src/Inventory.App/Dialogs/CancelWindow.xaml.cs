using System.Windows;
using Inventory.App.Helpers;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.Dialogs;

/// <summary>Asks for the reason and a confirmation before the owner cancels a bill or a payment, and says what money has to go back.</summary>
public partial class CancelWindow : Window
{
    private readonly Action<string> _cancel;

    private CancelWindow(string number, string what, string settle, Action<string> cancel)
    {
        InitializeComponent();
        Owner = Ui.Owner;
        _cancel = cancel;
        Title = $"Cancel {number}";
        Heading.Text = $"Cancel {number}?";
        What.Text = what;
        Settle.Text = settle;
        SettleBox.Visibility = settle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = $"Cancel {number}";
        Reason.Focus();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (Ui.Try(() => _cancel(Reason.Text))) DialogResult = true;
    }

    private static AppSession S => AppServices.Session;

    private static bool Run(CancelWindow window, string number, string settle)
    {
        if (window.ShowDialog() != true) return false;
        Ui.Info($"{number} is cancelled.{(settle.Length > 0 ? "\n\n" + settle : "")}");
        return true;
    }

    /// <summary>Returns true when the bill was cancelled.</summary>
    public static bool Bill(Txn txn)
    {
        if (AppServices.Cancels.Problem(S.ShopId, txn.Id) is { } problem) { Ui.Error(problem); return false; }
        var settle = CancelService.WhatToSettle(txn, Format.Money);
        return Run(new CancelWindow(txn.Number,
            $"{txn.Type.Label()} of {Format.Money(txn.Total)}, {txn.Date:dd-MM-yyyy}{(txn.Party == null ? "" : $", {txn.Party.Name}")}.\n\n" +
            "It keeps its number and stays in the history, marked CANCELLED. Its stock change is undone, and it no longer counts in sales, tax and balances.",
            settle, reason => AppServices.Cancels.CancelBill(S.ShopId, S.UserId, txn.Id, reason)), txn.Number, settle);
    }

    /// <summary>Returns true when the payment was cancelled.</summary>
    public static bool Payment(Payment p)
    {
        if (p.IsCancelled) { Ui.Error($"{p.Number} is already cancelled."); return false; }
        var settle = p.Direction == PaymentDirection.Received
            ? $"If the money was really taken, give back {Format.Money(p.Amount)} to {p.Party!.Name}."
            : $"If the money was really paid, collect {Format.Money(p.Amount)} from {p.Party!.Name}.";
        return Run(new CancelWindow(p.Number,
            $"{p.Direction.Label()}: {Format.Money(p.Amount)}, {p.Date:dd-MM-yyyy}, {p.Party.Name}.\n\n" +
            $"What it settled becomes unpaid again on {string.Join(", ", p.Allocations.Select(a => a.TxnNumber))}.",
            settle, reason => AppServices.Cancels.CancelPayment(S.ShopId, S.UserId, p.Id, reason)), p.Number, settle);
    }
}
