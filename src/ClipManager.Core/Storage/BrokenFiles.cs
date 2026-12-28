namespace ClipManager.Core.Storage;

/// <summary>Unlesbare eigene Dateien beiseitelegen statt sie zu überschreiben. Vielleicht lässt sich noch etwas daraus retten.</summary>
public static class BrokenFiles
{
    /// <summary>„library.db“ → „library.kaputt-2026-12-28 05-06-07.db“, eine schon vorhandene Kopie bleibt.</summary>
    /// <param name="companions">Endungen von Dateien, die dazugehören („-wal“).</param>
    /// <returns>Dort liegt sie jetzt.</returns>
    public static string SetAside(string path, DateTime now, params string[] companions)
    {
        var name = $"{Path.GetFileNameWithoutExtension(path)}.kaputt-{now:yyyy-MM-dd HH-mm-ss}";
        var target = Path.Combine(Path.GetDirectoryName(path)!, name + Path.GetExtension(path));
        for (var i = 2; File.Exists(target); i++)
        {
            target = Path.Combine(Path.GetDirectoryName(path)!, $"{name} ({i}){Path.GetExtension(path)}");
        }

        File.Move(path, target);
        foreach (var end in companions.Where(end => File.Exists(path + end)))
        {
            File.Move(path + end, target + end);
        }

        return target;
    }
}
