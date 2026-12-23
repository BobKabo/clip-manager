using System.Text.Json.Serialization;

namespace ClipManager.Core.Discord;

/// <summary>Ein eingerichteter Discord-Channel, an den Clips gesendet werden können (Einstellungen).</summary>
public sealed class DiscordChannel
{
    /// <summary>Upload-Limits nach Boost-Level des Servers in MB (gelten für alle, egal ob mit Nitro).</summary>
    public const int NormalLimitMb = 20;
    public const int BoostLevel2LimitMb = 50;
    public const int BoostLevel3LimitMb = 100;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Name, den der Nutzer vergibt (Discord verrät ihn beim Webhook nicht), ohne #.</summary>
    public string Name { get; set; } = string.Empty;

    public string Server { get; set; } = string.Empty;

    public int LimitMb { get; set; } = NormalLimitMb;

    /// <summary>Webhook-Link, verschlüsselt (Windows-DPAPI, nur dieser Benutzer).</summary>
    public string? WebhookProtected { get; set; }

    /// <summary>Server-Nummer aus dem Webhook, für „In Discord öffnen“.</summary>
    public string? GuildId { get; set; }

    /// <summary>Forum: jede Nachricht braucht dort einen Titel (beim ersten Senden erkannt).</summary>
    public bool Forum { get; set; }

    /// <summary>Limit fürs Exportieren, auch bei kaputten Werten in der Datei brauchbar.</summary>
    [JsonIgnore]
    public int ExportLimitMb => LimitMb is >= 1 and <= 500 ? LimitMb : NormalLimitMb;

    /// <summary>Anzeige: "#clips".</summary>
    [JsonIgnore]
    public string Label => "#" + CleanName(Name);

    /// <summary>Eingegebener Name ohne führendes # und überflüssige Leerzeichen, leer = "clips".</summary>
    public static string CleanName(string? name)
    {
        var clean = (name ?? string.Empty).Trim().TrimStart('#').Trim();
        return clean.Length == 0 ? "clips" : clean;
    }
}
