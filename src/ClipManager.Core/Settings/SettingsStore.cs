using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClipManager.Core.Settings;

/// <summary>Liest und schreibt <see cref="AppSettings"/> als JSON-Datei.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>
    /// Sicherung vor dem Wechsel auf eine ältere Version. Ältere Versionen kennen neue Einstellungen nicht
    /// und lassen sie beim Speichern weg; die nächste neuere Version holt sie hieraus zurück.
    /// </summary>
    public string VersionChangeBackupPath =>
        Path.Combine(Path.GetDirectoryName(FilePath) ?? string.Empty, "settings.vor-versionswechsel.json");

    /// <summary>
    /// Liegt eine Sicherung älterer Einstellungen da? Dann dürfen Dateien, die nur noch sie nennt (z.B. eigene Design-Bilder),
    /// nicht aufgeräumt werden.
    /// </summary>
    public bool HasBackup => File.Exists(BrokenBackupPath) || File.Exists(VersionChangeBackupPath);

    /// <summary>Kopie einer kaputten Einstellungsdatei, bevor mit Standardwerten weitergemacht wird.</summary>
    private string BrokenBackupPath => FilePath + ".bak";

    /// <summary>Vor dem Installieren einer älteren Version aufrufen (siehe <see cref="VersionChangeBackupPath"/>).</summary>
    public void BackupForVersionChange()
    {
        if (!File.Exists(FilePath))
        {
            return;
        }

        var current = File.ReadAllText(FilePath);
        // Schon eine Sicherung da (zweimal hintereinander zurück): was dort noch fehlt, bleibt erhalten
        var backup = File.Exists(VersionChangeBackupPath)
            ? FillMissing(current, File.ReadAllText(VersionChangeBackupPath))
            : current;
        File.WriteAllText(VersionChangeBackupPath, backup);
    }

    /// <summary>
    /// Ergänzt in <paramref name="json"/> alle Einträge, die nur in <paramref name="backupJson"/> stehen
    /// (auch in Unterobjekten). Vorhandene Werte bleiben, wie sie sind. Kaputtes JSON → unverändert.
    /// </summary>
    public static string FillMissing(string json, string backupJson)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject target || JsonNode.Parse(backupJson) is not JsonObject source)
            {
                return json;
            }

            Merge(target, source);
            return target.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return json;
        }

        static void Merge(JsonObject target, JsonObject source)
        {
            foreach (var (key, value) in source)
            {
                var existing = target.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
                if (existing.Key == null)
                {
                    target[key] = value?.DeepClone();
                }
                else if (existing.Value is JsonObject inner && value is JsonObject innerSource)
                {
                    Merge(inner, innerSource);
                }
            }
        }
    }

    /// <summary>Kennt diese Version alle Einstellungen aus der Sicherung (dann wird sie nicht mehr gebraucht)?</summary>
    public static bool KnowsAll(AppSettings settings, string backupJson)
    {
        try
        {
            if (JsonNode.Parse(backupJson) is not JsonObject backup)
            {
                return true;
            }

            var known = JsonSerializer.SerializeToNode(settings, JsonOptions) as JsonObject;
            return backup.All(p => known?.Any(k => string.Equals(k.Key, p.Key, StringComparison.OrdinalIgnoreCase)) == true);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    /// <summary>
    /// Lädt die Einstellungen. Fehlt die Datei, gibt es Standardwerte. Ist sie kaputt,
    /// wird sie als .bak gesichert und ebenfalls mit Standardwerten weitergemacht.
    /// </summary>
    /// <summary>
    /// Stellt alte Einstellungen um. Version 0 → 1: Das Limit ohne Nitro war anfangs 10 MB,
    /// Discord erlaubt aber 20 MB. Wer noch den alten Standard hat, bekommt 20; eigene Werte bleiben.
    /// </summary>
    public static void Migrate(AppSettings settings, string json)
    {
        var hadVersion = json.Contains("\"Version\"", StringComparison.OrdinalIgnoreCase);
        if (!hadVersion)
        {
            settings.Version = 0;
        }

        if (settings.Version < 1)
        {
            if (settings.TierLimitsMb.TryGetValue(DiscordTier.Free, out var free) && free == 10)
            {
                settings.TierLimitsMb[DiscordTier.Free] = 20;
            }

            settings.Version = 1;
        }

        if (settings.Version < 2)
        {
            // Die Einstellungen merkten sich „Spur 1 an“ schon beim Ändern einer Farbe. Bei Clips mit Einzelspuren
            // lief der Mix dann zusätzlich, der Ton war doppelt. Ohne den Eintrag gilt wieder die normale Regel.
            if (settings.TrackEnabledByDefault is { Count: 1 } enabled && enabled.TryGetValue(0, out var mix) && mix)
            {
                enabled.Clear();
            }

            settings.Version = 2;
        }

        if (settings.Version < 3)
        {
            // Vorher gab es Clippy nur auf Deutsch: Wer es schon hat, behält das, egal wie Windows eingestellt ist.
            settings.Language ??= L.German;
            settings.Version = 3;
        }
    }

    /// <summary>
    /// Nur die Sprache lesen. Sie muss feststehen, bevor <see cref="Load"/> Listen mit Texten anlegt (z.B. Farb-Vorlagen).
    /// </summary>
    public string? ReadLanguage()
    {
        try
        {
            if (!File.Exists(FilePath) || JsonNode.Parse(File.ReadAllText(FilePath)) is not JsonObject json)
            {
                return null;
            }

            var settings = new AppSettings
            {
                Language = json[nameof(AppSettings.Language)]?.GetValue<string>(),
                Version = json[nameof(AppSettings.Version)]?.GetValue<int>() ?? 0,
            };
            Migrate(settings, json.ToJsonString());
            return settings.Language;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return null; // Load meldet das und nimmt Standardwerte
        }
    }

    public AppSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            string? backup = null;
            if (File.Exists(VersionChangeBackupPath))
            {
                // Zurück von einer älteren Version: deren fehlende Einstellungen wiederholen
                backup = File.ReadAllText(VersionChangeBackupPath);
                json = FillMissing(json, backup);
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.ClipFolders ??= new();
            settings.TierLimitsMb ??= AppSettings.DefaultLimits();
            settings.TrackNames ??= new();
            settings.Snapshots ??= new();
            Migrate(settings, json);
            if (backup != null && KnowsAll(settings, backup))
            {
                Save(settings);
                File.Delete(VersionChangeBackupPath);
            }

            return settings;
        }
        catch (JsonException)
        {
            File.Copy(FilePath, BrokenBackupPath, overwrite: true);
            return new AppSettings();
        }
    }

    /// <summary>Speichert atomar: erst in eine temporäre Datei, dann umbenennen.</summary>
    public void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
