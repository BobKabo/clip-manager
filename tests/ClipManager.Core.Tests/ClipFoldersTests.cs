using ClipManager.Core.Library;

namespace ClipManager.Core.Tests;

public class ClipFoldersTests
{
    private const string Steel = @"F:\Steelseries Clips";
    private const string Obs = @"F:\OBS Clips";

    private static ClipFile Clip(string path, string root) => new(path, root, 1, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

    private static readonly ClipFile[] Clips =
    {
        Clip(Obs + @"\a.mp4", Obs),
        Clip(Steel + @"\oben.mp4", Steel),
        Clip(Steel + @"\Valorant\b.mp4", Steel),
        Clip(Steel + @"\Valorant\Ranked\c.mp4", Steel),
        Clip(Steel + @"\Among Us\d.mp4", Steel),
        Clip(Steel + @"\Valorant 2\e.mp4", Steel),
    };

    private static string[] Filter(string folder, params ClipFile[] clips) =>
        LibraryQuery.Apply(clips, new LibraryFilter(Folder: folder, Sort: ClipSort.Name), new HashSet<string>(), new Dictionary<string, TimeSpan>())
            .Select(c => c.Path[(c.Path.LastIndexOf('\\') + 1)..]).ToArray();

    [Fact]
    public void Liste_ZeigtUnterordnerMitAnzahl()
    {
        var tree = ClipFolders.Tree(Clips, new[] { Obs, Steel + @"\", @"F:\Leer" });

        Assert.Equal(
            new[] { "0 OBS Clips 1", "0 Steelseries Clips 5", "1 Among Us 1", "1 Valorant 2", "2 Ranked 1", "1 Valorant 2 1", "0 Leer 0" },
            tree.Select(n => $"{n.Depth} {n.Name} {n.Count}"));
        Assert.Equal(new[] { "Steelseries Clips", "Valorant" }, tree.Where(n => n.HasChildren).Select(n => n.Name));
        Assert.Equal(Steel + @"\Valorant", tree.Single(n => n.Name == "Ranked").Parent);
    }

    [Fact]
    public void Filter_NimmtNurDenGewaehltenUnterordner()
    {
        Assert.Equal(new[] { "b.mp4", "c.mp4" }, Filter(Steel + @"\valorant", Clips));
        Assert.Equal(new[] { "c.mp4" }, Filter(Steel + @"\Valorant\Ranked", Clips));
        Assert.Equal(5, Filter(Steel, Clips).Length);
        Assert.Equal(new[] { "a.mp4" }, Filter(Obs + @"\", Clips));
    }

    /// <summary>Anzahl in der Liste und Treffer beim Auswählen müssen immer gleich sein, auch bei Clip-Ordnern ineinander.</summary>
    [Fact]
    public void Anzahl_PasstZumFilter_AuchBeiVerschachteltenClipOrdnern()
    {
        const string inner = Steel + @"\Valorant";
        var vonAussen = Clips;
        var vonInnen = Clips.Select(c => c.Path.StartsWith(inner + @"\") ? c with { RootFolder = inner } : c).ToArray();

        foreach (var clips in new[] { vonAussen, vonInnen })
        {
            var tree = ClipFolders.Tree(clips, new[] { inner, Steel, Obs });
            Assert.Equal(tree.Count, tree.Select(n => n.Path).Distinct().Count());
            Assert.All(tree, n => Assert.Equal(n.Count, clips.Count(c => ClipFolders.Contains(n.Path, c))));
            Assert.Equal(2, tree.Single(n => n.Path == inner).Count);
        }
    }

    [Fact]
    public void GanzesLaufwerkAlsClipOrdner()
    {
        var clips = new[] { Clip(@"F:\x.mp4", @"F:\"), Clip(@"F:\Spiele\y.mp4", @"F:\") };
        var tree = ClipFolders.Tree(clips, new[] { @"F:\" });

        Assert.Equal(new[] { "F: 2", "Spiele 1" }, tree.Select(n => $"{n.Name} {n.Count}"));
        Assert.Equal(new[] { "y.mp4" }, Filter(tree[1].Path, clips));
    }
}
