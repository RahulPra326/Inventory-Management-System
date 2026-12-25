using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Inventory.App.Helpers;

namespace Inventory.App.Controls;

/// <summary>
/// The square that stands for a shop: its logo when it has one, otherwise its initials on the accent
/// colour, otherwise (no shop yet) a store icon. Set Width/Height and CornerRadius where it is used.
/// </summary>
public class ShopBadge : Border
{
    public static readonly DependencyProperty ShopNameProperty = DependencyProperty.Register(
        nameof(ShopName), typeof(string), typeof(ShopBadge), new PropertyMetadata(null, (d, _) => ((ShopBadge)d).Refresh()));
    public static readonly DependencyProperty LogoProperty = DependencyProperty.Register(
        nameof(Logo), typeof(byte[]), typeof(ShopBadge), new PropertyMetadata(null, (d, _) => ((ShopBadge)d).Refresh()));

    public string? ShopName { get => (string?)GetValue(ShopNameProperty); set => SetValue(ShopNameProperty, value); }
    public byte[]? Logo { get => (byte[]?)GetValue(LogoProperty); set => SetValue(LogoProperty, value); }

    private readonly TextBlock _text = new()
    {
        FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    public ShopBadge()
    {
        ClipToBounds = true;
        var grid = new Grid();
        grid.Children.Add(_text);
        Child = grid;
        _text.SetResourceReference(TextBlock.ForegroundProperty, "OnPrimaryBrush");
        SizeChanged += (_, _) => Refresh();
        Refresh();
    }

    private void Refresh()
    {
        var side = double.IsNaN(Width) ? 40 : Width;
        var logo = LogoImage.ToImage(Logo);
        if (logo != null)
        {
            // The picture fills the whole badge and is cut to its rounded corners (a Border clips its own background).
            _text.Visibility = Visibility.Collapsed;
            Padding = new Thickness(0);
            Background = new ImageBrush(logo) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
            return;
        }
        _text.Visibility = Visibility.Visible;
        Padding = new Thickness(0);
        SetResourceReference(BackgroundProperty, "PrimaryBrush");
        var initials = LogoImage.Initials(ShopName);
        if (initials.Length > 0)
        {
            _text.Text = initials;
            _text.FontFamily = new FontFamily("Segoe UI");
            _text.FontSize = Math.Round(side * 0.38);
        }
        else
        {
            _text.Text = "\uE719"; // Store icon
            _text.FontFamily = (FontFamily)FindResource("IconFont");
            _text.FontSize = Math.Round(side * 0.42);
        }
    }
}
