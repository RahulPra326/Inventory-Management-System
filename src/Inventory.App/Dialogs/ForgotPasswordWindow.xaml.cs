using System.Windows;

namespace Inventory.App.Dialogs;

/// <summary>Resets a password with the shop's recovery code, then shows the replacement code.</summary>
public partial class ForgotPasswordWindow : Window
{
    public string Username => UsernameBox.Text.Trim();

    private readonly int? _shopId;

    /// <param name="shopId">The business chosen on the sign-in screen; its recovery code is the one that works.</param>
    public ForgotPasswordWindow(string username, int? shopId = null)
    {
        _shopId = shopId;
        InitializeComponent();
        UsernameBox.Text = username;
        Loaded += (_, _) => (string.IsNullOrWhiteSpace(username) ? UsernameBox : (UIElement)CodeBox).Focus();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (PasswordBox.Password != ConfirmBox.Password)
        {
            ShowError("The two passwords do not match.");
            return;
        }
        string newCode;
        try
        {
            newCode = AppServices.Auth.ResetPasswordWithRecoveryCode(UsernameBox.Text, CodeBox.Text, PasswordBox.Password, _shopId);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ShowError(ex.Message);
            return;
        }

        new RecoveryCodeWindow(newCode,
            "Your password has been changed. The recovery code you used no longer works, so here is a new one.")
        { Owner = this }.ShowDialog();
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
    }
}
