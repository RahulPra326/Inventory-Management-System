using System.Windows;
using System.Windows.Threading;
using Inventory.App.Dialogs;
using Inventory.Core.Data;

namespace Inventory.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        Helpers.PasswordReveal.Register();
        Helpers.ThemeManager.ApplySaved();

        try
        {
            AppServices.Initialize(new Database(Database.DefaultPath));
            TakeDailyBackup();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The database could not be opened.\n\n{ex.Message}", "Inventory Management",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (!AppServices.Auth.HasAnyShop())
        {
            var setup = new SetupWindow();
            if (setup.ShowDialog() != true) { Shutdown(); return; }
        }
        ShowLogin();
    }

    /// <summary>One automatic copy of the data per day in the backups folder; the newest 10 are kept.</summary>
    private static void TakeDailyBackup()
    {
        try { AppServices.Database.DailyBackup(DateTime.Today); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // A failed automatic backup must not stop the shop from working; the next start tries again.
        }
    }

    /// <summary>Shows the login window, then the main window. Closing the login exits the app.</summary>
    public void ShowLogin()
    {
        var login = new LoginWindow();
        if (login.ShowDialog() != true) { Shutdown(); return; }

        // Shops created before password recovery existed get a recovery code on the owner's next sign-in.
        var session = AppServices.Session;
        if (session.IsOwner && !AppServices.Auth.HasRecoveryCode(session.ShopId))
        {
            var code = AppServices.Auth.GenerateRecoveryCode(session.ShopId);
            new RecoveryCodeWindow(code,
                "Your shop does not have a recovery code yet. If you forget your password, enter this code on the sign-in screen (Forgot password?) to set a new one.")
                .ShowDialog();
        }

        var main = new ShellWindow();
        MainWindow = main;
        main.Closed += (_, _) =>
        {
            if (!main.IsLoggingOut) Shutdown();
        };
        main.Show();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Ui.Error(e.Exception.GetBaseException().Message);
        e.Handled = true;
    }
}
