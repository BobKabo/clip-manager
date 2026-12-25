using System.Globalization;

namespace ClipManager.Core.Settings;

/// <summary>
/// Farben von eyt.to. Alles leitet sich wie auf der Webseite aus einer einzigen Farbe ab, dem Signal
/// (Standard Lime): Flächen, Kanten und Linien sind das Signal, unterschiedlich stark mit der Tinte gemischt.
/// </summary>
public sealed record SiteColors
{
    public const string DefaultSignal = "#C8FF00";
    public const string Ink = "#0E110F";
    public const string Bone = "#ECE8DE";
    public const string Muted = "#ABA99E";

    /// <summary>Noch leiser als <see cref="Muted"/> (auf der Webseite die kleinen Zahlen am Zifferblatt).</summary>
    public const string Faint = "#8B8982";

    /// <summary>Für Löschen und Warnungen. Die Webseite kennt kein Rot, deshalb eins, das zur Knochenfarbe passt.</summary>
    public const string Danger = "#FF5A4F";

    /// <summary>So viel Kontrast zur Tinte braucht das Signal mindestens (wie auf der Webseite).</summary>
    private const double MinContrast = 5;

    private SiteColors(string signal) => Signal = signal;

    public string Signal { get; }

    /// <summary>Vertiefte Flächen (Eingabefelder, leere Vorschaubilder).</summary>
    public string Well => Mix(Ink, Signal, 0.10);

    /// <summary>Fläche von Knöpfen und Karten.</summary>
    public string Face => Mix(Ink, Signal, 0.11);

    public string FaceHover => Mix(Ink, Signal, 0.24);

    /// <summary>Feine Trennlinien.</summary>
    public string Line => Mix(Ink, Signal, 0.21);

    /// <summary>Rand und dicke Unterkante von Knöpfen und Karten.</summary>
    public string Side => Mix(Ink, Signal, 0.34);

    /// <summary>Unterkante von Knöpfen in Signalfarbe.</summary>
    public string Shade => Mix("#000000", Signal, 0.42);

    public string SolidHover => Mix("#FFFFFF", Signal, 0.78);

    /// <summary>Palette zu einer Farbe. Zu dunkle Farben werden so lange heller, bis man sie auf der Tinte lesen kann.</summary>
    public static SiteColors From(string? signal) =>
        new(Readable(AppSettings.IsHexColor(signal) ? signal! : DefaultSignal));

    /// <summary>Mischt <paramref name="amount"/> (0–1) von <paramref name="color"/> in <paramref name="ground"/>, wie color-mix(in srgb).</summary>
    public static string Mix(string ground, string color, double amount)
    {
        var (a, b) = (Parse(ground), Parse(color));
        return Hex(a.Zip(b, (x, y) => x + ((y - x) * amount)));
    }

    private static string Readable(string hex)
    {
        // Erst Richtung volle Leuchtkraft (Farbton bleibt), dann Richtung Weiß.
        var parts = Parse(hex);
        var max = parts.Max();
        var full = max > 0 ? Hex(parts.Select(p => p * 255 / max)) : "#FFFFFF";
        for (var i = 0; i <= 20; i++)
        {
            var color = Mix(hex, full, i / 20.0);
            if (Contrast(color) >= MinContrast)
            {
                return color;
            }
        }

        for (var i = 1; i <= 20; i++)
        {
            var color = Mix(full, "#FFFFFF", i / 20.0);
            if (Contrast(color) >= MinContrast)
            {
                return color;
            }
        }

        return "#FFFFFF";
    }

    /// <summary>Kontrast zur Tinte nach WCAG (1–21).</summary>
    public static double Contrast(string hex) => (AccentColors.Luminance(hex) + 0.05) / (AccentColors.Luminance(Ink) + 0.05);

    private static double[] Parse(string hex) => new[] { 1, 3, 5 }
        .Select(i => (double)int.Parse(hex.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))
        .ToArray();

    private static string Hex(IEnumerable<double> parts) =>
        "#" + string.Concat(parts.Select(p => ((int)Math.Round(p, MidpointRounding.AwayFromZero)).ToString("X2", CultureInfo.InvariantCulture)));
}
