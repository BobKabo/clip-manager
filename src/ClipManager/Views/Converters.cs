using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace ClipManager.Views;

/// <summary>Stern im Signal für Favoriten, sonst ganz leise.</summary>
public sealed class FavoriteBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Application.Current.TryFindResource(value is true ? "SiteSignalBrush" : "SiteFaintBrush") ?? Brushes.White;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}

/// <summary>Text in Großbuchstaben, für Überschriften aus dem Code (z.B. Titel von Dialogen).</summary>
public sealed class UpperText : IValueConverter
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value?.ToString()?.Replace("ß", "ss").ToUpper(German) ?? string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}
