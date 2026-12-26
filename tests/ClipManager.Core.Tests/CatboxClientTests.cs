using System.Net;
using ClipManager.Core.Links;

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

    private sealed class Direct(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private sealed class FakeCatbox(HttpStatusCode status, string answer) : HttpMessageHandler
    {
        public string? Line { get; private set; }

        public string ContentType { get; private set; } = string.Empty;

        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Line = $"{request.Method} {request.RequestUri}";
            ContentType = request.Content!.Headers.NonValidated["Content-Type"].ToString();
            Body = await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }
}
