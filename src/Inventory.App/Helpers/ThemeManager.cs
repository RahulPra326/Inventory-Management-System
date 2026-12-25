using System.Windows;
using System.Windows.Media;

namespace Inventory.App.Helpers;

/// <summary>A colour theme the user can pick, with colours for its preview card.</summary>
public record ThemeInfo(string Key, string Name, string Description, string Sidebar, string Page, string Accent)
{
    public Brush SidebarPreview => (Brush)new BrushConverter().ConvertFromString(Sidebar)!;
    public Brush PagePreview => (Brush)new BrushConverter().ConvertFromString(Page)!;
    public Brush AccentPreview => (Brush)new BrushConverter().ConvertFromString(Accent)!;
}

/// <summary>
/// Switches the app's colour palette at run time and remembers the choice on this computer.
/// The palette is the first merged dictionary in App.xaml; every style reads its colours with DynamicResource.
/// </summary>
public static class ThemeManager
{
    public static IReadOnlyList<ThemeInfo> Themes { get; } = new[]
    {
        new ThemeInfo("Indigo", "Indigo", "Clean light theme with an indigo accent", "#111827", "#F5F6FA", "#4F46E5"),
        new ThemeInfo("Emerald", "Emerald", "Fresh light theme with a green accent", "#052E25", "#F4F7F6", "#059669"),
        new ThemeInfo("RoyalGold", "Royal Gold", "Warm light theme with a gold accent, made for jewelry shops", "#1C1917", "#FAF8F5", "#B7791F"),
        new ThemeInfo("Dark", "Dark", "Dark theme that is easy on the eyes in low light", "#0B0F19", "#0F172A", "#6366F1"),
    };

    public static ThemeInfo Current { get; private set; } = Themes[0];

    /// <summary>Applies the theme saved on this computer, or the default one.</summary>
    public static void ApplySaved()
    {
        var key = LocalSettings.Load().Theme;
        Apply(Themes.FirstOrDefault(t => t.Key == key) ?? Themes[0], save: false);
    }

    public static void Apply(ThemeInfo theme, bool save = true)
    {
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/Palettes/{theme.Key}.xaml", UriKind.Absolute)
        };
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        dictionaries[0] = palette;
        Current = theme;
        if (save) LocalSettings.Update(x => x.Theme = theme.Key);
    }
}
