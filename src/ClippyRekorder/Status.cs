using System.Text;

namespace ClippyRekorder;

/// <summary>Der letzte Clip, oder warum es keinen gibt.</summary>
internal sealed record LastClip(DateTimeOffset At, string Path = "", long Bytes = 0, int Tracks = 0, bool Black = false, string Error = "");

/// <summary>
/// Alles, was Clippy über die Aufnahme anzeigt, als Zeilen <c>schluessel=wert</c>. Gelesen wird es dort in <c>RecorderStatus</c>.
/// Der Puffer steht als Anfangszeit drin, sonst müsste die Datei jede Sekunde neu geschrieben werden.
/// </summary>
/// <param name="State">capturing, waiting, failed oder closed.</param>
internal sealed record Status(string State, string ClipFolder)
{
    public string? Game { get; init; }
    public string? Executable { get; init; }
    public bool Starting { get; init; }

    /// <summary>Der ganze Bildschirm wird aufgenommen, nicht nur das Spiel.</summary>
    public bool Monitor { get; init; }

    /// <summary>Das Spiel ist schon lange erkannt, aber OBS bekommt sein Bild nicht.</summary>
    public bool NoPicture { get; init; }
    public string? Error { get; init; }

    /// <summary>Der OBS-Kern ist nicht gestartet, da hilft nur ein neuer Programmstart.</summary>
    public bool NeedsRestart { get; init; }

    /// <summary>ok, silent oder off (kein Mikro eingestellt).</summary>
    public string Mic { get; init; } = "off";
    public DateTimeOffset? BufferedSince { get; init; }
    public int ClipSeconds { get; init; }
    public IReadOnlyList<string> Tracks { get; init; } = [];
    public string? Encoder { get; init; }
    public bool Saving { get; init; }
    public LastClip? Clip { get; init; }

    public string ToText()
    {
        var text = new StringBuilder();
        void Add(string key, object? value) =>
            text.Append(key).Append('=').Append(value?.ToString()?.ReplaceLineEndings(" ")).Append('\n');

        Add("state", State);
        Add("game", Game);
        Add("folder", ClipFolder);
        Add("mic", Mic);
        Add("exe", Executable);
        Add("starting", Starting ? 1 : 0);
        Add("monitor", Monitor ? 1 : 0);
        Add("nopicture", NoPicture ? 1 : 0);
        Add("error", Error);
        Add("restart", NeedsRestart ? 1 : 0);
        Add("since", BufferedSince?.ToUnixTimeSeconds());
        Add("length", ClipSeconds);
        Add("tracks", string.Join('|', Tracks));
        Add("encoder", Encoder);
        Add("saving", Saving ? 1 : 0);
        if (Clip is { } clip)
        {
            Add("cliptime", clip.At.ToUnixTimeSeconds());
            Add("clip", clip.Path);
            Add("clipbytes", clip.Bytes);
            Add("cliptracks", clip.Tracks);
            Add("clipblack", clip.Black ? 1 : 0);
            Add("cliperror", clip.Error);
        }

        return text.ToString();
    }
}
