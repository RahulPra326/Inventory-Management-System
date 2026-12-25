using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class PaymentWindow : Window
{
    private readonly PaymentViewModel _vm;

    private PaymentWindow(PaymentViewModel vm)
    {
        InitializeComponent();
        Owner = Ui.Owner;
        DataContext = _vm = vm;
        Loaded += (_, _) => { AmountBox.Focus(); AmountBox.SelectAll(); };
    }

    /// <summary>Opens the window for a customer or supplier, or for one of their bills. Returns true when a payment was saved.</summary>
    public static bool Show(Party party, PaymentDirection direction, int? billId = null)
    {
        var vm = new PaymentViewModel(party, direction, billId);
        if (vm.Bills.Count == 0)
        {
            Ui.Error(direction == PaymentDirection.Received ? $"{party.Name} owes you nothing." : $"You owe {party.Name} nothing.");
            return false;
        }
        return new PaymentWindow(vm).ShowDialog() == true;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save(print: false);
    private void SaveAndPrint_Click(object sender, RoutedEventArgs e) => Save(print: true);

    private void Save(bool print)
    {
        // Enter saves without leaving the box first, so what was typed there is taken over now.
        (Keyboard.FocusedElement as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        if (!_vm.Save()) return;
        if (print) BillPreviewWindow.ShowPayment(_vm.SavedId!.Value);
        DialogResult = true;
    }
}
