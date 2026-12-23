using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace ClipManager.Core.Discord;

/// <summary>
/// Webhook-Link eines Discord-Channels, zerlegt. Wer ihn kennt, kann in den Channel schreiben:
/// nie ins Log oder in Fehlermeldungen damit (<see cref="ToString"/> lässt den geheimen Teil weg).
/// </summary>
public sealed partial class DiscordWebhook
{
    private const string Api = "https://discord.com/api/v10/webhooks/";

    private DiscordWebhook(string id, string token, string? threadId)
    {
        Id = id;
        Token = token;
        ThreadId = threadId;
    }

    public string Id { get; }

    internal string Token { get; }

    /// <summary>Thread im Channel, falls der Link auf einen zeigt (<c>?thread_id=…</c>).</summary>
    public string? ThreadId { get; }

    /// <summary>Der ganze Link zum (verschlüsselten) Speichern.</summary>
    public string Url => $"https://discord.com/api/webhooks/{Id}/{Token}" + (ThreadId == null ? string.Empty : $"?thread_id={ThreadId}");

    internal Uri InfoUri => new(Api + Id + "/" + Token);

    internal Uri SendUri => new(Api + Id + "/" + Token + "?wait=true" + (ThreadId == null ? string.Empty : "&thread_id=" + ThreadId));

    internal Uri MessageUri(string messageId, string? threadId) =>
        new(Api + Id + "/" + Token + "/messages/" + messageId + (threadId == null ? string.Empty : "?thread_id=" + threadId));

    /// <summary>Liest einen eingefügten Link. Nur echte Discord-Adressen, gesendet wird immer an discord.com.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out DiscordWebhook? webhook)
    {
        webhook = null;
        var match = LinkPattern().Match((text ?? string.Empty).Trim().Trim('<', '>', '"'));
        if (!match.Success)
        {
            return false;
        }

        var thread = ThreadPattern().Match(match.Groups["query"].Value);
        webhook = new DiscordWebhook(match.Groups["id"].Value, match.Groups["token"].Value, thread.Success ? thread.Groups[1].Value : null);
        return true;
    }

    public override string ToString() => $"Webhook {Id}";

    [GeneratedRegex(@"\Ahttps://(?:(?:ptb|canary)\.)?discord(?:app)?\.com/api/(?:v[0-9]{1,2}/)?webhooks/(?<id>[0-9]{15,22})/(?<token>[A-Za-z0-9_-]{20,200})/?(?<query>\?[^\s#]*)?\z", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    [GeneratedRegex("[?&]thread_id=([0-9]{15,22})(?:&|\\z)")]
    private static partial Regex ThreadPattern();
}
