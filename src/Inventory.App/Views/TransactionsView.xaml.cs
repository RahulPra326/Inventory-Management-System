using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;

namespace Inventory.App.Views;

public partial class TransactionsView : UserControl
{
    public TransactionsView() => InitializeComponent();

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is TransactionsViewModel vm && vm.OpenCommand.CanExecute(null)) vm.OpenCommand.Execute(null);
    }
}
