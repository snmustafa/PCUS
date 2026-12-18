using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Pcus.Core;

namespace Pcus.Converters;

/// <summary>Converts a status level to a color. Each level's color can be set in XAML.</summary>
public sealed class LevelToBrushConverter : IValueConverter
{
    public Brush? Good { get; set; }
    public Brush? Warning { get; set; }
    public Brush? Critical { get; set; }
    public Brush? Unknown { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var level = value is Level l ? l : Level.Unknown;
        return level switch
        {
            Level.Good => Good ?? Find("Brush.Ok"),
            Level.Warning => Warning ?? Find("Brush.Warn"),
            Level.Critical => Critical ?? Find("Brush.Hot"),
            _ => Unknown ?? Find("Brush.TextMuted"),
        };
    }

    private static Brush Find(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Converts a status level to a color value (for HardwareCard.Accent).</summary>
public sealed class LevelToColorConverter : IValueConverter
{
    public Color Good { get; set; } = Colors.LimeGreen;
    public Color Warning { get; set; } = Colors.Orange;
    public Color Critical { get; set; } = Colors.Red;
    public Color Unknown { get; set; } = Colors.LimeGreen;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => (value is Level l ? l : Level.Unknown) switch
        {
            Level.Good => Good,
            Level.Warning => Warning,
            Level.Critical => Critical,
            _ => Unknown,
        };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>bool → Visibility. Inverted with ConverterParameter="Invert".</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is true;
        if (parameter as string == "Invert") b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Empty text or null → Collapsed.</summary>
public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s ? (string.IsNullOrWhiteSpace(s) ? Visibility.Collapsed : Visibility.Visible)
         : value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Converts a brush's color to a new brush with the given opacity. ConverterParameter: opacity from 0 to 1.</summary>
public sealed class BrushOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double opacity = double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var o) ? o : 0.15;
        var color = value is SolidColorBrush b ? b.Color : value is Color c ? c : Colors.White;
        var brush = new SolidColorBrush(Color.FromArgb((byte)(opacity * 255), color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
