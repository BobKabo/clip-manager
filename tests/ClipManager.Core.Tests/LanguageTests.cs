using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using ClipManager.Core.Language;
using ClipManager.Core.Settings;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Tests;

/// <summary>Stellt die Sprache um, die für alle gilt. Läuft deshalb nie neben anderen Tests.</summary>
[CollectionDefinition(nameof(LanguageTests), DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection(nameof(LanguageTests))]
public sealed class LanguageTests : IDisposable
{
    private static readonly CultureInfo GermanWindows = CultureInfo.GetCultureInfo("de-AT");
    private static readonly CultureInfo BritishWindows = CultureInfo.GetCultureInfo("en-GB");

    public void Dispose() => L.Set(L.German);

    [Theory]
    [InlineData(null, "de-AT", "de")]
    [InlineData(null, "en-GB", "en")]
    [InlineData(null, "fr-FR", "en")]
    [InlineData("de", "en-GB", "de")]
    [InlineData("en", "de-AT", "en")]
    [InlineData("quatsch", "de-AT", "de")]
    public void Resolve_FollowsSettingThenWindows(string? setting, string windows, string expected) =>
        Assert.Equal(expected, L.Resolve(setting, CultureInfo.GetCultureInfo(windows)));

    [Fact]
    public void Text_IsTranslated_OnlyInEnglish()
    {
        L.Set(L.German);
        Assert.Equal("Fertig", L.T("Fertig"));
        Assert.Equal("3 Clips ausgewählt", L.F($"{3} Clips ausgewählt"));

        L.Set(L.English);
        Assert.Equal("Done", L.T("Fertig"));
        Assert.Equal("3 clips selected", L.F($"{3} Clips ausgewählt"));
        Assert.Equal("Gibt es nicht", L.T("Gibt es nicht"));
    }

    [Fact]
    public void Numbers_FollowLanguage_ButKeepOwnRegion()
    {
        L.Set(L.English, GermanWindows);
        Assert.Equal("en-US", L.Culture.Name);
        L.Set(L.English, BritishWindows);
        Assert.Equal("en-GB", L.Culture.Name);
        L.Set(L.German, GermanWindows);
        Assert.Equal("de-AT", L.Culture.Name);
    }

    [Fact]
    public void DefaultToastText_FollowsLanguage_OwnTextStays()
    {
        L.Set(L.English);
        Assert.Equal("Clip saved", new ToastConfig().DisplayText);
        Assert.Equal("Clip gespeichert", new ToastConfig().Text);
        Assert.Equal("Hab ihn", new ToastConfig { Text = "Hab ihn" }.DisplayText);
    }

    /// <summary>Die eingebaute Aufnahme schreibt ihre Spurnamen immer auf Deutsch in den Clip.</summary>
    [Fact]
    public void RecorderTracks_AreTranslated_OwnNamesNot()
    {
        L.Set(L.English);
        var settings = new AppSettings { TrackNames = { [1] = "Mikro" } };
        Assert.Equal("Mic", settings.TrackNameOf(1, new ClipManager.Core.Media.AudioTrackInfo(1, "Mikro", 2, FromRecorder: true), 3));
        Assert.Equal("Mikro", settings.TrackName(1, null, 3));
        Assert.Equal("Track 3", settings.TrackName(2, null, 3));
    }

    /// <summary>In der Datei ist nur Platz für wenige Zeichen. Passt der eigene Name dazu, gilt der ganze.</summary>
    [Theory]
    [InlineData("Musik und Browser", "Musik und Br", "Musik und Browser")]
    [InlineData("Gespräche laut", "Gespräche l", "Gespräche laut")]
    [InlineData("Spielton", "Spiel", "Spiel")]
    [InlineData("Discord", "Musik und Br", "Musik und Br")]
    public void RecorderTracks_CutNames_AreCompletedFromOwnNames(string own, string inFile, string shown)
    {
        var settings = new AppSettings { TrackNames = { [1] = own } };
        Assert.Equal(shown, settings.TrackNameOf(1, new ClipManager.Core.Media.AudioTrackInfo(1, inFile, 2, FromRecorder: true), 3));
    }

    [Fact]
    public void Parse_ReadsEscapes()
    {
        var table = L.Parse("# Kommentar\r\n\r\n\\sund\\s\r\n= \\sand\\s\r\n\r\nA\\nB \\\\ C\n= X\\nY \\\\ Z\n");
        Assert.Equal(" and ", table[" und "]);
        Assert.Equal("X\nY \\ Z", table["A\nB \\ C"]);
        Assert.Throws<FormatException>(() => L.Parse("Eins\nZwei\n"));
        Assert.Throws<FormatException>(() => L.Parse("Eins\n"));
    }

    [Fact]
    public void ExistingInstall_StaysGerman_NewOneFollowsWindows()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(Path.Combine(dir.Path, "settings.json"));
        Assert.Null(store.ReadLanguage());
        Assert.Null(store.Load().Language);

        File.WriteAllText(store.FilePath, "{ \"Version\": 2 }");
        Assert.Equal("de", store.ReadLanguage());
        Assert.Equal("de", store.Load().Language);

        File.WriteAllText(store.FilePath, "{}");
        Assert.Equal("de", store.ReadLanguage());

        foreach (var chosen in new[] { null, "en", "de" })
        {
            store.Save(new AppSettings { Language = chosen });
            Assert.Equal(chosen, store.ReadLanguage());
            Assert.Equal(chosen, store.Load().Language);
        }

        File.WriteAllText(store.FilePath, "kaputt");
        Assert.Null(store.ReadLanguage());
    }

    [Fact]
    public void EnglishTexts_KeepPlaceholdersAndEdges()
    {
        var table = L.LoadEnglish();
        Assert.True(table.Count > 1000);
        foreach (var (german, english) in table)
        {
            Assert.False(string.IsNullOrEmpty(english), german);
            Assert.True(Placeholders(german).SequenceEqual(Placeholders(english)), $"Andere Platzhalter: „{german}“ / „{english}“");
            Assert.True(german.EndsWith(' ') == english.EndsWith(' ') || english == " ", $"Leerzeichen am Ende: „{german}“");
        }

        static IEnumerable<string> Placeholders(string text) => Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).Order();
    }

    /// <summary>
    /// Jeder Text aus dem Code steht in der englischen Liste. Schlägt das fehl: Text in <c>Language/en.txt</c> (Aufnahme: <c>Texts.cs</c>) ergänzen.
    /// </summary>
    [Theory]
    [InlineData("ClipManager")]
    [InlineData("ClipManager.Core")]
    [InlineData("ClippyMini")]
    [InlineData("ClippyRekorder")]
    public void AllTexts_HaveEnglish(string project)
    {
        var folder = Path.Combine(Path.GetDirectoryName(SourceFile())!, "..", "..", "src", project);
        var recorder = project == "ClippyRekorder";
        var known = recorder
            ? Regex.Matches(File.ReadAllText(Path.Combine(folder, "Texts.cs")), @"^\s*\[""((?:[^""\\]|\\.)*)""\] = ", RegexOptions.Multiline)
                .Select(m => Regex.Unescape(m.Groups[1].Value)).ToHashSet()
            : L.LoadEnglish().Keys.ToHashSet();
        var missing = new List<string>();
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
        {
            var path = file.Replace('\\', '/');
            if (path.Contains("/obj/") || path.Contains("/bin/"))
            {
                continue;
            }

            var texts = path.EndsWith(".cs") ? CodeTexts(File.ReadAllText(file), recorder ? "Texts" : "L")
                : path.EndsWith(".xaml") && !recorder ? XamlTexts(File.ReadAllText(file))
                : [];
            foreach (var text in texts)
            {
                count++;
                if (!known.Contains(text))
                {
                    missing.Add($"{Path.GetFileName(file)}: {text}");
                }
            }
        }

        Assert.True(missing.Count == 0, "Ohne englischen Text:\n" + string.Join("\n", missing));
        Assert.True(count > 0);
    }

    [Fact]
    public void CodeTexts_FindsKeys()
    {
        const string code = """
            L.T("Ein \"Clip\"\n") + L.F($"{(a ? "x}" : $"{b}")} von {c.ToString("0"):0.0} {{fest}}") + L.F(numbers, $"{d,3} s") + L.T(name)
            """;
        Assert.Equal(["Ein \"Clip\"\n", "{0} von {1:0.0} {{fest}}", "{0,3} s"], CodeTexts(code, "L"));
    }

    private static string SourceFile([CallerFilePath] string path = "") => path;

    private static IEnumerable<string> XamlTexts(string xaml) =>
        Regex.Matches(xaml, @"\{l:T '((?:[^'\\]|\\.)*)'\}").Select(m => Regex.Replace(WebUtility.HtmlDecode(m.Groups[1].Value), @"\\(.)", "$1"));

    /// <summary>Schlüssel aus <c>L.T("…")</c> und <c>L.F($"…")</c>, Werte werden wie bei <see cref="FormattableString.Format"/> zu {0}, {1} …</summary>
    private static IEnumerable<string> CodeTexts(string code, string type)
    {
        foreach (Match match in Regex.Matches(code, $@"\b{type}\.(?:T\(\s*|F\(\s*(?:\w+,\s*)?\$)"""))
        {
            var filled = code[match.Index + match.Length - 2] == '$';
            var text = new StringBuilder();
            var number = 0;
            for (var i = match.Index + match.Length; code[i] != '"'; i++)
            {
                if (code[i] == '\\')
                {
                    text.Append(code[i]).Append(code[++i]);
                }
                else if (filled && code[i] == '{' && code[i + 1] != '{')
                {
                    var (end, format) = SkipValue(code, i + 1);
                    text.Append('{').Append(number++).Append(format).Append('}');
                    i = end;
                }
                else
                {
                    text.Append(code[i]);
                    if (filled && code[i] is '{' or '}')
                    {
                        text.Append(code[++i]);
                    }
                }
            }

            yield return Regex.Unescape(text.ToString());
        }
    }

    /// <summary>Überspringt einen Wert in {…}, auch mit Klammern und Texten darin. Liefert die Stelle der schließenden Klammer und „:0.0“ bzw. „,3“.</summary>
    private static (int End, string Format) SkipValue(string code, int start)
    {
        var depth = 0;
        for (var i = start; ; i++)
        {
            switch (code[i])
            {
                case '"':
                    var filled = code[i - 1] == '$';
                    for (i++; code[i] != '"'; i++)
                    {
                        if (code[i] == '\\')
                        {
                            i++;
                        }
                        else if (filled && code[i] == '{' && code[i + 1] != '{')
                        {
                            i = SkipValue(code, i + 1).End;
                        }
                    }

                    break;
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']':
                    depth--;
                    break;
                case '}' when depth > 0:
                    depth--;
                    break;
                case '}':
                    return (i, "");
                case ':' or ',' when depth == 0:
                    var end = code.IndexOf('}', i);
                    return (end, code[i..end]);
            }
        }
    }
}
