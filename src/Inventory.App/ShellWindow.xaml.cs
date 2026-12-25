using System.Windows;
using System.Windows.Controls;
using Inventory.App.ViewModels;

namespace Inventory.App;

public partial class ShellWindow : Window
{
    public bool IsLoggingOut { get; private set; }

    public ShellWindow()
    {
        InitializeComponent();
        var vm = new ShellViewModel();
        DataContext = vm;
        // Keep the menu highlight in step when a page opens from a shortcut key (F2/F3/F4) or a button.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.CurrentPage)) HighlightMenu(vm.CurrentPage);
        };
    }

    private void HighlightMenu(string page)
    {
        foreach (var item in FindMenuItems(this))
            if (item.CommandParameter as string == page) item.IsChecked = true;
    }

    private static IEnumerable<RadioButton> FindMenuItems(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is RadioButton { GroupName: "nav" } rb) yield return rb;
            foreach (var nested in FindMenuItems(child)) yield return nested;
        }
    }

    private void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (Ui.Confirm("Sign out?")) SignOut();
    }

    /// <summary>Closes this window and returns to the start page.</summary>
    public void SignOut()
    {
        IsLoggingOut = true;
        AppServices.Session.User = null;
        AppServices.Session.Shop = null;
        Close();
        ((App)Application.Current).ShowLanding();
    }
}
