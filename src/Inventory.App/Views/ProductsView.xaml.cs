using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;

namespace Inventory.App.Views;

public partial class ProductsView : UserControl
{
    public ProductsView()
    {
        InitializeComponent();
        // Staff do not see cost prices.
        if (!AppServices.Session.IsOwner) CostColumn.Visibility = Visibility.Collapsed;
        // Only shops with making charges switched on (jewelry) see the making column.
        if (AppServices.Session.Shop?.UseMakingCharges != true) MakingColumn.Visibility = Visibility.Collapsed;
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ProductsViewModel vm && vm.EditCommand.CanExecute(null)) vm.EditCommand.Execute(null);
    }
}
