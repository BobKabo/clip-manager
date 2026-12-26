using System.Net;
using System.Text;
using ClipManager.Core.Streamable;

namespace ClipManager.Core.Tests;

public class StreamableClientTests
{
    private const string Password = "geheim:Ä123";
    private static readonly StreamableLogin Login = new("ich@example.com", Password);

    [Fact]
    public async Task Upload_SendsFileWithLogin_ReturnsLink()
    {
        var server = new FakeStreamable((HttpStatusCode.OK, """{ "shortcode": "abc12", "status": 1 }"""));
        using var dir = new TempDir();
        var progress = new List<double>();
        var link = await server.Client.UploadAsync(Login, dir.File("Für Max.mp4", bytes: 200_000), "Für Max", new Direct(progress.Add));

        Assert.Equal("https://streamable.com/abc12", link.AbsoluteUri);
        var request = Assert.Single(server.Requests);
        Assert.Equal("POST https://api.streamable.com/upload", request.Line);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("ich@example.com:" + Password)), request.Auth);
        Assert.Contains("name=\"file\"; filename=\"Fuer Max.mp4\"", request.Body);
        Assert.Contains("name=\"title\"", request.Body);
        Assert.Contains("Für Max", request.Body);
        Assert.True(request.Body.Length > 200_000);
        Assert.Equal(progress.Order(), progress);
        Assert.Equal(1, progress[^1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Invalid credentials", "Passwort", true)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "", "zu groß", false)]
    [InlineData(HttpStatusCode.TooManyRequests, "", "Warte", false)]
    [InlineData(HttpStatusCode.BadGateway, "<html>", "Probleme", false)]
    [InlineData(HttpStatusCode.Found, "", "Update", false)]
    [InlineData(HttpStatusCode.OK, "<html>", "Update", false)]
    [InlineData(HttpStatusCode.OK, """{ "shortcode": null }""", "Update", false)]
    [InlineData(HttpStatusCode.OK, """{ "shortcode": "../evil.example" }""", "Update", false)]
    public async Task Upload_Refused_IsExplained_NotRepeated(HttpStatusCode status, string body, string expected, bool badLogin)
    {
        var server = new FakeStreamable((status, body));
        using var dir = new TempDir();
        var error = await Assert.ThrowsAsync<StreamableException>(() => server.Client.UploadAsync(Login, dir.File("a.mp4", bytes: 10), "a"));
        Assert.Contains(expected, error.Message);
        Assert.Equal(badLogin, error.BadLogin);
        Assert.DoesNotContain(Password, error.ToString());
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Upload_MissingFile_SendsNothing()
    {
        var server = new FakeStreamable();
        await Assert.ThrowsAsync<StreamableException>(() => server.Client.UploadAsync(Login, "/gibt/es/nicht.mp4", "a"));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Check_AcceptsLogin_WhenOnlyTheFileIsMissing()
    {
        var server = new FakeStreamable((HttpStatusCode.BadRequest, "no file"), (HttpStatusCode.Unauthorized, "Invalid credentials"));
        await server.Client.CheckAsync(Login);
        Assert.DoesNotContain("name=\"file\"", server.Requests[0].Body);
        Assert.True((await Assert.ThrowsAsync<StreamableException>(() => server.Client.CheckAsync(Login))).BadLogin);
    }

    [Theory]
    [InlineData(2, StreamableState.Ready)]
    [InlineData(3, StreamableState.Failed)]
    public async Task Wait_AsksUntilDone_WithoutLogin(int last, StreamableState expected)
    {
        var server = new FakeStreamable(
            (HttpStatusCode.OK, """{ "status": 1 }"""), (HttpStatusCode.BadGateway, ""), (HttpStatusCode.OK, $$"""{ "status": {{last}} }"""));
        Assert.Equal(expected, await server.Client.WaitAsync(new Uri("https://streamable.com/abc12")));
        Assert.Equal(3, server.Requests.Count);
        Assert.All(server.Requests, r =>
        {
            Assert.Equal("GET https://api.streamable.com/videos/abc12", r.Line);
            Assert.Null(r.Auth);
        });
    }

    [Fact]
    public void Login_ToString_HidesPassword() => Assert.DoesNotContain(Password, Login.ToString());

    private sealed class Direct(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private sealed class FakeStreamable : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _answers;

        public FakeStreamable(params (HttpStatusCode, string)[] answers)
        {
            _answers = new(answers);
            Client = new StreamableClient(new HttpClient(this), (_, _) => Task.CompletedTask);
        }

        public StreamableClient Client { get; }

        public List<(string Line, string? Auth, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(($"{request.Method} {request.RequestUri}", request.Headers.Authorization?.ToString(), body));
            var (status, text) = _answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(text) };
        }
    }
}
