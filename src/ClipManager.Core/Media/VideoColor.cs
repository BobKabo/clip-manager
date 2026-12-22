namespace ClipManager.Core.Media;

/// <summary>
/// Welche Farbumrechnung (YUV → RGB) ein Video braucht. Steht in der Datei nichts davon (z.B. Clips aus SteelSeries),
/// nehmen Player bei HD BT.709 an, FFmpeg aber BT.601: Standbilder und GIFs hätten dann leicht andere Farben als das
/// Video. Deshalb wird sie einmal gelesen und FFmpeg ausdrücklich gesagt.
/// </summary>
public static class VideoColor
{
    public const string Hd = "bt709";

    /// <summary>Angaben, die der FFmpeg-Filter "setparams" unter demselben Namen kennt.</summary>
    private static readonly string[] Known = { "bt709", "smpte170m", "bt470bg", "fcc", "smpte240m", "bt2020nc", "bt2020c" };

    /// <summary>Name für "setparams=colorspace=…", null = nicht bekannt (FFmpeg entscheidet selbst).</summary>
    public static async Task<string?> ReadAsync(IProcessRunner runner, string? ffprobe, string file, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(ffprobe))
        {
            return null;
        }

        try
        {
            var result = await runner.RunAsync(
                ffprobe,
                new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height,color_space", "-of", "default=nw=1", file },
                TimeSpan.FromSeconds(15),
                ct).ConfigureAwait(false);
            return result.ExitCode == 0 ? Parse(result.StdOut) : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log.Error($"Farbraum von \"{file}\" konnte nicht gelesen werden", ex);
            return null;
        }
    }

    /// <summary>Liest die Ausgabe von ffprobe ("width=1920", "height=1080", "color_space=unknown").</summary>
    public static string? Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in output.Split('\n'))
        {
            var at = line.IndexOf('=');
            if (at > 0)
            {
                values.TryAdd(line[..at].Trim(), line[(at + 1)..].Trim());
            }
        }

        var space = values.GetValueOrDefault("color_space", "unknown");
        if (Known.Contains(space))
        {
            return space;
        }

        if (space != "unknown")
        {
            return null; // etwas Seltenes (z.B. RGB): nicht anfassen
        }

        // Ohne Angabe: HD (ab 720p, auch hochkant oder als breiter Streifen) = BT.709, kleiner = altes Fernsehen (BT.601).
        int Size(string name) => int.TryParse(values.GetValueOrDefault(name), out var n) ? n : 0;
        var (w, h) = (Size("width"), Size("height"));
        return Math.Max(w, h) >= 1280 || Math.Min(w, h) >= 720 ? Hd : null;
    }

    /// <summary>Filter, der dem Bild den Farbraum dazuschreibt (null, wenn nichts bekannt ist).</summary>
    public static string? Filter(string? colorSpace) =>
        string.IsNullOrEmpty(colorSpace) ? null : $"setparams=colorspace={colorSpace}";

    /// <summary>Derselbe Farbraum für "scale=out_color_matrix=…" (dort heißen manche anders), null = nicht bekannt.</summary>
    public static string? ScaleMatrix(string? colorSpace) => colorSpace switch
    {
        "bt709" or "fcc" or "smpte240m" => colorSpace,
        "smpte170m" or "bt470bg" => "bt601",
        "bt2020nc" or "bt2020c" => "bt2020",
        _ => null,
    };
}
