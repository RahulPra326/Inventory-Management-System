using System.Windows;
using Inventory.App.ViewModels;
using Inventory.Core.Services;

namespace Inventory.App.Dialogs;

/// <summary>Details of the old items a customer gives in exchange on a sale.</summary>
public partial class OldItemsWindow : Window
{
    private readonly OldItemsViewModel _vm;
    public List<OldItemInput> Result => _vm.Items.ToList();

    public OldItemsWindow(IEnumerable<OldItemInput> items)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        DataContext = _vm = new OldItemsViewModel(items);
    }

    private void Done_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
