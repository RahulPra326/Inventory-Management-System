using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Inventory.App.Helpers;

/// <summary>Turns a picture file into the small PNG kept as a shop's logo, and back into something WPF can show.</summary>
public static class LogoImage
{
    public const int MaxSide = 256;
    public const string FileFilter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif";

    /// <summary>Reads a picture and shrinks it so neither side is over 256 px. Throws InvalidOperationException for a file that is not a picture.</summary>
    public static byte[] FromFile(string path)
    {
        if (new FileInfo(path).Length > 20 * 1024 * 1024)
            throw new InvalidOperationException("That picture is too large. Choose one under 20 MB.");
        BitmapSource source;
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            source = decoder.Frames[0];
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException)
        {
            throw new InvalidOperationException("That file is not a picture the app can read. Use a PNG or JPG file.");
        }
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale < 1.0) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    public static ImageSource? ToImage(byte[]? png)
    {
        if (png is not { Length: > 0 }) return null;
        try
        {
            var image = new BitmapImage();
            using var stream = new MemoryStream(png);
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException)
        {
            return null; // A damaged logo just shows the initials.
        }
    }

    /// <summary>Up to two letters from the shop's name, such as "SJ" for "Shree Jewellers".</summary>
    public static string Initials(string? name)
    {
        var words = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetterOrDigit(w[0])).ToArray();
        return words.Length switch
        {
            0 => "",
            1 => words[0][..Math.Min(2, words[0].Length)].ToUpperInvariant(),
            _ => string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]))
        };
    }
}
