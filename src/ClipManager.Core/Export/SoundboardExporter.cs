using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClipManager.Core.Editing;
using ClipManager.Core.Media;
using ClipManager.Core.Storage;

namespace ClipManager.Core.Export;

/// <summary>
/// Was Discord für einen Soundboard-Sound erlaubt (https://docs.discord.com/developers/resources/soundboard, 28.12.2026):
/// MP3 oder Ogg, höchstens 5,2 s und 512 KB, Name 2 bis 32 Zeichen. Ändert Discord etwas, dann nur hier anpassen.
/// </summary>
public static class SoundboardLimits
{
    public const double DiscordSeconds = 5.2;

    public const long DiscordBytes = 512 * 1024;

    /// <summary>So lang darf die Stelle sein. MP3 rundet auf ganze Pakete auf: aus 5,2 s würden 5,23 s, und Discord lehnt ab.</summary>
    public const double MaxSeconds = 5.1;

    public const int MinName = 2;

    public const int MaxName = 32;

    private static readonly char[] Forbidden = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };

    /// <summary>Macht aus einem Namen einen, den Windows als Datei und Discord als Sound nimmt (ohne Endung).</summary>
    public static string CleanName(string? name)
    {
        var clean = new string((name ?? "").Where(c => !char.IsControl(c) && !Forbidden.Contains(c)).ToArray()).Trim(' ', '.');
        if (clean.Length > MaxName)
        {
            // Nicht mitten in einem Emoji abschneiden
            clean = clean[..(char.IsHighSurrogate(clean[MaxName - 1]) ? MaxName - 1 : MaxName)].TrimEnd(' ', '.');
        }

        return clean.Length >= MinName ? clean : "Sound";
    }
}

/// <summary>
/// Ein Sound fürs Discord-Soundboard. Ranges = behaltene Teile der Stelle im Original (<see cref="ClipSelection.KeptWithin"/>).
/// Tracks und Sounds = was zu hören ist. PremixedAudio = schon fertig gemischter Ton ab dem ersten Bereich (VST-Plugins),
/// dann kommen aus Sounds nur noch die dazu, die ihr Tempo behalten.
/// </summary>
public sealed record SoundboardRequest(
    string FfmpegPath,
    string Input,
    string Output,
    IReadOnlyList<TimeRange> Ranges,
    IReadOnlyList<TrackEdit> Tracks,
    IReadOnlyList<SpeedRange>? Speeds = null,
    IReadOnlyList<SoundLayer>? Sounds = null,
    string? PremixedAudio = null)
{
    /// <summary>Länge des fertigen Sounds.</summary>
    public double Seconds => Math.Min(SoundboardLimits.MaxSeconds, ClipSelection.OutputLength(Ranges, Speeds).TotalSeconds);
}

public sealed record SoundboardResult(bool Success, long Bytes, string? Error)
{
    public static SoundboardResult Failed(string error) => new(false, 0, error);
}

/// <summary>Gemessene Lautstärke: Loudness in LUFS (null = zu kurz oder zu leise zum Messen), Peak = lauteste Stelle in dB (null = völlig still).</summary>
public sealed record SoundLevel(double? Loudness, double? Peak);

/// <summary>Baut die FFmpeg-Befehlszeilen: erst mischen und messen, dann auf eine Lautstärke bringen und als MP3 speichern.</summary>
public static class SoundboardCommand
{
    /// <summary>Ziel-Lautstärke, damit leise und laute Sounds im Soundboard gleich laut sind.</summary>
    public const double TargetLufs = -16;

    /// <summary>Lauteste Spitze (dB), ein Limiter hält sie ein.</summary>
    public const double PeakDb = -1.5;

    /// <summary>Mehr wird nicht verstärkt, sonst hört man bei leisen Stellen nur noch Rauschen.</summary>
    public const double MaxGainDb = 30;

    /// <summary>Darunter gilt eine Stelle als still.</summary>
    public const double SilentDb = -60;

