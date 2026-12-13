using System.Windows;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.Dialogs;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        TemplateBox.ItemsSource = ShopTemplates.All;
        TemplateBox.SelectedItem = ShopTemplates.General;
        ShopName.Focus();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (Password.Password != Confirm.Password)
        {
            Ui.Error("The two passwords do not match.");
            return;
        }
        var shop = new Shop
        {
            Name = ShopName.Text.Trim(), Phone = Phone.Text.Trim(), TaxNumber = TaxNumber.Text.Trim(),
            Address = Address.Text.Trim(),
            CurrencySymbol = string.IsNullOrWhiteSpace(Currency.Text) ? "₹" : Currency.Text.Trim()
        };
        if (!Ui.Try(() => AppServices.Auth.CreateShop(shop, Username.Text, OwnerName.Text, Password.Password,
                (string)TemplateBox.SelectedItem)))
            return;

        var code = AppServices.Auth.GenerateRecoveryCode(shop.Id);
        new RecoveryCodeWindow(code,
            $"Your shop is ready. Sign in as '{Username.Text.Trim().ToLowerInvariant()}' with the password you chose. " +
            "If you ever forget the password, use this code on the sign-in screen (Forgot password?).")
        { Owner = this }.ShowDialog();
        DialogResult = true;
    }
}
