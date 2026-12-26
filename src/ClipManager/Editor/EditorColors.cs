using System.Windows.Media;
using ClipManager.Core.Settings;
using ClipManager.Theme;

namespace ClipManager.Editor;

/// <summary>
/// Farben für alles, was der Editor selbst zeichnet (Zeitleiste, Spul-Leiste, Rahmen im Video). Tinte, Knochen und Signal
/// kommen aus dem Design und ändern sich mit der Akzentfarbe; Stellen in der Zeitleiste haben eigene, feste Farben,
/// damit man sie auseinanderhalten kann.
/// </summary>
internal static class EditorColors
{
    public const string Quieter = "#7DB8F0";
    public const string Louder = "#FFB050";
    public const string Plugin = "#4AD68A";
    public const string Slow = "#2DD4BF";
    public const string Fast = "#FF5C8A";
    public const string Gif = "#59C8FF";
    public const string Sibling = "#4DA3FF";
    public const string Sound = "#26B07A";

    /// <summary>Zeitraum fürs automatische Verfolgen (derselbe Ton wie EditorTrackBrush im XAML).</summary>
    public const string Track = "#FF9B6A";

    private static readonly Dictionary<(string, double), Brush> Brushes = new();
    private static readonly Dictionary<(string, double, double, bool), Pen> Pens = new();

    public static string Ink => SiteColors.Ink;

    public static string Bone => SiteColors.Bone;

    public static string Signal => App.Colors.Signal;

    public static Brush Brush(string color, double opacity = 1)
    {
        if (!Brushes.TryGetValue((color, opacity), out var brush))
        {
            brush = SiteTheme.Brush(color, opacity);
            Brushes[(color, opacity)] = brush;
        }

        return brush;
    }

    public static Pen Pen(string color, double width, double opacity = 1, bool dashed = false)
    {
        if (!Pens.TryGetValue((color, width, opacity, dashed), out var pen))
        {
            pen = new Pen(Brush(color, opacity), width);
            if (dashed)
            {
                pen.DashStyle = DashStyles.Dash;
            }

            pen.Freeze();
            Pens[(color, width, opacity, dashed)] = pen;
        }

        return pen;
    }
}
