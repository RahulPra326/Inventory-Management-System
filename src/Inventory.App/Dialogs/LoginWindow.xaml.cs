using System.Windows;
using Inventory.App.Helpers;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

public partial class LoginWindow : Window
{
    private readonly int? _rememberedShopId;
    private readonly string? _rememberedUsername;

    /// <param name="shopId">The business to select, such as the one just registered.</param>
    /// <param name="username">A username to fill in, such as the new owner's.</param>
    public LoginWindow(int? shopId = null, string? username = null)
    {
        InitializeComponent();
        var settings = LocalSettings.Load();
        _rememberedShopId = settings.RememberedShopId;
        _rememberedUsername = settings.RememberedUsername;
        RememberBox.IsChecked = !string.IsNullOrEmpty(_rememberedUsername);

        var shops = AppServices.Auth.GetShops();
        BusinessPanel.Visibility = shops.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        BusinessBox.ItemsSource = shops;
        BusinessBox.SelectedItem = shops.FirstOrDefault(s => s.Id == shopId)
                                   ?? shops.FirstOrDefault(s => s.Id == _rememberedShopId)
                                   ?? shops.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(username)) UsernameBox.Text = username;

        Loaded += (_, _) =>
        {
            if (UsernameBox.Text.Length > 0) PasswordBox.Focus();
            else UsernameBox.Focus();
        };
    }

    private Shop? SelectedShop => BusinessBox.SelectedItem as Shop;

    private void BusinessBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var shop = SelectedShop;
        Badge.ShopName = shop?.Name;
        Badge.Logo = shop?.Logo;
        ShopNameText.Text = shop?.Name ?? "Inventory Management";
        Title = shop == null ? "Sign in - Inventory Management" : $"Sign in - {shop.Name}";
        // The remembered username belongs to the remembered business.
        if (shop != null && shop.Id == _rememberedShopId && !string.IsNullOrEmpty(_rememberedUsername))
        {
            if (UsernameBox.Text.Length == 0) UsernameBox.Text = _rememberedUsername;
        }
        else if (UsernameBox.Text == _rememberedUsername)
        {
            UsernameBox.Text = "";
        }
        ErrorPanel.Visibility = Visibility.Collapsed;
    }

    private void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var shop = SelectedShop;
        if (shop == null)
        {
            ShowError("Choose your business.");
            return;
        }
        var result = AppServices.Auth.Login(shop.Id, UsernameBox.Text, PasswordBox.Password);
        if (result == null)
        {
            ShowError("Wrong username or password.");
            PasswordBox.Clear();
            PasswordBox.Focus();
            return;
        }
        var remember = RememberBox.IsChecked == true;
        LocalSettings.Update(s =>
        {
            s.RememberedUsername = remember ? result.Value.user.Username : null;
            s.RememberedShopId = remember ? shop.Id : null;
        });
        AppServices.Session.User = result.Value.user;
        AppServices.Session.Shop = result.Value.shop;
        DialogResult = true;
    }

    /// <summary>True when the window closed because the user asked to register another business.</summary>
    public bool RegisterRequested { get; private set; }

    private void Back_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Register_Click(object sender, RoutedEventArgs e)
    {
        RegisterRequested = true;
        DialogResult = false;
    }

    private void Forgot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ForgotPasswordWindow(UsernameBox.Text, SelectedShop?.Id) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        UsernameBox.Text = dlg.Username;
        PasswordBox.Clear();
        ErrorPanel.Visibility = Visibility.Collapsed;
        PasswordBox.Focus();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
    }
}
