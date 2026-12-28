using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipManager.Core.Settings;

/// <summary>Was das Raster aus kleinen Zeichen im Hintergrund macht.</summary>
public enum GridMode
{
    Moving,
    Still,
    Off,
}

/// <summary>
/// Selbst angepasstes Aussehen. Leer = Standard, ohne Änderung sieht Clippy also aus wie immer.
/// Alles kann aus einer fremden Design-Datei oder von Hand geänderten Einstellungen kommen, deshalb nur über die
/// Valid…-Methoden benutzen.
/// </summary>
public sealed class LookSettings
{
    public const double MaxCorners = 2;
    public const int MaxFontLength = 100;
    public const int MaxIcons = 300;

    /// <summary>Hintergrund als "#RRGGBB", null = Tinte von eyt.to.</summary>
    public string? Background { get; set; }

    /// <summary>Schriftfarbe als "#RRGGBB", null = passend zum Hintergrund.</summary>
    public string? Text { get; set; }

    /// <summary>Name der Schriftart, null = Nozzle.</summary>
    public string? Font { get; set; }

    /// <summary>Rundung der Ecken: 0 = eckig, 1 = Standard, 2 = sehr rund.</summary>
    public double Corners { get; set; } = 1;

    public GridMode Grid { get; set; } = GridMode.Moving;

    /// <summary>Weiche Lichtflecken im Hintergrund.</summary>
    public bool Lights { get; set; } = true;

    /// <summary>Alle Icons gefüllt statt umrandet.</summary>
    public bool FilledIcons { get; set; }

    /// <summary>
    /// Getauschte Icons: Name des Symbols ohne Größe ("Delete") → Name eines anderen Symbols oder Dateiname eines
    /// eigenen Bilds (<see cref="DesignImages"/>).
    /// </summary>
    public Dictionary<string, string> Icons { get => _icons; set => _icons = value ?? new(); }

    private Dictionary<string, string> _icons = new();

    /// <summary>Dateiname des eigenen Logos, null = Logo von eyt.</summary>
    public string? Logo { get; set; }

    public double ValidCorners() => double.IsFinite(Corners) ? Math.Clamp(Corners, 0, MaxCorners) : 1;

    public GridMode ValidGrid() => Enum.IsDefined(Grid) ? Grid : GridMode.Moving;

    /// <summary>
    /// Schriftname, wie er an Windows geht. Zeichen, die dort eine Datei oder Adresse meinen, sind nicht erlaubt:
    /// "\\server\#Name" in einer fremden Design-Datei würde sonst eine Verbindung dorthin aufbauen.
    /// </summary>
    public string? ValidFont() =>
        Font?.Trim() is { Length: > 0 and <= MaxFontLength } font && !font.Any(c => char.IsControl(c) || "/\\#:,".Contains(c)) ? font : null;

    public string? ValidLogo() => DesignImages.IsName(Logo) ? Logo : null;

    /// <summary>Getauschte Icons ohne ungültige Einträge.</summary>
    public IReadOnlyDictionary<string, string> ValidIcons() => Icons
        .Where(e => IsSymbolName(e.Key) && (IsSymbolName(e.Value) || DesignImages.IsName(e.Value)))
        .Take(MaxIcons)
        .ToDictionary(e => e.Key, e => e.Value);

    /// <summary>Alle eigenen Bilder, die dieses Aussehen braucht.</summary>
    public IReadOnlyList<string> Images() =>
        ValidIcons().Values.Append(ValidLogo()).Where(DesignImages.IsName).Select(n => n!).Distinct().ToList();

    /// <summary>Gleicher Text = gleiches Aussehen (dann muss nichts neu gesetzt werden).</summary>
    [JsonIgnore]
    public string Signature => JsonSerializer.Serialize(Clean());

    /// <summary>Kopie, in der nur Gültiges steht.</summary>
    public LookSettings Clean() => new()
    {
        Background = AppSettings.IsHexColor(Background) ? Background!.ToUpperInvariant() : null,
        Text = AppSettings.IsHexColor(Text) ? Text!.ToUpperInvariant() : null,
        Font = ValidFont(),
        Corners = ValidCorners(),
        Grid = ValidGrid(),
        Lights = Lights,
        FilledIcons = FilledIcons,
        Icons = ValidIcons().ToDictionary(e => e.Key, e => e.Value),
        Logo = ValidLogo(),
    };

    /// <summary>Name eines Symbols: nur Buchstaben und Ziffern, vorne ein Buchstabe.</summary>
    public static bool IsSymbolName(string? name) =>
        name is { Length: > 0 and <= 80 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    /// <summary>"Delete24" → "Delete", "Speaker220" → "Speaker2": in jeder Größe dasselbe Symbol.</summary>
    public static string BaseName(string symbol) =>
        Sizes.FirstOrDefault(s => symbol.EndsWith(s, StringComparison.Ordinal)) is { } size ? symbol[..^size.Length] : symbol;

    /// <summary>Größen, in denen es die Symbole gibt; die übliche zuerst.</summary>
    public static readonly IReadOnlyList<string> Sizes = new[] { "24", "20", "16", "28", "32", "48", "12", "10" };
}
