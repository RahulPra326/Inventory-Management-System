using System.Windows;

namespace Inventory.App.Dialogs;

public partial class LoginWindow : Window
{
    public LoginWindow()
    {
        InitializeComponent();
    }

    private void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var result = AppServices.Auth.Login(UsernameBox.Text, PasswordBox.Password);
        if (result == null)
        {
            ShowError("Wrong username or password.");
            PasswordBox.Clear();
            PasswordBox.Focus();
            return;
        }
        AppServices.Session.User = result.Value.user;
        AppServices.Session.Shop = result.Value.shop;
        DialogResult = true;
    }

    private void Forgot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ForgotPasswordWindow(UsernameBox.Text) { Owner = this };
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
