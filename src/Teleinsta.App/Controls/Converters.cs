using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Teleinsta.App.Controls;

/// <summary>Picks a brush by number, so each person keeps one avatar color.</summary>
[ContentProperty(nameof(Brushes))]
public sealed class IndexedBrushConverter : IValueConverter
{
    public List<Brush> Brushes { get; } = [];

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int index && Brushes.Count > 0 ? Brushes[index % Brushes.Count] : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True if both values are the same, for example this voice message and the one being played.</summary>
public sealed class SameConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) => values[0] is not null && Equals(values[0], values[1]);

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True from a certain size on, so a theme can arrange things differently in a wide window.</summary>
public sealed class AtLeastConverter : IValueConverter
{
    public double Limit { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is double size && size >= Limit;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>An icon file holds several sizes. Takes the smallest one that is large enough, so it stays sharp.</summary>
public sealed class IconConverter : IValueConverter
{
    public int Width { get; set; } = 64;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var frames = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
            return frames.Where(f => f.PixelWidth >= Width).MinBy(f => f.PixelWidth) ?? frames.MaxBy(f => f.PixelWidth);
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException)
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The logo of a network by its id, or null for one that is not known here.</summary>
public sealed class NetworkLogoConverter : IValueConverter
{
    private readonly ResourceDictionary _logos = new() { Source = new Uri("/Teleinsta.App;component/NetworkLogos.xaml", UriKind.Relative) };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is string id ? _logos[id] : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class LocalImageConverter : IValueConverter
{
    public int DecodeWidth { get; set; } = 640;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = DecodeWidth;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException)
        {
            // Not a readable picture: the theme shows the file name instead.
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
