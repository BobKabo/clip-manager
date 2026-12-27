using System.Globalization;

namespace ClipManager.Core.Settings;

/// <summary>
/// Farben von eyt.to. Alles leitet sich wie auf der Webseite aus einer einzigen Farbe ab, dem Signal
/// (Standard Lime): Flächen, Kanten und Linien sind das Signal, unterschiedlich stark mit der Tinte gemischt.
/// Tinte (Hintergrund) und Knochenfarbe (Schrift) lassen sich in den Einstellungen ändern, auch hell mit dunkler Schrift.
/// </summary>
public sealed record SiteColors
{
    public const string DefaultSignal = "#C8FF00";
    public const string DefaultInk = "#0E110F";
    public const string DefaultBone = "#ECE8DE";
    public const string DefaultMuted = "#ABA99E";
    public const string DefaultFaint = "#8B8982";
    public const string DefaultDanger = "#FF5A4F";

    /// <summary>So viel Kontrast zum Hintergrund brauchen Signal und Warnfarbe mindestens (wie auf der Webseite).</summary>
    private const double MinContrast = 5;

    /// <summary>Schrift braucht mehr, weil die leiseren Töne daraus gemischt werden.</summary>
    private const double MinTextContrast = 7;

    private SiteColors(string signal, string ink, string bone)
    {
        Ink = ink;
        Bone = Readable(bone, ink, MinTextContrast);
        Signal = Readable(signal, ink, MinContrast);
        Danger = Readable(DefaultDanger, ink, MinContrast);
        var isDefault = ink == DefaultInk && Bone == DefaultBone;
        Muted = isDefault ? DefaultMuted : Mix(ink, Bone, 0.74);
        Faint = isDefault ? DefaultFaint : Mix(ink, Bone, 0.6);
    }

    public string Signal { get; }

    /// <summary>Hintergrund.</summary>
    public string Ink { get; }

    /// <summary>Schrift.</summary>
    public string Bone { get; }

    /// <summary>Leisere Schrift.</summary>
    public string Muted { get; }

    /// <summary>Noch leiser als <see cref="Muted"/> (auf der Webseite die kleinen Zahlen am Zifferblatt).</summary>
    public string Faint { get; }

    /// <summary>Für Löschen und Warnungen. Die Webseite kennt kein Rot, deshalb eins, das zur Knochenfarbe passt.</summary>
    public string Danger { get; }

    /// <summary>Heller Hintergrund mit dunkler Schrift?</summary>
    public bool IsLight => Contrast("#000000", Ink) > Contrast("#FFFFFF", Ink);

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

    /// <summary>
    /// Palette zu einer Farbe, wahlweise mit eigenem Hintergrund und eigener Schriftfarbe (null oder ungültig = Standard).
    /// Farben, die man auf dem Hintergrund nicht lesen kann, werden so lange heller (auf hellem Grund dunkler), bis es geht.
    /// </summary>
    public static SiteColors From(string? signal, string? background = null, string? text = null)
    {
        var ink = Valid(background, DefaultInk);
        // Ohne eigene Schriftfarbe passt sich die Schrift dem Hintergrund an, auf hellem Grund ist das die Tinte
        var light = Contrast("#000000", ink) > Contrast("#FFFFFF", ink);
        return new(Valid(signal, DefaultSignal), ink, Valid(text, light ? DefaultInk : DefaultBone));
    }

    private static string Valid(string? hex, string fallback) => AppSettings.IsHexColor(hex) ? hex!.ToUpperInvariant() : fallback;

    /// <summary>Mischt <paramref name="amount"/> (0–1) von <paramref name="color"/> in <paramref name="ground"/>, wie color-mix(in srgb).</summary>
    public static string Mix(string ground, string color, double amount)
    {
        var (a, b) = (Parse(ground), Parse(color));
        return Hex(a.Zip(b, (x, y) => x + ((y - x) * amount)));
    }

    private static string Readable(string hex, string ground, double minContrast)
    {
        // Zu dem Ende hin, das auf diesem Grund überhaupt lesbar werden kann. Heller geht es erst Richtung
        // volle Leuchtkraft (Farbton bleibt), dann Richtung Weiß; dunkler bleibt der Farbton von selbst.
        var end = Contrast("#000000", ground) > Contrast("#FFFFFF", ground) ? "#000000" : "#FFFFFF";
        var parts = Parse(hex);
        var max = parts.Max();
        var full = end == "#000000" ? hex : max > 0 ? Hex(parts.Select(p => p * 255 / max)) : end;
        foreach (var (from, to) in new[] { (hex, full), (full, end) })
        {
            for (var i = 0; i <= 20; i++)
            {
                var color = Mix(from, to, i / 20.0);
                if (Contrast(color, ground) >= minContrast)
                {
                    return color;
                }
            }
        }

        return end;
    }

    /// <summary>Kontrast nach WCAG (1–21), ohne Angabe zur Standard-Tinte.</summary>
    public static double Contrast(string hex, string ground = DefaultInk)
    {
        var (a, b) = (AccentColors.Luminance(hex) + 0.05, AccentColors.Luminance(ground) + 0.05);
        return Math.Max(a, b) / Math.Min(a, b);
    }

    private static double[] Parse(string hex) => new[] { 1, 3, 5 }
        .Select(i => (double)int.Parse(hex.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))
        .ToArray();

    private static string Hex(IEnumerable<double> parts) =>
        "#" + string.Concat(parts.Select(p => ((int)Math.Round(p, MidpointRounding.AwayFromZero)).ToString("X2", CultureInfo.InvariantCulture)));
}