    private static string F(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>
    /// Schritt 1: Ton der Stelle mischen (gleicher Filter wie beim Clip-Export) und dabei die Lautstärke messen,
    /// sie steht danach in der Ausgabe von FFmpeg (<see cref="ReadLevel"/>). Null = da ist gar keine Tonquelle.
    /// </summary>
    public static IReadOnlyList<string>? Mix(SoundboardRequest request, string wav)
    {
        var ranges = request.Ranges;
        var offset = ranges[0].Start;
        var end = ranges[^1].End;
        var tracks = request.Tracks;
        var sounds = request.Sounds;
        string? audioInput = null;
        var args = new List<string>
        {
            // "info": sonst schreibt FFmpeg die gemessene Lautstärke nicht hin
            "-hide_banner", "-nostdin", "-loglevel", "info", "-nostats", "-progress", "pipe:1",
            "-ss", F(offset.TotalSeconds), "-t", F((end - offset).TotalSeconds), "-i", request.Input,
        };
        if (request.PremixedAudio is { } premix)
        {
            audioInput = "[1:a:0]";
            tracks = new[] { new TrackEdit(0, true, 1, Array.Empty<TimeRange>()) };
            sounds = sounds?.Where(s => s.FreeTiming(request.Speeds) != null).ToList();
            args.AddRange(new[] { "-i", premix });
        }

        var layers = ExportCommand.VisibleSounds(sounds, offset, end);
        if (tracks.Count + layers.Count == 0)
        {
            return null;
        }

        foreach (var sound in layers)
        {
            if (sound.Loop)
            {
                args.AddRange(new[] { "-stream_loop", "-1" });
            }

            args.AddRange(new[] { "-i", sound.Path });
        }

        var pieces = request.Speeds is { Count: > 0 } speeds
            ? SpeedMap.Pieces(ranges, speeds)
            : ranges.Select(r => new SpeedPiece(r, 1, false)).ToList();
        var filter = new StringBuilder();
        ExportCommand.AppendAudio(filter, ranges, pieces, offset, tracks, request.Speeds, layers, audioInput, audioInput != null ? 2 : 1);
        filter.Append($";[a]aformat=sample_fmts=flt:sample_rates={AudioTrackCache.SampleRate}:channel_layouts=stereo,atrim=end={F(request.Seconds)},asplit[w][m];");
        filter.Append("[m]loudnorm=print_format=json[n]");
        args.AddRange(new[]
        {
            "-filter_complex", filter.ToString().TrimStart(';'),
            "-map", "[w]", "-c:a", "pcm_f32le", "-y", wav,
            "-map", "[n]", "-f", "null", "-",
        });
        return args;
    }

    /// <summary>Liest die Messung aus Schritt 1, null = nichts gefunden.</summary>
    public static SoundLevel? ReadLevel(string output)
    {
        double? Value(string key)
        {
            var match = Regex.Match(output, $"\"{key}\"\\s*:\\s*\"(-?[0-9.]+)\"");
            return match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
        }

        return output.Contains("\"input_i\"", StringComparison.Ordinal) ? new SoundLevel(Value("input_i"), Value("input_tp")) : null;
    }

    /// <summary>Um so viel dB lauter oder leiser, null = die Stelle ist still.</summary>
    public static double? GainFor(SoundLevel level)
    {
        if (level.Peak is not { } peak || peak < SilentDb)
        {
            return null;
        }

        // Unter 0,4 s lässt sich die Lautstärke nicht messen, dann zählt die lauteste Stelle.
        var gain = level.Loudness is { } loudness ? TargetLufs - loudness : PeakDb - peak;
        return Math.Min(gain, MaxGainDb);
    }

    /// <summary>Schritt 2: Lautstärke angleichen, Ränder kurz blenden (sonst knackt es), als MP3 speichern.</summary>
    public static IReadOnlyList<string> Encode(string wav, double gainDb, double seconds, string output)
    {
        var limit = Math.Pow(10, PeakDb / 20);
        var fadeOut = Math.Min(0.03, seconds / 4);
        var filter = $"volume={F(gainDb)}dB,alimiter=limit={F(limit)}:level=false,afade=t=in:d=0.01,afade=t=out:st={F(seconds - fadeOut)}:d={F(fadeOut)}";
        return new[]
        {
            "-hide_banner", "-nostdin", "-loglevel", "error", "-nostats", "-i", wav, "-af", filter,
            "-c:a", "libmp3lame", "-b:a", "192k", "-ar", "48000", "-map_metadata", "-1", "-f", "mp3", "-y", output,
        };
    }
}

/// <summary>Macht aus einer kurzen Stelle eine MP3, die Discord als Soundboard-Sound annimmt.</summary>
public sealed class SoundboardExporter
{
    public async Task<SoundboardResult> RunAsync(SoundboardRequest request, CancellationToken ct)
    {
        if (request.Ranges.Count == 0 || request.Seconds < 0.05)
        {
            return SoundboardResult.Failed(L.T("In der Stelle ist nichts übrig (alles rausgeschnitten)."));
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(request.Output))!;
        var work = Path.Combine(folder, "sound-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            var wav = Path.Combine(work, "mix.wav");
            var mp3 = Path.Combine(work, "fertig.mp3");
            if (SoundboardCommand.Mix(request, wav) is not { } mix)
            {
                return SoundboardResult.Failed(Silent);
            }

            var (exit, output) = await Exporter.RunFfmpegAsync(request.FfmpegPath, mix, TimeSpan.Zero, null, ct).ConfigureAwait(false);
            if (exit != 0 || !File.Exists(wav) || SoundboardCommand.ReadLevel(output) is not { } level)
            {
                return FfmpegFailed(output, exit);
            }

            if (SoundboardCommand.GainFor(level) is not { } gain)
            {
                return SoundboardResult.Failed(Silent);
            }

            (exit, output) = await Exporter.RunFfmpegAsync(
                request.FfmpegPath, SoundboardCommand.Encode(wav, gain, request.Seconds, mp3), TimeSpan.Zero, null, ct).ConfigureAwait(false);
            if (exit != 0 || !File.Exists(mp3))
            {
                return FfmpegFailed(output, exit);
            }

            var bytes = new FileInfo(mp3).Length;
            File.Move(mp3, request.Output, overwrite: true);
            Log.Info($"Discord-Sound: {request.Seconds:0.##} s, {gain:+0.#;-0.#;0} dB, {bytes / 1024.0:0} KB");
            return new SoundboardResult(true, bytes, null);
        }
        finally
        {
            await TempFiles.DeleteFolderAsync(work).ConfigureAwait(false);
        }
    }

    private static string Silent => L.T("An dieser Stelle ist nichts zu hören. Nimm eine andere Stelle oder einen anderen Ton.");

    private static SoundboardResult FfmpegFailed(string output, int exit)
    {
        Log.Error($"Discord-Sound fehlgeschlagen (Exit {exit}): {output.Trim()}");

        // In der Ausgabe steht auch alles Mögliche über die Dateien, der Grund kommt am Ende.
        var reason = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(3);
        var text = string.Join('\n', reason);
        return SoundboardResult.Failed(text.Length > 0 ? text : L.F($"FFmpeg-Fehler {exit}"));
    }
}
