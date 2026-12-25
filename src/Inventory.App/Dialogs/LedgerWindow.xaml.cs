using System.Windows;
using System.Windows.Input;
using Inventory.App.ViewModels;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class LedgerWindow : Window
{
    public LedgerWindow(Party party)
    {
        InitializeComponent();
        Owner = Ui.Owner;
        DataContext = new LedgerViewModel(party);
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is LedgerViewModel vm && vm.OpenCommand.CanExecute(null)) vm.OpenCommand.Execute(null);
    }
}
