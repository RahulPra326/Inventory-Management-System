using System.Windows;
using System.Windows.Controls;

namespace Inventory.App.Helpers;

/// <summary>
/// Lets every PasswordBox show its password while the eye button in its template is pressed on.
/// The theme's PasswordBox template binds a plain TextBox to <see cref="TextProperty"/>, which is kept
/// in step with the real password in both directions.
/// </summary>
public static class PasswordReveal
{
    public static readonly DependencyProperty IsRevealedProperty = DependencyProperty.RegisterAttached(
        "IsRevealed", typeof(bool), typeof(PasswordReveal), new PropertyMetadata(false));

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(PasswordReveal), new PropertyMetadata("", OnTextChanged));

    public static bool GetIsRevealed(DependencyObject o) => (bool)o.GetValue(IsRevealedProperty);
    public static void SetIsRevealed(DependencyObject o, bool value) => o.SetValue(IsRevealedProperty, value);
    public static string GetText(DependencyObject o) => (string)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string value) => o.SetValue(TextProperty, value);

    /// <summary>Call once at startup.</summary>
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(PasswordBox), PasswordBox.PasswordChangedEvent,
            new RoutedEventHandler((s, _) =>
            {
                var box = (PasswordBox)s;
                if (GetText(box) != box.Password) SetText(box, box.Password);
            }));

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PasswordBox box && e.NewValue is string text && box.Password != text) box.Password = text;
    }
}
