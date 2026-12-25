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
            AppServices.TakeDailyBackup();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The database could not be opened.\n\n{ex.Message}", "Inventory Management",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        ShowLanding();
    }

    /// <summary>
    /// Shows the start page (Register business / Sign in) until someone signs in to a business, then the main window.
    /// Closing the start page exits the app. Back on the register or sign-in screen returns to it.
    /// </summary>
    public void ShowLanding()
    {
        string? signInAs = null;
        int? signInShop = null;
        var register = false;
        while (true)
        {
            // Right after registering, go straight to sign-in with the new business and owner filled in.
            if (signInAs == null && !register)
            {
                var landing = new LandingWindow();
                if (landing.ShowDialog() != true) { Shutdown(); return; }
                register = landing.Choice == LandingChoice.Register;
            }
            if (register)
            {
                register = false;
                var setup = new SetupWindow();
                if (setup.ShowDialog() == true) (signInShop, signInAs) = (setup.ShopId, setup.OwnerUsername);
                continue;
            }
            var login = new LoginWindow(signInShop, signInAs);
            (signInShop, signInAs) = (null, null);
            if (login.ShowDialog() == true) break;
            register = login.RegisterRequested;
        }

        // Shops created before password recovery existed get a recovery code on the owner's next sign-in.
        var session = AppServices.Session;
        if (session.IsOwner && !AppServices.Auth.HasRecoveryCode(session.ShopId))
        {
            var code = AppServices.Auth.GenerateRecoveryCode(session.ShopId);
            new RecoveryCodeWindow(code,
                "Your shop does not have a recovery code yet. If you forget your password, enter this code on the sign-in screen (Forgot password?) to set a new one.")
                .ShowDialog();
        }

        // Shops from before the GST choice existed: the owner is asked. Closed without an answer, it is asked again next time.
        if (session.IsOwner && session.Shop!.GstRegistered == null) new GstWindow().ShowDialog();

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
