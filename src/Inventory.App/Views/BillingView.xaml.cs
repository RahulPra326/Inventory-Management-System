using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Inventory.App.ViewModels;
using Inventory.Core.Services;

namespace Inventory.App.Views;

public partial class BillingView : UserControl
{
    public BillingView()
    {
        InitializeComponent();
        // Going from one billing page to another (e.g. sale to purchase) keeps this view and only changes its data,
        // so the columns are set each time the data changes, not just when the view loads.
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is BillingViewModel) UpdateColumns();
        };
    }

    private BillingViewModel Vm => (BillingViewModel)DataContext;

    private void OnLoaded(object sender, RoutedEventArgs e) => SearchBox.Focus();

    private void UpdateColumns()
    {
        // A stock adjustment only changes quantities, so money columns are hidden.
        var money = Vm.ShowPayment ? Visibility.Visible : Visibility.Collapsed;
        RateColumn.Visibility = DiscColumn.Visibility = AmountColumn.Visibility = money;
        TaxColumn.Visibility = Vm.ShowTax ? Visibility.Visible : Visibility.Collapsed;
        UpdateJewelryColumns();
        SearchBox.Focus();
    }

    /// <summary>Weight and making charge columns only for shops that price by weight (jewelry sales and returns).</summary>
    private void UpdateJewelryColumns()
    {
        MakingPercentColumn.Visibility = MakingColumn.Visibility = Vm.ShowMaking ? Visibility.Visible : Visibility.Collapsed;
        RateColumn.Header = Vm.ShowMaking ? "Price / pc" : "Rate";
        FitColumns();
    }

    private void LinesGrid_SizeChanged(object sender, SizeChangedEventArgs e) => FitColumns();

    /// <summary>
    /// Jewelry bills have two more columns. When they do not all fit, weight, stock and unit move under the item name
    /// so the columns that are edited, and the amount, stay in view.
    /// </summary>
    private void FitColumns()
    {
        if (DataContext is not BillingViewModel vm) return;
        var narrow = vm.ShowMaking && LinesGrid.ActualWidth < 860;
        LinesGrid.Tag = narrow ? "Narrow" : null;
        StockColumn.Visibility = UnitColumn.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        WeightColumn.Visibility = vm.ShowRate && !narrow ? Visibility.Visible : Visibility.Collapsed;
    }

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
