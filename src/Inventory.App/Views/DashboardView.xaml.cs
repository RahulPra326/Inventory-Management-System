using System.Windows.Controls;
using System.Windows.Input;

namespace Inventory.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView() => InitializeComponent();

    /// <summary>The list shows all its rows, so the wheel scrolls the page instead of stopping over the list.</summary>
    private void LowStock_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta);
        e.Handled = true;
    }
}