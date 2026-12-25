using System.Windows;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.Dialogs;

public partial class SetupWindow : Window
{
    /// <summary>The owner's username, set once the shop is created, so sign-in can fill it in.</summary>
    public string OwnerUsername { get; private set; } = "";
    /// <summary>The new business's id, set once it is created.</summary>
    public int ShopId { get; private set; }
    private byte[]? _logo;

    public SetupWindow()
    {
        InitializeComponent();
        TemplateBox.ItemsSource = ShopTemplates.All;
        TemplateBox.SelectedItem = ShopTemplates.General;
        ShopName.Focus();
    }

    private void TemplateBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        TemplateSummary.Text = TemplateBox.SelectedItem is string name ? ShopTemplates.Get(name).Summary : "";

    private void ChooseLogo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose your shop's logo", Filter = Helpers.LogoImage.FileFilter };
        if (dlg.ShowDialog(this) != true) return;
        if (!Ui.Try(() => _logo = Helpers.LogoImage.FromFile(dlg.FileName))) return;
        ShowLogo();
    }

    private void RemoveLogo_Click(object sender, RoutedEventArgs e)
    {
        _logo = null;
        ShowLogo();
    }

    private void ShopName_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Badge.ShopName = ShopName.Text;

    /// <summary>A typed GSTIN means Yes, and no GSTIN means No, unless the user then chooses otherwise.</summary>
    private void TaxNumber_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TaxNumber.Text)) GstNo.IsChecked = true;
        else GstYes.IsChecked = true;
    }

    private void ShowLogo()
    {
        Badge.Logo = _logo;
        RemoveLogoButton.Visibility = _logo == null ? Visibility.Collapsed : Visibility.Visible;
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
            Name = ShopName.Text.Trim(), Phone = Phone.Text.Trim(), TaxNumber = TaxNumber.Text.Trim(), GstRegistered = GstYes.IsChecked == true,
            Address = Address.Text.Trim(), Logo = _logo,
            CurrencySymbol = string.IsNullOrWhiteSpace(Currency.Text) ? "₹" : Currency.Text.Trim()
        };
        if (!Ui.Try(() => AppServices.Auth.CreateShop(shop, Username.Text, OwnerName.Text, Password.Password,
                (string)TemplateBox.SelectedItem)))
            return;

        OwnerUsername = Username.Text.Trim().ToLowerInvariant();
        ShopId = shop.Id;
        var code = AppServices.Auth.GenerateRecoveryCode(shop.Id);
        new RecoveryCodeWindow(code,
            $"Your shop is ready. Sign in as '{Username.Text.Trim().ToLowerInvariant()}' with the password you chose. " +
            "If you ever forget the password, use this code on the sign-in screen (Forgot password?).")
        { Owner = this }.ShowDialog();
        DialogResult = true;
    }
}
