using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;

namespace Inventory.App.Controls;

/// <summary>Old items with add, edit and remove. Its data is an <see cref="OldItemsViewModel"/>.</summary>
public partial class OldItemsList : UserControl
{
    public OldItemsList() => InitializeComponent();

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Two quick clicks on the row's own buttons are not a request to edit.
        for (var d = e.OriginalSource as System.Windows.DependencyObject; d != null && d != Grid;
             d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : null)
            if (d is Button) return;
        if (DataContext is OldItemsViewModel { Selected: { } item } vm) vm.EditCommand.Execute(item);
    }
}
