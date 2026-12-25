using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;

namespace Inventory.App.Views;

public partial class ReturnFromBillView : UserControl
{
    public ReturnFromBillView()
    {
        InitializeComponent();
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not ReturnFromBillViewModel vm) return;
        e.Handled = true;
        SearchBox.GetBindingExpression(TextBox.TextProperty)!.UpdateSource(); // the box waits a moment while typing
        vm.PickCommand.Execute(null);
    }
}
