namespace ClipManager.Core.Export;

/// <summary>Passt das GIF voraussichtlich in Discord?</summary>
public enum GifFit
{
    Fits,

    /// <summary>Passt, aber knapp (über 80 % vom Limit).</summary>
    Tight,
    TooBig,
}

/// <summary>
/// Vorschau auf das GIF, bevor es gemacht wird: Size = damit wird es voraussichtlich gerechnet, Bytes = geschätzte
/// Dateigröße, Share = Anteil vom Limit (über 1 = zu groß), Shrunk = Clippy muss es dafür kleiner machen als gewählt.
/// </summary>
public sealed record GifEstimate(GifAttempt Size, long Bytes, double Share, GifFit Fit, bool Shrunk)
{
    /// <summary>Ab diesem Anteil vom Limit gilt es als knapp.</summary>
    public const double TightShare = 0.8;

    /// <param name="seconds">Länge des fertigen GIFs (ohne Hin und zurück).</param>
    /// <param name="limitMb">Upload-Limit der Discord-Stufe (mehr als 20 MB zeigt Discord nicht als Bild).</param>
    /// <param name="fitDiscord">Darf Clippy es kleiner machen, damit es passt?</param>
    /// <param name="correction">Wie viel größer oder kleiner als geschätzt das letzte GIF aus diesem Clip wurde (1 = wie geschätzt).</param>
    public static GifEstimate For(
        GifOptions options,
        int sourceWidth,
        int sourceHeight,
        double sourceFps,
        double seconds,
        double limitMb,
        bool fitDiscord,
        double correction = 1)
    {
        var target = GifPlanner.TargetBytes(limitMb);
        var size = GifPlanner.Initial(options, sourceWidth, sourceHeight, sourceFps);
        long Bytes(GifAttempt attempt) => (long)(GifPlanner.EstimateBytes(attempt, seconds, options.Format, options.Boomerang) * correction);

        var bytes = Bytes(size);
        var shrunk = false;
        if (fitDiscord)
        {
            for (var n = 1; n < GifPlanner.MaxAttempts && bytes > target; n++)
            {
                var next = GifPlanner.Shrink(size, 0.98 * target / bytes, options.Format);
                if (next == size)
                {
                    break; // kleiner geht nicht
                }

                (size, bytes, shrunk) = (next, Bytes(next), true);
            }
        }

        var share = bytes / (LimitMb(limitMb) * 1024 * 1024);
        var fit = share > 1 ? GifFit.TooBig : share > TightShare && !shrunk ? GifFit.Tight : GifFit.Fits;
        return new GifEstimate(size, bytes, share, fit, shrunk);
    }

    /// <summary>Bis zu dieser Größe zeigt Discord das GIF an: Limit der Stufe, höchstens 20 MB.</summary>
    public static double LimitMb(double tierLimitMb) => Math.Min(tierLimitMb, GifPlanner.DiscordImageMb);

    /// <summary>
    /// Neue <c>correction</c> nach einem fertigen GIF: echte Größe geteilt durch die Schätzung für genau diese Größe
    /// (gedeckelt, damit ein Standbild als GIF nicht alle weiteren Schätzungen verdirbt).
    /// </summary>
    public static double Correct(GifAttempt size, long bytes, double seconds, GifOptions options)
    {
        var guess = GifPlanner.EstimateBytes(size, seconds, options.Format, options.Boomerang);
        return guess > 0 && bytes > 0 ? Math.Clamp((double)bytes / guess, 0.2, 4) : 1;
    }
}
