using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipManager.Core.Settings;

/// <summary>Alles, was zum Aussehen gehört: Akzentfarbe, Farbverlauf und <see cref="LookSettings"/>.</summary>
public sealed class Design
{
    /// <summary>Wie <see cref="AppSettings.AccentColor"/>.</summary>
    public string Accent { get; set; } = AccentColors.Auto;

    public ThemeSettings Theme { get; set; } = new();

    public LookSettings Look { get; set; } = new();

    public static Design Of(AppSettings settings) =>
        new Design { Accent = settings.AccentColor, Theme = settings.Theme, Look = settings.Look }.Clean();

    public void ApplyTo(AppSettings settings)
    {
        var clean = Clean();
        settings.AccentColor = clean.Accent;
        settings.Theme = clean.Theme;
        settings.Look = clean.Look;
    }

    /// <summary>Unabhängige Kopie, in der nur Gültiges steht.</summary>
    public Design Clean()
    {
        var accent = Accent?.Trim();
        var theme = Theme ?? new();
        return new Design
        {
            Accent = AppSettings.IsHexColor(accent) ? accent!.ToUpperInvariant()
                : string.Equals(accent, AccentColors.Windows, StringComparison.OrdinalIgnoreCase) ? AccentColors.Windows
                : AccentColors.Auto,
            Theme = new ThemeSettings
            {
                Enabled = theme.Enabled,
                Colors = theme.ValidColors().ToList(),
                Angle = double.IsFinite(theme.Angle) ? theme.Angle : 0,
                Strength = theme.ValidStrength(),
            },
            Look = (Look ?? new()).Clean(),
        };
    }
}

/// <summary>Fertiges Design zum Anklicken.</summary>
public sealed record DesignPreset(string Name, string Accent, LookSettings Look)
{
    public static readonly IReadOnlyList<DesignPreset> All = new DesignPreset[]
    {
        new("eyt", AccentColors.Auto, new()),
        new(L.T("Papier"), "#AF3B0B", new() { Background = "#F4EFE6", Text = "#1F1B16", Font = "JetBrains Mono", Corners = 0.5, Grid = GridMode.Still }),
        new(L.T("Mitternacht"), "#7DA2FF", new() { Background = "#0B1020", Text = "#E6EAF5", Font = "Segoe UI", Corners = 1.5 }),
        new("Terminal", "#33FF66", new() { Background = "#000000", Text = "#C9F7D3", Font = "JetBrains Mono", Corners = 0, Lights = false }),
        new(L.T("Kirsche"), "#FF5FB0", new() { Background = "#1A0E16", Text = "#F6E4EE", Font = "Segoe UI", Corners = 2, FilledIcons = true }),
        new(L.T("Ruhig"), "#E8E8F0", new() { Background = "#17181B", Text = "#E8E8EA", Font = "Segoe UI", Grid = GridMode.Off, Lights = false }),
        new(L.T("Hell"), "#1D5FD1", new() { Background = "#FFFFFF", Text = "#15181E", Font = "Segoe UI", Grid = GridMode.Off, Lights = false }),
    };

    /// <summary>Eigenes Aussehen, das kein fertiges Design ist: vor dem Ersetzen nachfragen, sonst ist es weg.</summary>
    public static bool IsOwn(AppSettings settings) => !All.Any(p => p.IsActive(settings));

    /// <summary>Setzt das Design. Eigenes Logo und einzeln getauschte Icons bleiben, ein Farbverlauf geht aus.</summary>
    public void ApplyTo(AppSettings settings)
    {
        var look = Look.Clean();
        look.Logo = settings.Look.ValidLogo();
        look.Icons = settings.Look.ValidIcons().ToDictionary(e => e.Key, e => e.Value);
        settings.Look = look;
        settings.AccentColor = Accent;
        settings.Theme.Enabled = false;
    }

