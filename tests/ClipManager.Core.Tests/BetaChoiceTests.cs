using ClipManager.Core.Updates;
using Xunit;

namespace ClipManager.Core.Tests;

public class BetaChoiceTests
{
    private static ReleaseInfo Rel(string version, string name, bool beta = true, string? notes = null) =>
        new(Version.Parse(version), "v" + version + (beta ? "-beta" : ""), "zip", notes, 0, beta, null, null, name);

    private static readonly ReleaseInfo Main = Rel("0.160.0", "Clippy 0.160.0", beta: false);
    private static readonly ReleaseInfo Beta63 = Rel("0.161.0", "Clippy 0.161.0 Beta (PR #63)");
    private static readonly ReleaseInfo Beta64 = Rel("0.162.0", "Clippy 0.162.0 Beta (PR #64)");

    private static ReleaseInfo Kombi(string version, string marker) =>
        Rel(version, $"Clippy {version} Beta (Kombi: PR #63 + #64)", notes: "## PR #63: A\n- x\n\n" + marker);

    private static readonly PullRequestInfo Pr63 = new(63, "A", "aaaa1111");
    private static readonly PullRequestInfo Pr64 = new(64, "B", "bbbb2222");

    [Fact]
    public void Erkennt_Einzelne_Beta_Und_Kombi()
    {
        Assert.Equal(63, BetaChoice.PrNumberOf(Beta63));
        Assert.Null(BetaChoice.PrNumberOf(Main));
        var kombi = Kombi("0.163.1", "<!-- kombi: 63 64 | 63=aaaa1111 64=bbbb2222 -->");
        Assert.Null(BetaChoice.PrNumberOf(kombi));
        Assert.True(BetaChoice.IsKombi(kombi));
        Assert.False(BetaChoice.IsKombi(Beta63));
    }

    [Fact]
    public void Liest_Kombi_Kennung_Mit_Konflikt()
    {
        var info = BetaChoice.ParseKombi("text\n<!-- kombi: 64 63 66 | 63=aaa 64=bbb -->")!;
        Assert.Equal(new[] { 63, 64, 66 }, info.Requested);
        Assert.Equal("aaa", info.Shas[63]);
        Assert.Equal(new[] { 66 }, info.Missing);
        Assert.Null(BetaChoice.ParseKombi("kein Kennzeichen"));
    }

    [Fact]
    public void Ohne_Auswahl_Wie_Frueher_Neueste_Beta()
    {
        var plan = BetaChoice.Plan(new[] { Main, Beta63, Beta64 }, null, new[] { Pr63, Pr64 });
        Assert.Equal(Beta64, plan.Release);
    }

    [Fact]
    public void Nichts_Angehakt_Normale_Version()
    {
        var plan = BetaChoice.Plan(new[] { Main, Beta63, Beta64 }, new List<int>(), new[] { Pr63, Pr64 });
        Assert.Equal(Main, plan.Release);
    }

    [Fact]
    public void Eine_Angehakt_Deren_Beta()
    {
        var plan = BetaChoice.Plan(new[] { Main, Beta63, Beta64 }, new List<int> { 63 }, new[] { Pr63, Pr64 });
        Assert.Equal(BetaPlanKind.Release, plan.Kind);
        Assert.Equal(Beta63, plan.Release);

        var waiting = BetaChoice.Plan(new[] { Main }, new List<int> { 63 }, new[] { Pr63 });
        Assert.Equal(BetaPlanKind.Waiting, waiting.Kind);
    }

    [Fact]
    public void Gemergte_PRs_Fallen_Raus()
    {
        // 64 ist nicht mehr offen: nur noch 63 übrig = dessen Beta
        var plan = BetaChoice.Plan(new[] { Main, Beta63, Beta64 }, new List<int> { 63, 64 }, new[] { Pr63 });
        Assert.Equal(Beta63, plan.Release);
    }

    [Fact]
    public void Mehrere_Passende_Kombi_Oder_Bauen()
    {
        var fit = Kombi("0.163.1", "<!-- kombi: 63 64 | 63=aaaa1111ffff 64=bbbb2222ffff -->");
        var old = Kombi("0.165.1", "<!-- kombi: 63 64 | 63=alt 64=bbbb2222 -->");
        var plan = BetaChoice.Plan(new[] { Main, Beta63, Beta64, fit, old }, new List<int> { 64, 63 }, new[] { Pr63, Pr64 });
        Assert.Equal(BetaPlanKind.Release, plan.Kind);
        Assert.Equal(fit, plan.Release);

        var build = BetaChoice.Plan(new[] { Main, Beta63, Beta64, old }, new List<int> { 63, 64 }, new[] { Pr63, Pr64 });
        Assert.Equal(BetaPlanKind.NeedsBuild, build.Kind);
        Assert.Equal("63=aaaa1111,64=bbbb2222", build.Signature);
    }

