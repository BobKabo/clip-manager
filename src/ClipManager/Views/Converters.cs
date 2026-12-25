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