    /// <summary>Ist genau dieses Design eingestellt?</summary>
    public bool IsActive(AppSettings settings)
    {
        var probe = new AppSettings { Look = settings.Look, Theme = new() };
        ApplyTo(probe);
        return !settings.Theme.Enabled && probe.Look.Signature == settings.Look.Signature
            && string.Equals(settings.AccentColor?.Trim(), Accent, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Design als eine Datei zum Weitergeben (.clippydesign): ZIP mit design.json und den eigenen Bildern.
/// Sie kann von Fremden kommen, deshalb feste Grenzen, und nichts daraus wird als Pfad benutzt.
/// </summary>
public static class DesignFile
{
    public const string Extension = ".clippydesign";

    private const string JsonName = "design.json";
    private const string ImageFolder = "bilder/";
    private const int MaxJsonBytes = 1024 * 1024;

    /// <summary>Alle Bilder zusammen, entpackt.</summary>
    private const long MaxImageBytes = 60L * 1024 * 1024;

    /// <summary>Alle Bilder zusammen in Pixeln: ein paar KB können entpackt mehrere GB groß sein.</summary>
    private const long MaxPixels = 160_000_000;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static void Write(Stream target, Design design, DesignImages images)
    {
        var clean = design.Clean();
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        using (var json = zip.CreateEntry(JsonName).Open())
        {
            JsonSerializer.Serialize(json, clean, Options);
        }

        foreach (var name in clean.Look.Images())
        {
            if (images.Find(name) is { } path)
            {
                zip.CreateEntryFromFile(path, ImageFolder + name);
            }
        }
    }

    /// <summary>
    /// Design lesen und seine Bilder in <paramref name="images"/> ablegen.
    /// Wirft <see cref="InvalidDataException"/>, wenn es keine Design-Datei ist.
    /// </summary>
    /// <param name="measure">Anzahl der Pixel aus dem Kopf des Bilds, ohne es zu entpacken; null = nicht lesbar oder zu groß.</param>
    /// <param name="isReadable">Prüft, ob sich ein Bild wirklich öffnen lässt.</param>
    public static Design Read(Stream source, DesignImages images, Func<byte[], long?>? measure = null, Func<byte[], bool>? isReadable = null)
    {
        using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        var json = ReadEntry(zip.GetEntry(JsonName), MaxJsonBytes) ?? throw new InvalidDataException("design.json fehlt oder ist zu groß");
        Design design;
        try
        {
            design = (JsonSerializer.Deserialize<Design>(json, Options) ?? throw new InvalidDataException("design.json ist leer")).Clean();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("design.json ist kaputt", ex);
        }

        var left = MaxImageBytes;
        var pixelsLeft = MaxPixels;
        var found = new HashSet<string>();
        foreach (var name in design.Look.Images())
        {
            var content = ReadEntry(zip.GetEntry(ImageFolder + name), (int)Math.Min(DesignImages.MaxBytes, left));
            // Der Name muss zum Inhalt passen, sonst zeigt das Design später ein anderes Bild als gedacht
            if (content == null || DesignImages.ExtensionOf(content) is not { } extension || DesignImages.NameOf(content, extension) != name)
            {
                continue;
            }

            var pixels = measure == null ? 0 : measure(content);
            if (pixels is not { } count || count > pixelsLeft)
            {
                continue;
            }

            pixelsLeft -= count;
            if (isReadable?.Invoke(content) != false && images.Add(content) == name)
            {
                left -= content.Length;
                found.Add(name);
            }
        }

        // Fehlt ein Bild, gilt dort der Standard
        var look = design.Look;
        look.Logo = look.Logo is { } logo && found.Contains(logo) ? logo : null;
        look.Icons = look.Icons.Where(e => !DesignImages.IsName(e.Value) || found.Contains(e.Value)).ToDictionary(e => e.Key, e => e.Value);
        return design;
    }

    /// <summary>Liest höchstens <paramref name="max"/> Bytes; der Größe im ZIP ist nicht zu trauen.</summary>
    private static byte[]? ReadEntry(ZipArchiveEntry? entry, int max)
    {
        if (entry == null)
        {
            return null;
        }

        using var stream = entry.Open();
        using var result = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            if (result.Length + read > max)
            {
                return null;
            }

            result.Write(buffer, 0, read);
        }

        return result.ToArray();
    }
}
