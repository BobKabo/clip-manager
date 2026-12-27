namespace ClipManager.Core.Recording;

/// <summary>Namen von Programmen, die eine eigene Tonspur bekommen können. Gemerkt wird nur der Name der exe.</summary>
public static class RecorderApps
{
    /// <summary>„zen.exe“ heißt in der Auswahl „Zen“.</summary>
    public static string Label(string exe)
    {
        var name = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;
        return name.Length == 0 ? exe
            : name.Equals("msedge", StringComparison.OrdinalIgnoreCase) ? "Edge"
            : string.Concat(char.ToUpperInvariant(name[0]).ToString(), name.AsSpan(1));
    }

    /// <summary>Holt aus einem Startbefehl der Registry wie <c>"C:\Programme\Zen\zen.exe" -url</c> den Namen „zen.exe“.</summary>
    public static string? ExeOfCommand(string? command)
    {
        var end = command?.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) ?? -1;
        if (end <= 0)
        {
            return null;
        }

        var path = command![..(end + 4)];
        return path[(path.LastIndexOfAny(['\\', '/', '"']) + 1)..];
    }

    /// <summary>Jedes Programm nur einmal, nach dem angezeigten Namen sortiert.</summary>
    public static IReadOnlyList<string> Sorted(IEnumerable<string> exes) =>
        [.. exes.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Label, StringComparer.CurrentCultureIgnoreCase)];
}
