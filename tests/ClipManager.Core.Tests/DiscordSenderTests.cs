using System.Net;
using System.Text;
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
    [InlineData(HttpStatusCode.Unauthorized, """{ "code": 50027 }""", "neuen an")]
    [InlineData(HttpStatusCode.BadGateway, "<html>", "Probleme")]
    [InlineData(HttpStatusCode.BadRequest, """{ "code": 50035 }""", "400/50035")]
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
