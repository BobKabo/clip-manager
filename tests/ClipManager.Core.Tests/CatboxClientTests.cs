using System.Net;
using ClipManager.Core.Links;
using ClipManager.Core.Settings;

namespace ClipManager.Core.Tests;

public class CatboxClientTests
{
    [Theory]
    [InlineData(0, "https://catbox.moe/user/api.php", "https://files.catbox.moe/abc123.mp4")]
    [InlineData(1, "https://litterbox.catbox.moe/resources/internals/api.php", "https://litter.catbox.moe/abc123.mp4")]
    [InlineData(12, "https://litterbox.catbox.moe/resources/internals/api.php", "https://litter.catbox.moe/abc123.mp4")]
    [InlineData(24, "https://litterbox.catbox.moe/resources/internals/api.php", "https://litter.catbox.moe/abc123.mp4")]
    [InlineData(72, "https://litterbox.catbox.moe/resources/internals/api.php", "https://litter.catbox.moe/abc123.mp4")]
    public async Task Upload_SendsFile_ReturnsLink(int hours, string address, string answer)
    {
        var server = new FakeCatbox(HttpStatusCode.OK, answer + "\n");
        using var dir = new TempDir();
        var progress = new List<double>();
        var link = await new CatboxClient(new HttpClient(server)).UploadAsync(dir.File("Für Max.mp4", bytes: 200_000), hours, new Direct(progress.Add));

        Assert.Equal(answer, link.AbsoluteUri);
        Assert.Equal("POST " + address, server.Line);
        Assert.StartsWith("multipart/form-data; boundary=clippy-", server.ContentType);
        Assert.Contains("name=\"reqtype\"\r\n\r\nfileupload", server.Body);
        Assert.Contains("name=\"fileToUpload\"; filename=\"Fuer Max.mp4\"", server.Body);
        Assert.Equal(hours != 0, server.Body.Contains("name=\"time\""));
        Assert.True(hours == 0 || server.Body.Contains($"name=\"time\"\r\n\r\n{hours}h\r\n"));
        Assert.True(server.Body.Length > 200_000);
        Assert.Equal(progress.Order(), progress);
        Assert.Equal(1, progress[^1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.PreconditionFailed, "Invalid uploader", "VPN")]
    [InlineData(HttpStatusCode.PreconditionFailed, "No files given.", "412")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "", "zu groß")]
    [InlineData(HttpStatusCode.BadGateway, "<html>", "Probleme")]
    [InlineData(HttpStatusCode.OK, "<html>", "nicht angenommen")]
    [InlineData(HttpStatusCode.OK, "http://files.catbox.moe/a.mp4", "nicht angenommen")]
    [InlineData(HttpStatusCode.OK, "https://evil.example/a.mp4", "nicht angenommen")]
    [InlineData(HttpStatusCode.OK, "https://catbox.moe.evil.example/a.mp4", "nicht angenommen")]
    [InlineData(HttpStatusCode.OK, "https://files.catbox.moe@evil.example/a.mp4", "nicht angenommen")]
    [InlineData(HttpStatusCode.OK, "https://evil@files.catbox.moe/a.mp4", "nicht angenommen")]
    [InlineData(HttpStatusCode.OK, "https://files.catbox.moe:8443/a.mp4", "nicht angenommen")]
    [InlineData(HttpStatusCode.OK, "", "nicht angenommen")]
    [InlineData(HttpStatusCode.TooManyRequests, "", "Warte")]
    public async Task Upload_Refused_IsExplained(HttpStatusCode status, string body, string expected)
    {
        var server = new FakeCatbox(status, body);
        using var dir = new TempDir();
        var error = await Assert.ThrowsAsync<LinkUploadException>(
            () => new CatboxClient(new HttpClient(server)).UploadAsync(dir.File("a.mp4", bytes: 10), 72));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task Upload_MissingFile_SendsNothing()
    {
        var server = new FakeCatbox(HttpStatusCode.OK, "");
        await Assert.ThrowsAsync<LinkUploadException>(() => new CatboxClient(new HttpClient(server)).UploadAsync("/gibt/es/nicht.mp4", 72));
        Assert.Null(server.Line);
    }

    [Fact]
    public void Duration_UnknownValue_BecomesDefault()
    {
        Assert.Equal(72, LinkDuration.Normalize(48));
        Assert.All(LinkDuration.Choices, h => Assert.Equal(h, LinkDuration.Normalize(h)));
        Assert.Equal(LinkDuration.Choices.Count, LinkDuration.Choices.Select(LinkDuration.Label).Distinct().Count());
    }

    /// <summary>Kaputter Wert aus den Einstellungen darf nie „für immer“ heißen, denn löschen geht nicht.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(48)]
    [InlineData(int.MaxValue)]
    public async Task Upload_UnknownDuration_IsSentAs72Hours(int hours)
    {
        var server = new FakeCatbox(HttpStatusCode.OK, "https://litter.catbox.moe/a.mp4");
        using var dir = new TempDir();
        await new CatboxClient(new HttpClient(server)).UploadAsync(dir.File("a.mp4", bytes: 10), hours);
        Assert.StartsWith("POST https://litterbox.catbox.moe/", server.Line);
        Assert.Contains("name=\"time\"\r\n\r\n72h\r\n", server.Body);
    }

    [Fact]
    public async Task Upload_CancelledHalfway_Stops_AndFreesFile()
    {
        var server = new FakeCatbox(HttpStatusCode.OK, "https://litter.catbox.moe/a.mp4");
        using var dir = new TempDir();
        using var cts = new CancellationTokenSource();
        var file = dir.File("a.mp4", bytes: 1_000_000);
        var progress = new List<double>();
        var report = new Direct(f =>
        {
            progress.Add(f);
            cts.Cancel();
        });

        // Muss als Abbruch ankommen, nicht als Fehlermeldung: das Fenster zeigt dann „Abgebrochen.“
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new CatboxClient(new HttpClient(server)).UploadAsync(file, 72, report, cts.Token));
        Assert.InRange(Assert.Single(progress), 0.0001, 0.5);
        Assert.Empty(server.Body);
        using var free = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, "Keine Verbindung")]
    [InlineData(HttpRequestError.ConnectionError, "Keine Verbindung")]
    [InlineData(HttpRequestError.SecureConnectionError, "Keine Verbindung")]
    [InlineData(HttpRequestError.ResponseEnded, "abgebrochen")]
    [InlineData(null, "abgebrochen")]
    public async Task Upload_ConnectionError_IsExplained(HttpRequestError? reason, string expected)
    {
        var server = new FakeCatbox(HttpStatusCode.OK, "")
        {
            Error = reason is { } r ? new HttpRequestException(r, "technischer Text") : new IOException("technischer Text"),
        };
        using var dir = new TempDir();
        var progress = new List<double>();
        var error = await Assert.ThrowsAsync<LinkUploadException>(
            () => new CatboxClient(new HttpClient(server)).UploadAsync(dir.File("a.mp4", bytes: 10), 72, new Direct(progress.Add)));
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("technischer Text", error.Message);
        Assert.DoesNotContain(1, progress);
    }

    [Fact]
    public async Task Upload_LockedFile_IsExplained_AndSendsNothing()
    {
        var server = new FakeCatbox(HttpStatusCode.OK, "");
        using var dir = new TempDir();
        var file = dir.File("a.mp4", bytes: 10);
        using var locked = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var error = await Assert.ThrowsAsync<LinkUploadException>(() => new CatboxClient(new HttpClient(server)).UploadAsync(file, 72));
        Assert.Contains("anderen Programm", error.Message);
        Assert.Null(server.Line);
    }

    [Theory]
    [InlineData("Größe ñ 日本 😀; x.MP4", "Groesse n __ ___ x.mp4")]
    [InlineData("日本.mp4", "Clip.mp4")]
    public async Task Upload_SpecialCharactersInName_ArriveAsPlainName(string name, string expected)
    {
        var server = new FakeCatbox(HttpStatusCode.OK, "https://files.catbox.moe/a.mp4");
        using var dir = new TempDir();
        await new CatboxClient(new HttpClient(server)).UploadAsync(dir.File(name, bytes: 10), LinkDuration.Forever);
        Assert.Contains($"filename=\"{expected}\"\r\n", server.Body);
        Assert.DoesNotContain("filename*", server.Body);
    }

    [Theory]
    [InlineData(1, "1 Stunde online", "Nach 1 Stunde verschwindet er von selbst.")]
    [InlineData(12, "12 Stunden online", "Nach 12 Stunden verschwindet er von selbst.")]
    [InlineData(24, "1 Tag online", "Nach 1 Tag verschwindet er von selbst.")]
    [InlineData(72, "3 Tage online", "Nach 3 Tagen verschwindet er von selbst.")]
    [InlineData(0, "Bleibt online", "Er bleibt online, selbst löschen kannst du ihn nicht.")]
    public void Duration_Texts(int hours, string label, string explain)
    {
        Assert.Contains(hours, LinkDuration.Choices);
        Assert.Equal(label, LinkDuration.Label(hours));
        Assert.Equal(explain, LinkDuration.Explain(hours));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    public void Settings_KeepDuration(int hours)
    {
        using var dir = new TempDir();
        var store = new SettingsStore(Path.Combine(dir.Path, "settings.json"));
        store.Save(new AppSettings { LinkHours = hours, LinkExplained = true });
        var loaded = store.Load();
        Assert.Equal(hours, loaded.LinkHours);
        Assert.True(loaded.LinkExplained);
    }

    [Fact]
    public void Settings_FromOlderVersion_Get72Hours_AndTheHint()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(path, """{ "Version": 1, "DiscordName": "Max" }""");
        var loaded = new SettingsStore(path).Load();
        Assert.Equal("Max", loaded.DiscordName);
        Assert.Equal(72, loaded.LinkHours);
        Assert.False(loaded.LinkExplained);
    }

    private sealed class Direct(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private sealed class FakeCatbox(HttpStatusCode status, string answer) : HttpMessageHandler
    {
        public Exception? Error { get; init; }

        public string? Line { get; private set; }

        public string ContentType { get; private set; } = string.Empty;

        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Line = $"{request.Method} {request.RequestUri}";
            ContentType = request.Content!.Headers.NonValidated["Content-Type"].ToString();
            Body = await request.Content.ReadAsStringAsync(ct);
            if (Error != null)
            {
                throw Error;
            }

            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }
}
