using System.Windows;
using System.Windows.Input;
using Inventory.Core.Services;

namespace Inventory.App.Dialogs;

/// <summary>Shows what is in a backup and, after the owner's password, replaces all data with it. Cancel is the default button.</summary>
public partial class RestoreWindow : Window
{
    private readonly BackupInfo _info;
    /// <summary>Where the data from before the restore was saved.</summary>
    public string SafetyBackup { get; private set; } = "";

    public RestoreWindow(BackupInfo info)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _info = info;
        FileText.Text = info.Path;
        MadeText.Text = info.MadeAt.ToString("d MMMM yyyy, HH:mm");
        LatestText.Text = info.LatestBill?.ToString("d MMMM yyyy, HH:mm") ?? "No bills";
        BusinessText.Text = string.Join("\n", info.Businesses);
        PasswordBox.Focus();
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        ErrorPanel.Visibility = Visibility.Collapsed;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            SafetyBackup = AppServices.Backups.Restore(_info.Path, AppServices.Session.UserId, PasswordBox.Password);
            DialogResult = true;
        }
        catch (InvalidOperationException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorPanel.Visibility = Visibility.Visible;
            PasswordBox.Clear();
            PasswordBox.Focus();
        }
        finally { Mouse.OverrideCursor = null; }
    }
}
