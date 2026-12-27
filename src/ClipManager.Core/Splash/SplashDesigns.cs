using ClipManager.Core.Settings;

namespace ClipManager.Core.Splash;

/// <summary>Ein Startbildschirm zur Auswahl. <paramref name="Colors"/> = Farben, solange man keine eigenen gewählt hat (oben nach unten).</summary>
public sealed record SplashDesign(string Id, string Name, string Hint, IReadOnlyList<string> Colors);

/// <summary>Eine fertige Farbmischung zum Anklicken.</summary>
public sealed record SplashPreset(string Name, IReadOnlyList<string> Colors);

/// <summary>Alle Startbildschirme (Auswahl von Kev, 23.12.2026, dazu der im Design von eyt.to).</summary>
public static class SplashDesigns
{
    public const string Eyt = "eyt";
    public const string Build = "baukasten";
    public const string Neon = "neon";
    public const string Fill = "tank";
    public const string Sticker = "sticker";
    public const string Line = "strich";
    public const string Card = "karte";

    /// <summary>Statt einer Kennung: bei jedem Start ein anderer.</summary>
    public const string Random = "zufall";

    public const string Default = Eyt;

    private static readonly string[] Lime = { "#EAFF99", SiteColors.DefaultSignal, "#7FA300" };

    public static readonly IReadOnlyList<SplashDesign> All = new SplashDesign[]
    {
        new(Eyt, "eyt.to", L.T("Der Name lädt Streifen für Streifen, dahinter das Zeichen-Raster der Webseite."), new[] { SiteColors.DefaultSignal }),
        new(Build, L.T("Baukasten"), L.T("Das Logo fliegt in Einzelteilen rein und rastet Stück für Stück ein."), Lime),
        new(Neon, L.T("Neonschild"), L.T("Leuchtröhren gehen flackernd an, eine nach der anderen."), Lime),
        new(Fill, L.T("Vollgetankt"), L.T("Das Logo ist aus Glas und füllt sich beim Laden mit leuchtender Flüssigkeit."), Lime),
        new(Sticker, L.T("Holo-Sticker"), L.T("Ein Glitzer-Sticker wird direkt auf den Bildschirm geklebt."), Lime),
        new(Line, L.T("Ein Strich"), L.T("Eine einzige leuchtende Linie zeichnet das Logo."), Lime),
        new(Card, L.T("Karte"), L.T("Der bisherige Startbildschirm mit Logo und Ladebalken."), Lime),
    };

    public static readonly IReadOnlyList<SplashPreset> Presets = new SplashPreset[]
    {
        new("eyt.to", new[] { SiteColors.DefaultSignal }),
        new("Lime", Lime),
        new(L.T("Lila"), new[] { "#8B6CFF", "#C564CB", "#FF5C9A" }),
        new(L.T("Ozean"), new[] { "#7CF5D9", "#19B8E0", "#2456E8" }),
        new("Lava", new[] { "#FFD23F", "#FF7A18", "#D7263D" }),
        new(L.T("Gift"), new[] { "#D9FF4A", "#4CD964", "#0B8F6A" }),
        new(L.T("Eis"), new[] { "#FFFFFF", "#A9E4FF", "#5B9DFF" }),
        new(L.T("Regenbogen"), new[] { "#FF4D5E", "#FF9F1C", "#FFE14D", "#3DDC84", "#3DA5FF", "#A06CFF" }),
    };

    /// <summary>Design zur Kennung; unbekannt oder leer = Standard.</summary>
    public static SplashDesign Find(string? id) =>
        All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All.First(d => d.Id == Default);

    /// <summary>Welcher bei diesem Start gezeigt wird. „Zufällig“ nimmt nie zweimal hintereinander denselben.</summary>
    public static SplashDesign Pick(SplashSettings settings, Random random)
    {
        if (!settings.IsRandom)
        {
            return Find(settings.Design);
        }

        var choices = All.Where(d => d.Id != settings.LastRandom).ToList();
        return choices[random.Next(choices.Count)];
    }

    /// <summary>
    /// Farbe an der Stelle <paramref name="position"/> (0 = oben/erste, 1 = unten/letzte) des Verlaufs aus <paramref name="colors"/>.
    /// </summary>
    public static string ColorAt(IReadOnlyList<string> colors, double position)
    {
        if (colors.Count == 1)
        {
            return colors[0];
        }

        var x = Math.Clamp(position, 0, 1) * (colors.Count - 1);
        var i = Math.Min((int)x, colors.Count - 2);
        return Mix(colors[i], colors[i + 1], x - i);
    }

    /// <summary>Mischt zwei Farben "#RRGGBB" (0 = erste, 1 = zweite).</summary>
    public static string Mix(string from, string to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        int Channel(string hex, int at) => Convert.ToInt32(hex.Substring(at, 2), 16);
        int Blend(int at) => (int)Math.Round(Channel(from, at) + ((Channel(to, at) - Channel(from, at)) * amount));
        return $"#{Blend(1):X2}{Blend(3):X2}{Blend(5):X2}";
    }
}
