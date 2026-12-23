using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ClipManager.Core.Discord;
using ClipManager.Core.Settings;

namespace ClipManager.Core.Tests;

public class DiscordSenderTests
{
    private const string Token = "geheim_AbCdEfGhIjKlMnOpQrStUvWxYz-0123456789";
    private const string Link = "https://discord.com/api/webhooks/123456789012345678/" + Token;
    private const string Sent = """{ "id": "555", "channel_id": "777" }""";

    [Theory]
    [InlineData(Link)]
    [InlineData("  " + Link + "/ \n")]
    [InlineData("https://canary.discord.com/api/v10/webhooks/123456789012345678/" + Token)]
    [InlineData("https://discordapp.com/api/webhooks/123456789012345678/" + Token)]
    public void Parse_AcceptsRealLinks(string text)
    {
        Assert.True(DiscordWebhook.TryParse(text, out var webhook));
        Assert.Equal(Link, webhook.Url);
        Assert.DoesNotContain(Token, webhook.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://discord.com/channels/123456789012345678/123456789012345678")]
    [InlineData("http://discord.com/api/webhooks/123456789012345678/" + Token)]
    [InlineData("https://discord.com.evil.example/api/webhooks/123456789012345678/" + Token)]
    [InlineData("https://evil.example/discord.com/api/webhooks/123456789012345678/" + Token)]
    [InlineData("https://discord.com/api/webhooks/123456789012345678/" + Token + "/../../x")]
    public void Parse_RejectsEverythingElse(string? text) => Assert.False(DiscordWebhook.TryParse(text, out _));

    [Fact]
    public void Parse_KeepsThread()
    {
        Assert.True(DiscordWebhook.TryParse(Link + "?thread_id=999999999999999999", out var webhook));
        Assert.Equal("999999999999999999", webhook.ThreadId);
        Assert.EndsWith("?thread_id=999999999999999999", webhook.Url);
    }

    [Fact]
    public async Task Send_UploadsFileAndText_ReportsProgress()
    {
        var server = new FakeDiscord((HttpStatusCode.OK, Sent));
        var progress = new ProgressList();
        var result = await server.SendAsync("schau dir das an @everyone", progress: progress);

        Assert.Equal(new DiscordMessage("555", "777", false), result.Message);
        Assert.False(result.Forum);
        Assert.Equal("https://discord.com/channels/42/777/555", result.Message.Link("42"));
        var request = Assert.Single(server.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Contains("wait=true", request.Uri);
        Assert.StartsWith("multipart/form-data; boundary=clippy-", request.ContentType);
        Assert.Contains("name=\"payload_json\"", request.Body);
        Assert.Contains("name=\"files[0]\"; filename=\"Fuer Max 2026.mp4\"", request.Body);
        Assert.DoesNotContain("filename*", request.Body);
        Assert.Contains("schau dir das an @everyone", request.Body);
        Assert.Contains("\"allowed_mentions\":{\"parse\":[]}", request.Body);
        Assert.DoesNotContain("thread_name", request.Body);
        Assert.Contains(FakeDiscord.FileContent, request.Body);
        Assert.Equal(1, progress.Values[^1]);
        Assert.Equal(progress.Values.Order(), progress.Values);
        Assert.True(progress.Values.Count > 3);
    }

    [Fact]
    public async Task Send_CutsTooLongText_WithoutSplittingEmoji()
    {
        var server = new FakeDiscord((HttpStatusCode.OK, Sent));
        await server.SendAsync(new string('a', DiscordSender.MaxTextLength - 1) + "😀 Ende");
        var body = server.Requests[0].Body;
        Assert.Contains(new string('a', DiscordSender.MaxTextLength - 1) + "\"", body);
        Assert.DoesNotContain("Ende", body);
    }

    [Fact]
    public async Task Send_WaitsOnRateLimit_ThenTriesAgain()
    {
        var server = new FakeDiscord((HttpStatusCode.TooManyRequests, """{ "retry_after": 1.5 }"""), (HttpStatusCode.OK, Sent));
        await server.SendAsync(null);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(1.7, Assert.Single(server.Waits).TotalSeconds, 3);
        Assert.Contains(FakeDiscord.FileContent, server.Requests[1].Body);
    }

    [Theory]
    [InlineData("""{ "retry_after": 3600 }""", 1)]
    [InlineData("""{ "retry_after": 1 }""", 4)]
    public async Task Send_GivesUpOnLongOrEndlessRateLimit(string body, int requests)
    {
        var server = new FakeDiscord((HttpStatusCode.TooManyRequests, body));
        var error = await Assert.ThrowsAsync<DiscordException>(() => server.SendAsync(null));
        Assert.Contains("Warte kurz", error.Message);
        Assert.Equal(requests, server.Requests.Count);
    }

    [Fact]
    public async Task Send_ForumChannel_GetsTitle()
    {
        var server = new FakeDiscord((HttpStatusCode.BadRequest, """{ "code": 220001 }"""), (HttpStatusCode.OK, Sent), (HttpStatusCode.NoContent, ""));
        var result = await server.SendAsync(null);
        Assert.True(result.Forum);
        Assert.Contains("\"thread_name\":\"Mein Clip\"", server.Requests[1].Body);

        await server.Sender.DeleteAsync(server.Webhook, result.Message);
        Assert.Equal("DELETE", server.Requests[2].Method);
        Assert.EndsWith("/messages/555?thread_id=777", server.Requests[2].Uri);
    }

    [Fact]
    public async Task Send_ForumBecameNormalChannel_WorksAgain()
    {
        var server = new FakeDiscord((HttpStatusCode.BadRequest, """{ "code": 220003 }"""), (HttpStatusCode.OK, Sent));
        Assert.False((await server.SendAsync(null, forum: true)).Forum);
        Assert.DoesNotContain("thread_name", server.Requests[1].Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "", "zu groß")]
    [InlineData(HttpStatusCode.BadRequest, """{ "code": 40005 }""", "zu groß")]
    [InlineData(HttpStatusCode.NotFound, """{ "code": 10015 }""", "neuen an")]
    [InlineData(HttpStatusCode.NotFound, """{ "code": 10003 }""", "Thread oder Channel gibt es nicht mehr")]
    [InlineData(HttpStatusCode.Unauthorized, """{ "code": 50027 }""", "neuen an")]
    [InlineData(HttpStatusCode.BadGateway, "<html>", "Probleme")]
    [InlineData(HttpStatusCode.BadRequest, """{ "code": 50035 }""", "400/50035")]
    [InlineData(HttpStatusCode.BadRequest, """{ "code": 50035, "errors": { "username": { "_errors": [] } } }""", "Absender-Namen")]
    [InlineData(HttpStatusCode.OK, "[]", "Schau kurz im Channel")]
    public async Task Send_ExplainsErrors_WithoutLeakingTheLink(HttpStatusCode status, string body, string expected)
    {
        var server = new FakeDiscord((status, body));
        var error = await Assert.ThrowsAsync<DiscordException>(() => server.SendAsync(null));
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain(Token, error.ToString());
        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData(null, "Clippy")]
    [InlineData("  ", "Clippy")]
    [InlineData("  Kev \n der  Große ", "Kev der Große")]
    public void SenderName_IsTidiedUp(string? name, string expected) => Assert.Equal(expected, DiscordSender.SenderName(name, "Clippy"));

    [Fact]
    public void SenderName_IsCutWithoutBreakingEmoji()
    {
        var name = DiscordSender.SenderName(new string('a', 79) + "😀", "Clippy");
        Assert.Equal(new string('a', 79), name);
    }

    [Theory]
    [InlineData("Kev", true)]
    [InlineData("Everyone hier", true)]
    [InlineData("Mein DISCORD", false)]
    [InlineData("clyde2", false)]
    [InlineData("Everyone", false)]
    [InlineData("here", false)]
    public async Task Send_ForbiddenName_IsRefusedBeforeUploading(string name, bool allowed)
    {
        Assert.Equal(allowed, DiscordSender.IsNameAllowed(name));
        if (!allowed)
        {
            var server = new FakeDiscord();
            var error = await Assert.ThrowsAsync<DiscordException>(() => server.Sender.SendAsync(server.Webhook, new DiscordPost("egal.mp4", null, "x", Username: name)));
            Assert.Contains("Absender-Namen", error.Message);
            Assert.Empty(server.Requests);
        }
    }

    [Theory]
    [InlineData(HttpRequestError.ResponseEnded, "Schau kurz im Channel")]
    [InlineData(HttpRequestError.NameResolutionError, "Keine Verbindung")]
    public async Task Send_ConnectionLost_IsNotRepeated(HttpRequestError reason, string expected)
    {
        var server = new FakeDiscord { Error = new HttpRequestException(reason) };
        var error = await Assert.ThrowsAsync<DiscordException>(() => server.SendAsync(null));
        Assert.Contains(expected, error.Message);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Send_MissingFile_IsExplained()
    {
        var server = new FakeDiscord((HttpStatusCode.OK, Sent));
        var post = new DiscordPost(Path.Combine(Path.GetTempPath(), "gibt-es-nicht-" + Guid.NewGuid() + ".mp4"), null, "x");
        var error = await Assert.ThrowsAsync<DiscordException>(() => server.Sender.SendAsync(server.Webhook, post));
        Assert.Contains("nicht mehr da", error.Message);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Send_CanBeCancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var server = new FakeDiscord((HttpStatusCode.OK, Sent));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server.SendAsync(null, ct: cts.Token));
    }

    [Fact]
    public async Task Thread_IsUsedForSendingAndDeleting_AndNeverGetsATitle()
    {
        const string thread = "999999999999999999";
        var server = new FakeDiscord(
            (HttpStatusCode.OK, $$"""{ "id": "555", "channel_id": "{{thread}}" }"""),
            (HttpStatusCode.NoContent, ""));
        Assert.True(DiscordWebhook.TryParse(Link + "?thread_id=" + thread, out var webhook));
        using var dir = new TempDir();
        var file = dir.File("clip.mp4", bytes: 10);

        // Forum ist gemerkt, der Link zeigt aber schon auf einen Beitrag: dann keinen neuen anlegen.
        var result = await server.Sender.SendAsync(webhook, new DiscordPost(file, "hi", "Titel", Forum: true));
        Assert.EndsWith("?wait=true&thread_id=" + thread, server.Requests[0].Uri);
        Assert.DoesNotContain("thread_name", server.Requests[0].Body);
        Assert.Equal(new DiscordMessage("555", thread, true), result.Message);

        await server.Sender.DeleteAsync(webhook, result.Message);
        Assert.EndsWith("/messages/555?thread_id=" + thread, server.Requests[1].Uri);
    }

    [Fact]
    public async Task Delete_ExplainsErrors()
    {
        var server = new FakeDiscord((HttpStatusCode.NotFound, """{ "code": 10015 }"""));
        var error = await Assert.ThrowsAsync<DiscordException>(
            () => server.Sender.DeleteAsync(server.Webhook, new DiscordMessage("555", "777", false)));
        Assert.Contains("neuen an", error.Message);
    }

    [Fact]
    public async Task Upload_OverRealConnection_ArrivesUnchanged()
    {
        using var server = new LocalDiscord();
        using var dir = new TempDir();
        var bytes = new byte[3_000_000];
        new Random(1).NextBytes(bytes);
        var file = Path.Combine(dir.Path, "Größe Übung.mp4");
        await File.WriteAllBytesAsync(file, bytes);
        var progress = new ProgressList();

        var serving = server.AcceptAsync(LocalDiscord.AnswerAsync(HttpStatusCode.OK, Sent));
        var result = await server.Sender.SendAsync(
            server.Webhook, new DiscordPost(file, "Grüße 😀 \"zitiert\"", "x", Username: "Clippy"), progress).WaitAsync(LocalDiscord.Limit);
        var request = await serving.WaitAsync(LocalDiscord.Limit);

        Assert.Equal("555", result.Message.Id);
        Assert.StartsWith("POST /api/v10/webhooks/123456789012345678/" + Token + "?wait=true HTTP/1.1", request.Head);
        Assert.DoesNotContain("Transfer-Encoding", request.Head, StringComparison.OrdinalIgnoreCase);
        Assert.True(request.Body.AsSpan().IndexOf(bytes) > 0, "Datei kam nicht unverändert an");

        var text = Encoding.UTF8.GetString(request.Body, 0, request.Body.AsSpan().IndexOf(bytes));
        Assert.Contains("filename=\"Groesse Uebung.mp4\"", text);
        var start = text.IndexOf('{');
        using var payload = JsonDocument.Parse(text[start..(text.IndexOf("\r\n--", start, StringComparison.Ordinal))]);
        Assert.Equal("Grüße 😀 \"zitiert\"", payload.RootElement.GetProperty("content").GetString());
        Assert.Equal("Clippy", payload.RootElement.GetProperty("username").GetString());

        Assert.Equal(1, progress.Values[^1]);
        AssertFree(file);
    }

    [Fact]
    public async Task Upload_EmptyGif_Works()
    {
        using var server = new LocalDiscord();
        using var dir = new TempDir();
        var file = dir.File("leer.GIF", bytes: 0);
        var serving = server.AcceptAsync(LocalDiscord.AnswerAsync(HttpStatusCode.OK, Sent));
        await server.Sender.SendAsync(server.Webhook, new DiscordPost(file, null, "x")).WaitAsync(LocalDiscord.Limit);
        var body = Encoding.UTF8.GetString((await serving.WaitAsync(LocalDiscord.Limit)).Body);
        Assert.Contains("Content-Type: image/gif", body);
        Assert.Contains("filename=\"leer.gif\"", body);
        Assert.DoesNotContain("\"content\"", body);
        AssertFree(file);
    }

    /// <summary>Discord macht eine unbenutzte Verbindung irgendwann zu: der nächste Clip muss trotzdem ankommen, genau einmal.</summary>
    [Fact]
    public async Task Upload_AfterServerClosedOldConnection_Works()
    {
        using var server = new LocalDiscord();
        using var dir = new TempDir();
        var file = dir.File("clip.mp4", bytes: 200_000);
        for (var i = 0; i < 2; i++)
        {
            var serving = server.AcceptAsync(LocalDiscord.AnswerAsync(HttpStatusCode.OK, Sent, keepAlive: true));
            await server.Sender.SendAsync(server.Webhook, new DiscordPost(file, null, "x")).WaitAsync(LocalDiscord.Limit);
            Assert.True((await serving.WaitAsync(LocalDiscord.Limit)).Body.Length > 200_000);
        }

        Assert.False(server.HasWaitingConnection);
    }

    [Fact]
    public async Task Upload_CancelledHalfway_StopsAndFreesFile()
    {
        using var server = new LocalDiscord();
        using var dir = new TempDir();
        using var cts = new CancellationTokenSource();
        var file = BigFile(dir);
        var progress = new ProgressList();

        // Der Server liest nur den Anfang, der Upload steckt also sicher mittendrin.
        var serving = server.AcceptAsync(async (stream, _) =>
        {
            await stream.ReadExactlyAsync(new byte[100_000]);
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, server.Stopped);
        });
        var sending = server.Sender.SendAsync(server.Webhook, new DiscordPost(file, null, "x"), progress, cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending.WaitAsync(LocalDiscord.Limit));

        Assert.InRange(progress.Values[^1], 0.0001, 0.98);
        AssertFree(file);
        Assert.False(server.HasWaitingConnection);
        server.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving.WaitAsync(LocalDiscord.Limit));
    }

    [Fact]
    public async Task Upload_ConnectionDropsHalfway_IsExplained_AndNotRepeated()
    {
        using var server = new LocalDiscord();
        using var dir = new TempDir();
        var file = BigFile(dir);
        var serving = server.AcceptAsync(async (stream, _) => await stream.ReadExactlyAsync(new byte[100_000]));
        var error = await Assert.ThrowsAsync<DiscordException>(
            () => server.Sender.SendAsync(server.Webhook, new DiscordPost(file, null, "x")).WaitAsync(LocalDiscord.Limit));
        await serving.WaitAsync(LocalDiscord.Limit);

        Assert.Contains("Schau kurz im Channel", error.Message);
        Assert.DoesNotContain(Token, error.ToString());
        Assert.False(server.HasWaitingConnection);
        AssertFree(file);
    }

    /// <summary>Discord lehnt schon während des Hochladens ab und nimmt den Rest nur noch entgegen.</summary>
    [Fact]
    public async Task Upload_RejectedWhileSending_ExplainsTheReason()
    {
        using var server = new LocalDiscord();
        using var dir = new TempDir();
        var file = BigFile(dir);
        var serving = server.AcceptAsync(async (stream, length) =>
        {
            await stream.WriteAsync("HTTP/1.1 413 X\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
            await stream.ReadExactlyAsync(new byte[length]);
        });
        var error = await Assert.ThrowsAsync<DiscordException>(
            () => server.Sender.SendAsync(server.Webhook, new DiscordPost(file, null, "x")).WaitAsync(LocalDiscord.Limit));
        Assert.Contains("zu groß", error.Message);
        AssertFree(file);
    }

    [Fact]
    public async Task Send_NobodyListening_SaysNoConnection_AndFreesFile()
    {
        using var server = new LocalDiscord();
        server.StopListening();
        using var dir = new TempDir();
        var file = dir.File("clip.mp4", bytes: 1000);
        var error = await Assert.ThrowsAsync<DiscordException>(
            () => server.Sender.SendAsync(server.Webhook, new DiscordPost(file, null, "x")).WaitAsync(LocalDiscord.Limit));
        Assert.Contains("Keine Verbindung", error.Message);
        AssertFree(file);
    }

    /// <summary>Die Datei ist gesperrt (z.B. Virenscanner): es ging nichts raus, also darf nicht „schau im Channel nach“ kommen.</summary>
    [Fact]
    public async Task Send_LockedFile_DoesNotClaimItMayHaveArrived()
    {
        var server = new FakeDiscord((HttpStatusCode.OK, Sent));
        using var dir = new TempDir();
        var file = dir.File("clip.mp4", bytes: 1000);
        using var locked = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var error = await Assert.ThrowsAsync<DiscordException>(
            () => server.Sender.SendAsync(server.Webhook, new DiscordPost(file, null, "x")));
        Assert.Empty(server.Requests);
        Assert.DoesNotContain("im Channel nach", error.Message);
    }

    [Fact]
    public async Task Check_ReadsServer_AndDeleteIgnoresMissingMessage()
    {
        var server = new FakeDiscord(
            (HttpStatusCode.OK, """{ "name": "Spidey Bot", "guild_id": "42", "channel_id": "777", "token": "x" }"""),
            (HttpStatusCode.NotFound, """{ "code": 10008 }"""));
        Assert.Equal(new DiscordWebhookInfo("Spidey Bot", "42", "777"), await server.Sender.CheckAsync(server.Webhook));
        await server.Sender.DeleteAsync(server.Webhook, new DiscordMessage("555", "777", false));
        Assert.EndsWith("/messages/555", server.Requests[1].Uri);
    }

    [Theory]
    [InlineData("Über $x 日b.MP4", "Ueber _x _b.mp4")]
    [InlineData("日本.mp4", "Clip.mp4")]
    [InlineData("a\"b\r\nc.mp4", "a_b__c.mp4")]
    [InlineData("René.gif", "Rene.gif")]
    public void SafeFileName_KeepsSimpleCharacters(string name, string expected) =>
        Assert.Equal(expected, DiscordSender.SafeFileName(name));

    [Fact]
    public void Channels_SurviveSaving_AndStayUsable()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(Path.Combine(dir.Path, "settings.json"));
        var settings = new AppSettings();
        settings.DiscordChannels.Add(new DiscordChannel { Name = " #clips ", LimitMb = 50, WebhookProtected = "abc" });
        settings.LastDiscordChannel = settings.DiscordChannels[0].Id;
        store.Save(settings);

        var loaded = store.Load();
        var channel = Assert.Single(loaded.DiscordChannels);
        Assert.Equal(loaded.LastDiscordChannel, channel.Id);
        Assert.Equal("#clips", channel.Label);
        Assert.Equal(50, channel.ExportLimitMb);
        Assert.Equal("abc", channel.WebhookProtected);
        Assert.Equal(20, new DiscordChannel { LimitMb = 0 }.ExportLimitMb);
    }

    /// <summary>Groß genug, dass sie nie ganz in die Puffer der Verbindung passt.</summary>
    private static string BigFile(TempDir dir)
    {
        var path = Path.Combine(dir.Path, "groß.mp4");
        using var file = File.Create(path);
        file.SetLength(64 * 1024 * 1024);
        return path;
    }

    /// <summary>Niemand hält die Datei mehr offen (sonst ließe sie sich nicht allein öffnen).</summary>
    private static void AssertFree(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Echter kleiner Server auf diesem Rechner. Die Adresse von Discord wird dorthin umgebogen, nichts geht ins Internet.</summary>
    private sealed class LocalDiscord : IDisposable
    {
        public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly HttpClient _http;
        private bool _disposed;

        public LocalDiscord()
        {
            _listener.Start();
            _http = new HttpClient(new Redirect(((IPEndPoint)_listener.LocalEndpoint).Port)) { Timeout = Timeout.InfiniteTimeSpan };
            Sender = new DiscordSender(_http);
            Assert.True(DiscordWebhook.TryParse(Link, out var webhook));
            Webhook = webhook;
            Stopped = _stop.Token;
        }

        public DiscordSender Sender { get; }

        public DiscordWebhook Webhook { get; }

        public CancellationToken Stopped { get; }

        public bool HasWaitingConnection => _listener.Pending();

        public void StopListening() => _listener.Stop();

        /// <summary>Liest die ganze Anfrage und antwortet.</summary>
        public static Func<NetworkStream, int, Task<byte[]>> AnswerAsync(HttpStatusCode status, string body, bool keepAlive = false) =>
            async (stream, length) =>
            {
                var request = new byte[length];
                await stream.ReadExactlyAsync(request);
                var close = keepAlive ? string.Empty : "Connection: close\r\n";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 {(int)status} X\r\nContent-Type: application/json\r\n{close}Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}"));
                return request;
            };

        public Task AcceptAsync(Func<NetworkStream, int, Task> handle) =>
            AcceptAsync(async (stream, length) =>
            {
                await handle(stream, length);
                return Array.Empty<byte>();
            });

        /// <summary>Nimmt eine Verbindung an, liest die Kopfzeilen und macht sie nach <paramref name="handle"/> wieder zu.</summary>
        public async Task<(string Head, byte[] Body)> AcceptAsync(Func<NetworkStream, int, Task<byte[]>> handle)
        {
            using var client = await _listener.AcceptTcpClientAsync(Stopped);
            await using var stream = client.GetStream();
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                await stream.ReadExactlyAsync(one, Stopped);
                head.Append((char)one[0]);
            }

            var text = head.ToString();
            var length = text.Split("\r\n").First(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            return (text, await handle(stream, int.Parse(length["Content-Length:".Length..])));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stop.Cancel();
            _listener.Stop();
            _http.Dispose();
            _stop.Dispose();
        }

        private sealed class Redirect(int port) : DelegatingHandler(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                request.RequestUri = new UriBuilder(request.RequestUri!) { Scheme = "http", Host = "127.0.0.1", Port = port }.Uri;
                return base.SendAsync(request, ct);
            }
        }
    }

