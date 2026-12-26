using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClipManager.Core.Discord;

namespace ClipManager.Core.Streamable;

/// <summary>Anmeldung bei Streamable. <see cref="ToString"/> verrät das Passwort nicht.</summary>
public sealed record StreamableLogin(string User, string Password)
{
    public override string ToString() => $"Streamable-Login {User}";
}

public enum StreamableState
{
    /// <summary>Wird noch hochgeladen oder umgerechnet.</summary>
    Processing,
    Ready,
    Failed,
}

/// <summary>Hochladen hat nicht geklappt. <see cref="Exception.Message"/> ist für den Nutzer gedacht und enthält nie das Passwort.</summary>
public sealed class StreamableException(string message, bool badLogin = false) : Exception(message)
{
    /// <summary>E-Mail oder Passwort stimmen nicht.</summary>
    public bool BadLogin { get; } = badLogin;
}

/// <summary>
/// Lädt Clips zu Streamable hoch. Einen API-Key gibt es dort nicht, und die offizielle Schnittstelle kann nur lesen: Das Hochladen
/// läuft über die inoffizielle Adresse, die auch ShareX benutzt. Streamable kann sie jederzeit ändern oder abschalten.
/// </summary>
public sealed class StreamableClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    /// <summary>Gratis gehen 250 MB pro Clip. Etwas darunter, falls Streamable mit 1000 statt 1024 rechnet.</summary>
    public const int FreeLimitMb = 235;

    /// <summary>So lang darf ein Clip mit einem Gratis-Konto sein.</summary>
    public static readonly TimeSpan FreeMaxLength = TimeSpan.FromMinutes(10);

    private const string Api = "https://api.streamable.com/";
    private const string NoConnection = "Keine Verbindung zu Streamable. Prüf dein Internet und versuch es nochmal.";
    private const string Aborted = "Die Verbindung ist beim Hochladen abgebrochen. Schau auf streamable.com nach, ob der Clip schon da ist, bevor du es nochmal versuchst.";
    private const string Changed = "Streamable hat unerwartet geantwortet. Wahrscheinlich haben sie das Hochladen geändert, dann braucht Clippy ein Update.";

    private static readonly TimeSpan PollPause = TimeSpan.FromSeconds(3);
    private const int MaxPolls = 200; // rund 10 Minuten

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    /// <summary>
    /// Prüft die Anmeldung mit einer Anfrage ohne Datei: Streamable schaut zuerst aufs Passwort, hochgeladen wird nichts.
    /// Wirft nur, wenn die Anmeldung falsch ist oder Streamable nicht antwortet.
    /// </summary>
    public async Task CheckAsync(StreamableLogin login, CancellationToken ct = default)
    {
        var answer = await RequestAsync(() => Post(login, new MultipartFormDataContent { { new StringContent(string.Empty), "\"title\"" } }), NoConnection, ct)
            .ConfigureAwait(false);
        if (answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
            || (int)answer.Status >= 500)
        {
            throw Failure(answer);
        }
    }

    /// <summary>Lädt den Clip hoch und gibt seinen Link zurück. <paramref name="progress"/> läuft von 0 bis 1.</summary>
    public async Task<Uri> UploadAsync(StreamableLogin login, string filePath, string title, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var answer = await RequestAsync(
            () =>
            {
                var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
                var content = new UploadContent(file, progress);
                content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
                content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
                {
                    Name = "\"file\"",
                    FileName = "\"" + DiscordSender.SafeFileName(filePath) + "\"",
                };
                var form = new MultipartFormDataContent { { new StringContent(title, Encoding.UTF8), "\"title\"" } };
                form.Add(content);
                return Post(login, form);
            },
            Aborted,
            ct).ConfigureAwait(false);

        if (!answer.Ok)
        {
            throw Failure(answer);
        }

        using var json = ParseJson(answer.Text);
        if (json == null || Text(json.RootElement, "shortcode") is not { Length: > 0 and < 40 } code || !code.All(char.IsAsciiLetterOrDigit))
        {
            Log.Error("Streamable hat nach dem Hochladen keinen Link geschickt");
            throw new StreamableException(Changed);
        }

        progress?.Report(1);
        return new Uri("https://streamable.com/" + code);
    }

    /// <summary>Wartet, bis Streamable den Clip umgerechnet hat. „Processing“ = dauert ungewöhnlich lang oder war nicht abzufragen.</summary>
    public async Task<StreamableState> WaitAsync(Uri link, CancellationToken ct = default)
    {
        for (var poll = 0; poll < MaxPolls; poll++)
        {
            await _delay(PollPause, ct).ConfigureAwait(false);
            try
            {
                // Öffentliche Abfrage, dafür braucht es keine Anmeldung.
                var answer = await RequestAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + "videos" + link.AbsolutePath), NoConnection, ct)
                    .ConfigureAwait(false);
                using var json = answer.Ok ? ParseJson(answer.Text) : null;
                if (json != null && json.RootElement.TryGetProperty("status", out var status)
                    && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out var value))
                {
                    if (value >= 2)
                    {
                        return value == 2 ? StreamableState.Ready : StreamableState.Failed;
                    }
                }
            }
            catch (StreamableException)
            {
                // Kurz kein Internet: beim nächsten Mal nochmal
            }
        }

        return StreamableState.Processing;
    }

    private static HttpRequestMessage Post(StreamableLogin login, HttpContent content)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Api + "upload") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{login.User}:{login.Password}")));
        return request;
    }

    // Hier wird nie wiederholt: Der Clip könnte sonst doppelt landen.
    private async Task<Answer> RequestAsync(Func<HttpRequestMessage> create, string connectionLost, CancellationToken ct)
    {
        HttpRequestMessage created;
        try
        {
            created = create();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Datei für Streamable nicht lesbar ({ex.GetType().Name})");
            throw new StreamableException(ex is FileNotFoundException or DirectoryNotFoundException
                ? "Die fertige Datei ist nicht mehr da. Mach den Clip bitte nochmal."
                : "Die fertige Datei wird gerade von einem anderen Programm benutzt. Versuch es gleich nochmal.");
        }

        try
        {
            using var request = created;
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            return new Answer(response.StatusCode, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (HttpRequestException ex)
        {
            Log.Error($"Streamable nicht erreichbar ({ex.HttpRequestError})");
            throw new StreamableException(
                ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError
                    ? NoConnection : connectionLost);
        }
        catch (IOException ex)
        {
            Log.Error($"Hochladen zu Streamable abgebrochen ({ex.GetType().Name})");
            throw new StreamableException(connectionLost);
        }
    }

    private static StreamableException Failure(Answer answer)
    {
        Log.Error($"Streamable hat abgelehnt: HTTP {(int)answer.Status}");
        return answer.Status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new StreamableException("Streamable nimmt E-Mail oder Passwort nicht an.", badLogin: true),
            HttpStatusCode.RequestEntityTooLarge => new StreamableException("Der Clip ist für dein Streamable-Konto zu groß. Kürzer schneiden hilft."),
            HttpStatusCode.TooManyRequests => new StreamableException("Gerade zu viele Versuche bei Streamable. Warte ein paar Minuten."),
            >= HttpStatusCode.InternalServerError => new StreamableException("Streamable hat gerade Probleme. Versuch es später nochmal."),
            HttpStatusCode.BadRequest => new StreamableException("Streamable hat den Clip abgelehnt. Gratis gehen höchstens 250 MB und 10 Minuten."),
            _ => new StreamableException($"{Changed} (Fehler {(int)answer.Status})"),
        };
    }

    private static JsonDocument? ParseJson(string body)
    {
        try
        {
            var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object)
            {
                return json;
            }

            json.Dispose();
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed record Answer(HttpStatusCode Status, string Text)
    {
        public bool Ok => (int)Status is >= 200 and < 300;
    }
}
