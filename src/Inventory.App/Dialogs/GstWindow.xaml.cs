using System.Windows;

namespace Inventory.App.Dialogs;

/// <summary>Asks the owner of an older shop whether it is registered for GST.</summary>
public partial class GstWindow : Window
{
    public GstWindow()
    {
        InitializeComponent();
        Gstin.Text = AppServices.Session.Shop!.TaxNumber;
    }

    private void Choice_Changed(object sender, RoutedEventArgs e)
    {
        GstinPanel.Visibility = Yes.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = true;
        if (Yes.IsChecked == true) Gstin.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var registered = Yes.IsChecked == true;
        // On "No" the number stays as it was.
        var gstin = registered ? Gstin.Text : AppServices.Session.Shop!.TaxNumber;
        if (!Ui.Try(() => AppServices.Shops.SetGst(AppServices.Session.ShopId, registered, gstin))) return;
        AppServices.RefreshShop();
        DialogResult = true;
    }
}
