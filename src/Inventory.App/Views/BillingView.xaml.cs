using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;
using Inventory.Core.Services;

namespace Inventory.App.Views;

public partial class BillingView : UserControl
{
    public BillingView() => InitializeComponent();

    private BillingViewModel Vm => (BillingViewModel)DataContext;

    private void OnLoaded(object sender, RoutedEventArgs e) => SearchBox.Focus();

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Vm.AddFromSearchCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && MatchList.Items.Count > 0)
        {
            MatchList.Focus();
            (MatchList.ItemContainerGenerator.ContainerFromItem(MatchList.SelectedItem) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private void MatchList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AddSelected();

    private void MatchList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddSelected(); e.Handled = true; }
        else if (e.Key == Key.Escape) { SearchBox.Focus(); e.Handled = true; }
    }

    private void AddSelected()
    {
        if (MatchList.SelectedItem is ProductStock item) Vm.AddProductCommand.Execute(item);
        SearchBox.Focus();
    }
}
