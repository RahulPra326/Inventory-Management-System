using System.Windows;
using Inventory.Core.Models;

namespace Inventory.App.Dialogs;

/// <summary>Adds a user, or changes an existing user's password.</summary>
public partial class UserEditWindow : Window
{
    private readonly int _shopId;
    private readonly User? _user;

    public UserEditWindow(int shopId, User? user = null)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _shopId = shopId;
        _user = user;
        RoleBox.ItemsSource = Enum.GetValues(typeof(UserRole));
        RoleBox.SelectedItem = UserRole.Staff;
        if (user != null)
        {
            Title = $"Change password for {user.Username}";
            NewUserPanel.Visibility = Visibility.Collapsed;
            PasswordBox.Focus();
        }
        else
        {
            Title = "Add user";
            UsernameBox.Focus();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PasswordBox.Password != ConfirmBox.Password)
        {
            Ui.Error("The two passwords do not match.");
            return;
        }
        var ok = _user == null
            ? Ui.Try(() => AppServices.Auth.CreateUser(_shopId, UsernameBox.Text, FullNameBox.Text, PasswordBox.Password,
                (UserRole)RoleBox.SelectedItem))
            : Ui.Try(() => AppServices.Auth.SetPassword(_user.Id, PasswordBox.Password));
        if (ok) DialogResult = true;
    }
}
