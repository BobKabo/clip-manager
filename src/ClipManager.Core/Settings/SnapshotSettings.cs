using System.Text.Json.Serialization;
using ClipManager.Core.Export;

namespace ClipManager.Core.Settings;

/// <summary>
/// Zuletzt gewählte Einstellungen für GIFs und Standbilder. Als Texte und Zahlen gespeichert (keine Aufzählungen),
/// damit ältere Versionen die Einstellungen-Datei trotzdem lesen können.
/// </summary>
public sealed class SnapshotSettings
{
    public const string Gif = "gif";

    public const string WebP = "webp";

    public const string Png = "png";

    public const string Jpg = "jpg";

    /// <summary>"gif" oder "webp".</summary>
    public string GifFormat { get; set; } = Gif;

    /// <summary>Breite in Pixeln, 0 = Original.</summary>
    public int GifWidth { get; set; } = 480;

    public double GifFps { get; set; } = 15;

    /// <summary>Automatisch so klein rechnen, dass es unters Discord-Limit passt.</summary>
    public bool GifFitDiscord { get; set; } = true;

    /// <summary>Hin und zurück (Bumerang).</summary>
    public bool GifBoomerang { get; set; }

    /// <summary>"png" oder "jpg" für „Bild speichern“ (Kopieren ist immer PNG).</summary>
    public string StillFormat { get; set; } = Png;

    [JsonIgnore]
    public AnimationFormat Format => string.Equals(GifFormat, WebP, StringComparison.OrdinalIgnoreCase) ? AnimationFormat.WebP : AnimationFormat.Gif;

    /// <summary>Die Einstellungen als <see cref="GifOptions"/>, unsinnige Werte auf den Standard zurück.</summary>
    public GifOptions ToOptions() => new(
        GifWidth is >= 0 and <= 8192 ? GifWidth : 480,
        GifFps is > 0 and <= GifPlanner.MaxFps ? GifFps : 15,
        Format,
        GifBoomerang);

    /// <summary>Endung für gespeicherte Standbilder (".png" oder ".jpg").</summary>
    [JsonIgnore]
    public string StillExtension => string.Equals(StillFormat, Jpg, StringComparison.OrdinalIgnoreCase) ? ".jpg" : ".png";

    /// <summary>Endung fürs GIF (".gif" oder ".webp").</summary>
    [JsonIgnore]
    public string GifExtension => Format == AnimationFormat.WebP ? ".webp" : ".gif";
}
