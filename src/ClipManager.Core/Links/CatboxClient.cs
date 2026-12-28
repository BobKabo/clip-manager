using System.Net;
using System.Net.Http.Headers;
using ClipManager.Core.Discord;

namespace ClipManager.Core.Links;

/// <summary>Hochladen hat nicht geklappt. <see cref="Exception.Message"/> ist für den Nutzer gedacht.</summary>
public sealed class LinkUploadException(string message) : Exception(message);

/// <summary>
/// Lädt Clips ohne Konto und ohne Schlüssel zu Catbox hoch und gibt den Link zurück. Zum Behalten liegen sie bei catbox.moe,
/// auf Zeit beim Schwester-Dienst Litterbox. Löschen kann man sie ohne Konto nicht.
/// </summary>
public sealed class CatboxClient(HttpClient http)
{
    /// <summary>Catbox nimmt 200 MB. Etwas darunter, falls dort mit 1000 statt 1024 gerechnet wird.</summary>
    public const int LimitMb = 190;

    private const string Permanent = "https://catbox.moe/user/api.php";
    private const string Temporary = "https://litterbox.catbox.moe/resources/internals/api.php";

    private static string NoConnection => L.T("Keine Verbindung zu Catbox. Prüf dein Internet und versuch es nochmal.");
    private static string Aborted => L.T("Die Verbindung ist beim Hochladen abgebrochen. Versuch es nochmal.");

    /// <summary><paramref name="progress"/> läuft von 0 bis 1.</summary>
    /// <param name="hours">Eine Stufe aus <see cref="LinkDuration.Choices"/>.</param>
    public async Task<Uri> UploadAsync(string filePath, int hours, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        HttpRequestMessage created;
        try
        {
            created = Create(filePath, LinkDuration.Normalize(hours), progress);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Datei zum Hochladen nicht lesbar ({ex.GetType().Name})");
            throw new LinkUploadException(ex is FileNotFoundException or DirectoryNotFoundException
                ? L.T("Die fertige Datei ist nicht mehr da. Mach den Clip bitte nochmal.")
                : L.T("Die fertige Datei wird gerade von einem anderen Programm benutzt. Versuch es gleich nochmal."));
        }

        HttpStatusCode status;
        string body;
        try
        {
            using var request = created;
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            status = response.StatusCode;
            body = (await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
        }
        catch (HttpRequestException ex)
        {
            Log.Error($"Catbox nicht erreichbar ({ex.HttpRequestError})");
            throw new LinkUploadException(
                ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError
                    ? NoConnection : Aborted);
        }
        catch (IOException ex)
        {
            Log.Error($"Hochladen zu Catbox abgebrochen ({ex.GetType().Name})");
            throw new LinkUploadException(Aborted);
        }

        // Die Antwort ist nur der Link als Text. Alles andere nie in die Zwischenablage legen.
        if (status == HttpStatusCode.OK && Uri.TryCreate(body, UriKind.Absolute, out var link)
            && link.Scheme == Uri.UriSchemeHttps && link.IsDefaultPort && link.UserInfo.Length == 0 && link.Host.EndsWith(".catbox.moe", StringComparison.Ordinal))
        {
            progress?.Report(1);
            return link;
        }

        Log.Error($"Catbox hat abgelehnt: HTTP {(int)status}, {(body.Length > 100 ? body[..100] : body).ReplaceLineEndings(" ")}");
        throw new LinkUploadException(status switch
        {
            // So antwortet Catbox gesperrten Anschlüssen (Rechenzentren, VPNs)
            _ when body.Contains("Invalid uploader", StringComparison.OrdinalIgnoreCase) =>
                L.T("Catbox nimmt von deinem Internet-Anschluss gerade nichts an. Falls ein VPN an ist, schalte es aus und versuch es nochmal."),
            HttpStatusCode.RequestEntityTooLarge => L.T("Der Clip ist für Catbox zu groß. Kürzer schneiden hilft."),
            HttpStatusCode.TooManyRequests => L.T("Gerade zu viel hochgeladen. Warte ein paar Minuten."),
            >= HttpStatusCode.InternalServerError => L.T("Catbox hat gerade Probleme. Versuch es später nochmal."),
            _ => L.F($"Catbox hat den Clip nicht angenommen (Fehler {(int)status})."),
        });
    }

    private static HttpRequestMessage Create(string filePath, int hours, IProgress<double>? progress)
    {
        var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
        var content = new UploadContent(file, progress);
        content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = "\"fileToUpload\"",
            FileName = "\"" + DiscordSender.SafeFileName(filePath) + "\"",
        };

        // Wie beim Senden an Discord: manche Server mögen die Anführungszeichen um die Grenze nicht.
        var boundary = "clippy-" + Guid.NewGuid().ToString("N");
        var form = new MultipartFormDataContent(boundary);
        form.Headers.Remove("Content-Type");
        form.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + boundary);
        form.Add(new StringContent("fileupload"), "\"reqtype\"");
        if (hours != LinkDuration.Forever)
        {
            form.Add(new StringContent($"{hours}h"), "\"time\"");
        }

        form.Add(content);
        return new HttpRequestMessage(HttpMethod.Post, hours == LinkDuration.Forever ? Permanent : Temporary) { Content = form };
    }
}
