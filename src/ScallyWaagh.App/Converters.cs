using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace ScallyWaagh.App;

public sealed class InverseBoolVisConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class NullVisConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value is null || (value is string s && s.Length == 0) || (value is System.Collections.ICollection col && col.Count == 0) ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) => string.Equals(value?.ToString(), p?.ToString(), StringComparison.Ordinal);
    public object ConvertBack(object value, Type t, object? p, CultureInfo c)
    {
        if (value is not true || p is null) return Binding.DoNothing;
        var s = p.ToString()!;
        if (t == typeof(int)) return int.Parse(s, CultureInfo.InvariantCulture);
        if (t.IsEnum) return Enum.Parse(t, s);
        return s;
    }
}

/// <summary>Loads cover art from disk without locking the file; missing art returns null (the view shows initials).</summary>
public sealed class ImagePathConverter : IValueConverter
{
    static readonly Dictionary<string, BitmapImage?> Cache = [];

    public object? Convert(object? value, Type t, object p, CultureInfo c)
    {
        if (value is not string path || !File.Exists(path)) return null;
        if (Cache.TryGetValue(path, out var img)) return img;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 360;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            Cache[path] = bmp;
            return bmp;
        }
        catch { Cache[path] = null; return null; }
    }

    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
