using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;

namespace Inventory.App.Views;

public partial class PartiesView : UserControl
{
    public PartiesView() => InitializeComponent();

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is PartiesViewModel vm && vm.EditCommand.CanExecute(null)) vm.EditCommand.Execute(null);
    }
}
