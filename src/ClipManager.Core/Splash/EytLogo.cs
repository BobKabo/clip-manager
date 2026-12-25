using System.Globalization;

namespace ClipManager.Core.Splash;

/// <summary>
/// Logo von eyt.to (Pixel-Acht mit Punkt, wie dessen favicon.svg) als einzelne Teile, damit man es zusammensetzen,
/// füllen und nachzeichnen kann. Feld 800 × 800, ein Pixel des Logos = 50. Die Texte versteht WPF direkt (Geometry.Parse).
/// Dieselbe Form steht als <c>SiteLogoShape</c> in <c>Theme/SiteStyles.xaml</c> und in <c>installer/bilder-erzeugen.py</c>.
/// </summary>
public static class EytLogo
{
    public const double Size = 800;
    public const double Center = 400;

    /// <summary>Oberer und unterer Rand der Acht, für Farbverläufe und Füllstände.</summary>
    public const double Top = 50;
    public const double Bottom = 750;

    private const int Pixel = 50;

    /// <summary>Ein Teil des Logos: Mitte und Form.</summary>
    public sealed record Part(double X, double Y, string Data);

    /// <summary>Die sieben Striche der Acht von oben nach unten, danach der Punkt.</summary>
    public static readonly IReadOnlyList<Part> Parts = new[]
    {
        Box(4, 1, 4, 2),
        Box(2, 3, 2, 4),
        Box(8, 3, 2, 4),
        Box(4, 7, 4, 2),
        Box(2, 9, 2, 4),
        Box(8, 9, 2, 4),
        Box(4, 13, 4, 2),
        Box(12, 13, 3, 2),
    };

    /// <summary>Platz des Punkts in <see cref="Parts"/>.</summary>
    public const int Dot = 7;

    /// <summary>Die beiden Löcher der Acht.</summary>
    public static readonly IReadOnlyList<Part> Holes = new[] { Box(4, 3, 4, 4), Box(4, 9, 4, 4) };

    /// <summary>Die dunkle Kachel hinter der Acht, oben rechts angeschnitten.</summary>
    public static readonly Part Tile = new(Center, Center, "M0.0 0.0L650.0 0.0L800.0 150.0L800.0 800.0L0.0 800.0Z");

    /// <summary>Außenlinie der Acht ohne Punkt (geschlossen, erster Punkt nicht wiederholt).</summary>
    public static readonly IReadOnlyList<(double X, double Y)> Outline = new (double, double)[]
    {
        (200, 50), (400, 50), (400, 150), (500, 150), (500, 350), (400, 350), (400, 450), (500, 450), (500, 650), (400, 650),
        (400, 750), (200, 750), (200, 650), (100, 650), (100, 450), (200, 450), (200, 350), (100, 350), (100, 150), (200, 150),
    };

    private static Part Box(int x, int y, int width, int height)
    {
        var (left, top, right, bottom) = (x * Pixel, y * Pixel, (x + width) * Pixel, (y + height) * Pixel);
        return new Part(
            (left + right) / 2.0,
            (top + bottom) / 2.0,
            string.Create(CultureInfo.InvariantCulture, $"M{left}.0 {top}.0L{right}.0 {top}.0L{right}.0 {bottom}.0L{left}.0 {bottom}.0Z"));
    }
}
