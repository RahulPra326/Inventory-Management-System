using System.Windows;

namespace Inventory.App.Dialogs;

public enum LandingChoice { None, Register, Login }

/// <summary>
/// The first screen: register a business or sign in. A computer can hold several businesses,
/// so Register is always offered; Sign in needs at least one business.
/// </summary>
public partial class LandingWindow : Window
{
    public LandingChoice Choice { get; private set; }

    public LandingWindow()
    {
        InitializeComponent();
        var shops = AppServices.Auth.GetShops();

        if (shops.Count == 0)
        {
            LoginTile.IsEnabled = false;
            LoginHint.Text = "Register your business first. Its owner account is used to sign in.";
            Loaded += (_, _) => RegisterTile.Focus();
            return;
        }

        if (shops.Count == 1)
        {
            var shop = shops[0];
            Badge.ShopName = shop.Name;
            Badge.Logo = shop.Logo;
            ShopNameText.Text = shop.Name;
            Title = $"{shop.Name} - Inventory Management";
            TaglineText.Text = "Inventory Management";
        }
        else
        {
            TaglineText.Text = $"{shops.Count} businesses on this computer.";
        }
        IntroText.Text = "Sign in to continue, or register another business on this computer.";
        RegisterHint.Text = "Add another business to this computer. Each has its own stock, bills and users.";
        Loaded += (_, _) => LoginTile.Focus();
    }

    private void Register_Click(object sender, RoutedEventArgs e) => Close(LandingChoice.Register);
    private void Login_Click(object sender, RoutedEventArgs e) => Close(LandingChoice.Login);

    private void Close(LandingChoice choice)
    {
        Choice = choice;
        DialogResult = true;
    }
}
