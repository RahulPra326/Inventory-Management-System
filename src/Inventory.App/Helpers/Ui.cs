using System.Windows;

namespace Inventory.App;

/// <summary>Message box shortcuts.</summary>
public static class Ui
{
    private const string Title = "Inventory Management";

    public static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                                    ?? Application.Current?.MainWindow;

    public static void Info(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Information);
    public static void Error(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Warning);
    public static bool Confirm(string message) =>
        Show(message, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private static MessageBoxResult Show(string message, MessageBoxButton buttons, MessageBoxImage image)
    {
        var owner = Owner;
        return owner != null && owner.IsVisible
            ? MessageBox.Show(owner, message, Title, buttons, image)
            : MessageBox.Show(message, Title, buttons, image);
    }

    /// <summary>Runs an action and shows its error as a message instead of crashing. Returns true on success.</summary>
    public static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Microsoft.EntityFrameworkCore.DbUpdateException
                                       or System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Error(ex.GetBaseException().Message);
            return false;
        }
    }
}