    private sealed class ProgressList : IProgress<double>
    {
        public List<double> Values { get; } = new();

        public void Report(double value) => Values.Add(value);
    }

    private sealed record Received(string Method, string Uri, string? ContentType, string Body);

    /// <summary>Tut so, als wäre es Discord: merkt sich die Anfragen, gibt die Antworten der Reihe nach (die letzte bleibt).</summary>
    private sealed class FakeDiscord : HttpMessageHandler
    {
        public static readonly string FileContent = new('v', 300_000);
        private readonly (HttpStatusCode Status, string Body)[] _answers;

        public FakeDiscord(params (HttpStatusCode, string)[] answers)
        {
            _answers = answers;
            Sender = new DiscordSender(new HttpClient(this), (wait, _) =>
            {
                Waits.Add(wait);
                return Task.CompletedTask;
            });
            Assert.True(DiscordWebhook.TryParse(Link, out var webhook));
            Webhook = webhook;
        }

        public DiscordSender Sender { get; }

        public DiscordWebhook Webhook { get; }

        public HttpRequestException? Error { get; init; }

        public List<Received> Requests { get; } = new();

        public List<TimeSpan> Waits { get; } = new();

        public async Task<DiscordSendResult> SendAsync(string? text, bool forum = false, IProgress<double>? progress = null, CancellationToken ct = default)
        {
            using var dir = new TempDir();
            var file = Path.Combine(dir.Path, "Für Max 2026.mp4");
            await File.WriteAllTextAsync(file, FileContent, CancellationToken.None);
            return await Sender.SendAsync(Webhook, new DiscordPost(file, text, "Mein Clip", forum), progress, ct);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Received(request.Method.Method, request.RequestUri!.ToString(), request.Content?.Headers.ContentType?.ToString(), body));
            if (Error != null)
            {
                throw Error;
            }

            var (status, text) = _answers[Math.Min(Requests.Count, _answers.Length) - 1];
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }
}