    [Fact]
    public void Kombi_Mit_Konflikt_Passt_Trotzdem()
    {
        var pr66 = new PullRequestInfo(66, "C", "cccc");
        var kombi = Kombi("0.163.1", "<!-- kombi: 63 64 66 | 63=aaaa1111 64=bbbb2222 -->");
        var plan = BetaChoice.Plan(new[] { Main, kombi }, new List<int> { 63, 64, 66 }, new[] { Pr63, Pr64, pr66 });
        Assert.Equal(kombi, plan.Release);
    }

    [Fact]
    public void Bestellt_Nur_Einmal()
    {
        var now = DateTimeOffset.Now;
        Assert.True(BetaChoice.ShouldRequest("a", null, null, now, TimeSpan.FromMinutes(45)));
        Assert.False(BetaChoice.ShouldRequest("a", "a", now.AddMinutes(-5), now, TimeSpan.FromMinutes(45)));
        Assert.True(BetaChoice.ShouldRequest("b", "a", now.AddMinutes(-5), now, TimeSpan.FromMinutes(45)));
        Assert.True(BetaChoice.ShouldRequest("a", "a", now.AddMinutes(-50), now, TimeSpan.FromMinutes(45)));
    }

    [Fact]
    public void Liest_PRs_Ohne_Forks()
    {
        const string json = """
            [{"number":64,"title":"B","head":{"sha":"bbb","repo":{"full_name":"KevOnFire/clip-manager"}}},
             {"number":63,"title":"A","head":{"sha":"aaa","repo":{"full_name":"kevonfire/clip-manager"}}},
             {"number":70,"title":"Fork","head":{"sha":"fff","repo":{"full_name":"jemand/clip-manager"}}}]
            """;
        var prs = BetaChoice.ParsePullRequests(json);
        Assert.Equal(new[] { 63, 64 }, prs.Select(p => p.Number));
        Assert.Equal("aaa", prs[0].HeadSha);
    }

    [Fact]
    public void Liest_Kombi_Lauf()
    {
        var since = DateTimeOffset.Parse("2026-12-12T14:00:00Z");
        const string json = """
            {"workflow_runs":[
              {"created_at":"2026-12-12T13:00:00Z","status":"completed","conclusion":"success"},
              {"created_at":"2026-12-12T14:00:20Z","status":"in_progress","conclusion":null,"html_url":"u"}]}
            """;
        var run = GitHubBetas.ParseRuns(json, since)!;
        Assert.False(run.Finished);
        Assert.Equal("u", run.Url);
        Assert.Null(GitHubBetas.ParseRuns("""{"workflow_runs":[{"created_at":"2026-12-12T13:00:00Z","status":"completed"}]}""", since));
    }

    [Fact]
    public void Release_Name_Wird_Gelesen()
    {
        const string json = """
            [{"tag_name":"v0.170.1-beta","name":"Clippy 0.170.1 Beta (Kombi: PR #63 + #64)","prerelease":true,"body":"x\n<!-- kombi: 63 64 | 63=a 64=b -->",
              "assets":[{"name":"ClipManager-win-x64.zip","browser_download_url":"https://x/z.zip","size":5}]}]
            """;
        var r = UpdateChecker.ParseReleases(json).Single();
        Assert.True(BetaChoice.IsKombi(r));
        Assert.NotNull(BetaChoice.ParseKombi(r.Notes));
        Assert.DoesNotContain(Changelog.CleanNotes(r.Notes), l => l.Contains("kombi:"));
    }

    [Theory]
    [InlineData("Clippy 0.161.0 Beta (PR #63)", "#63")]
    [InlineData("Clippy 0.170.1 Beta (Kombi: PR #64 + #63)", "#63 + #64")]
    [InlineData("63-64", "#63 + #64")]
    [InlineData("63", "#63")]
    [InlineData("Clippy 0.160.0", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Zeigt_PR_Nummern(string? text, string? expected) =>
        Assert.Equal(expected, BetaChoice.PrLabel(text));

    [Fact]
    public void Anzeige_Mit_Nummern()
    {
        Assert.Equal("0.161.0 Beta #63", BetaChoice.Display(Beta63));
        Assert.Equal("0.160.0", BetaChoice.Display(Main));
        Assert.Equal("#63", Changelog.ToEntry(Beta63).Prs);
    }

    [Fact]
    public void Bietet_Keine_Aeltere_Normale_Version_An()
    {
        // Auf 0.172.0 Beta #64, #64 gerade gemergt: 0.166.0 ist älter, erst die neue normale Version zählt
        var current = new Version(0, 172, 0);
        Assert.False(BetaChoice.ShouldOffer(Main, current, currentIsBeta: true));
        Assert.True(BetaChoice.ShouldOffer(Rel("0.173.0", "Clippy 0.173.0", beta: false), current, currentIsBeta: true));
        // Bewusst gewählte Beta darf kleiner sein, die laufende nicht nochmal
        Assert.True(BetaChoice.ShouldOffer(Beta63, current, currentIsBeta: true));
        Assert.False(BetaChoice.ShouldOffer(Beta63, new Version(0, 161, 0), currentIsBeta: true));
    }
}
