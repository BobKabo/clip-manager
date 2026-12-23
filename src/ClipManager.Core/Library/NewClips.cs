namespace ClipManager.Core.Library;

/// <summary>Welche Clips als "neu" (noch nicht angeschaut) markiert werden.</summary>
public static class NewClips
{
    public static bool IsNew(ClipFile clip, DateTime? since, IReadOnlySet<string> seen) =>
        since is { } start && clip.ModifiedUtc > start && !seen.Contains(clip.Path);

    /// <summary>
    /// Clips, die auch dann noch neu wären, wenn ab jetzt gezählt wird: Datei-Datum liegt in der Zukunft
    /// (falsch gehende Uhr). Die müssen beim „Alle als gelesen markieren“ einzeln gemerkt werden.
    /// </summary>
    public static List<string> StillNewAt(IEnumerable<ClipFile> clips, DateTime since, IReadOnlySet<string> seen) =>
        clips.Where(c => IsNew(c, since, seen)).Select(c => c.Path).ToList();
}
