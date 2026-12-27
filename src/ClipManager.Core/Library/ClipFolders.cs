namespace ClipManager.Core.Library;

/// <summary>Ein Clip-Ordner oder ein Unterordner davon in der Auswahl der Bibliothek.</summary>
/// <param name="Path">Pfad ohne Strich am Ende (siehe <see cref="ClipFolders.Normalize"/>).</param>
/// <param name="Parent">Pfad des Ordners darüber, null bei einem Clip-Ordner aus den Einstellungen.</param>
/// <param name="Depth">0 = Clip-Ordner, 1 = Unterordner, 2 = Unterordner davon …</param>
/// <param name="Count">Clips in diesem Ordner samt allen Unterordnern.</param>
public sealed record ClipFolderNode(string Path, string Name, string? Parent, int Depth, int Count, bool HasChildren);

/// <summary>Clip-Ordner mit ihren Unterordnern: auflisten, zählen und prüfen, ob ein Clip drin liegt.</summary>
public static class ClipFolders
{
    /// <summary>Einheitliche Schreibweise zum Vergleichen: Windows-Striche, keiner am Ende.</summary>
    public static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');

    /// <summary>
    /// Liegt der Clip in diesem Ordner (oder einem Unterordner davon)? Ist ein Unterordner selbst als Clip-Ordner
    /// eingetragen und kommt der Clip von dort, zählt er nur dort.
    /// </summary>
    public static bool Contains(string folder, ClipFile clip)
    {
        var wanted = Normalize(folder);
        var root = Normalize(clip.RootFolder);
        return Same(root, wanted) || (IsBelow(clip.Path, wanted) && !IsBelow(root, wanted));
    }

    /// <summary>
    /// Clip-Ordner in ihrer Reihenfolge, darunter jeweils die Unterordner nach Name. Unterordner ohne Clips fehlen,
    /// Clip-Ordner stehen immer drin.
    /// </summary>
    public static IReadOnlyList<ClipFolderNode> Tree(IEnumerable<ClipFile> clips, IEnumerable<string> clipFolders)
    {
        var roots = clipFolders.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var counts = roots.ToDictionary(r => r, _ => 0, StringComparer.OrdinalIgnoreCase);
        var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var clip in clips)
        {
            var root = Normalize(clip.RootFolder);
            if (!counts.ContainsKey(root))
            {
                continue;
            }

            // Vom Ordner der Datei nach oben bis zum Clip-Ordner, jeder dazwischen zählt den Clip mit.
            var folder = ParentOf(Normalize(clip.Path));
            while (folder != null && IsBelow(folder, root))
            {
                var parent = ParentOf(folder);
                if (counts.TryGetValue(folder, out var count))
                {
                    counts[folder] = count + 1;
                }
                else
                {
                    counts[folder] = 1;
                    if (!children.TryGetValue(parent!, out var list))
                    {
                        children[parent!] = list = new List<string>();
                    }

                    list.Add(folder);
                }

                folder = parent;
            }

            counts[root]++;
        }

        var result = new List<ClipFolderNode>();
        void Add(string path, string? parent, int depth)
        {
            var below = children.GetValueOrDefault(path);
            result.Add(new ClipFolderNode(path, NameOf(path), parent, depth, counts[path], below != null));
            foreach (var child in (below ?? new List<string>()).OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase))
            {
                Add(child, path, depth + 1);
            }
        }

        foreach (var root in roots)
        {
            Add(root, null, 0);
        }

        return result;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool IsBelow(string path, string folder) =>
        Normalize(path).StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);

    private static string? ParentOf(string path) => path.LastIndexOf('\\') is var i and > 0 ? path[..i] : null;

    private static string NameOf(string path) => path[(path.LastIndexOf('\\') + 1)..] is { Length: > 0 } name ? name : path;
}
