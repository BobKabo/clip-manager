using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ClipManager.Views;

/// <summary>Text in Großbuchstaben, für Überschriften aus dem Code (z.B. Titel von Dialogen).</summary>
public sealed class UpperText : IValueConverter
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value?.ToString()?.Replace("ß", "ss").ToUpper(German) ?? string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}
