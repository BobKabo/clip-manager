using System.Buffers.Binary;
using System.Text;

namespace ClippyRekorder;

/// <summary>Prüft fertige Clips und schreibt die Namen der Tonspuren hinein.</summary>
internal static class Mp4File
{
    /// <summary>
    /// Das Inhaltsverzeichnis („moov“) wird zuletzt geschrieben. Fehlt es, weil z. B. der Datenträger voll war, lässt sich die Datei
    /// nicht abspielen, OBS meldet sie aber trotzdem als fertig.
    /// </summary>
    public static bool IsComplete(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        using var file = Open(path, FileAccess.Read);
        if (file is null)
        {
            return true; // Lässt sich gerade nicht prüfen, das heißt nicht, dass er kaputt ist
        }

        Span<byte> head = stackalloc byte[16];
        while (file.Position + 8 <= file.Length)
        {
            var start = file.Position;
            var read = file.ReadAtLeast(head, 8, throwOnEndOfStream: false);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (size == 1 && read == 16)
            {
                size = BinaryPrimitives.ReadInt64BigEndian(head[8..]);
            }

            if (size < 8 || start + size > file.Length)
            {
                return false;
            }

            if (Encoding.ASCII.GetString(head[4..8]) == "moov")
            {
                return true;
            }

            file.Position = start + size;
        }

        return false;
    }

    /// <summary>
    /// Schreibt die Namen der Tonspuren in die Datei. OBS trägt dort überall „SoundHandler“ ein, so steht in jedem Programm
    /// „Spiel“, „Mikro“ usw. Der Platz ist fest: Längere Namen als „SoundHandler“ passen nicht und werden gekürzt.
    /// Am Namen der Bildspur (<see cref="VideoName"/>) erkennt Clippy, dass die Spurnamen stimmen.
    /// </summary>
    public static void NameTracks(string path, IReadOnlyList<string> names)
    {
        using var file = Open(path, FileAccess.ReadWrite);
        if (file is null)
        {
            Log.Write("Spurnamen nicht eingetragen, die Datei ist gesperrt");
            return;
        }

        var track = 0;
        foreach (var moov in Children(file, 0, file.Length, "moov"))
        foreach (var trak in Children(file, moov.Start, moov.End, "trak"))
        foreach (var mdia in Children(file, trak.Start, trak.End, "mdia"))
        foreach (var hdlr in Children(file, mdia.Start, mdia.End, "hdlr"))
        {
            // Inhalt: 8 Byte Kopf, 4 Byte Art („soun“, „vide“), 12 Byte leer, dann der Name bis zum Null-Byte
            var content = new byte[hdlr.End - hdlr.Start];
            file.Position = hdlr.Start;
            file.ReadExactly(content);
            const int nameStart = 24;
            var kind = Encoding.ASCII.GetString(content, 8, 4);
            var name = kind == "vide" ? VideoName : kind == "soun" && track < names.Count ? names[track++] : null;
            var room = content.Length - nameStart - 1;
            if (name is null || room <= 0)
            {
                continue;
            }

            var bytes = new byte[room + 1];
            while (Encoding.UTF8.GetByteCount(name) > room)
            {
                name = name[..^1]; // Ein Umlaut braucht zwei Byte
            }

            Encoding.UTF8.GetBytes(name).CopyTo(bytes, 0);
            file.Position = hdlr.Start + nameStart;
            file.Write(bytes);
        }
    }

    public const string VideoName = "ClippyVideo";

    private static List<(long Start, long End)> Children(FileStream file, long start, long end, string type)
    {
        var found = new List<(long, long)>();
        Span<byte> head = stackalloc byte[16];
        while (start + 8 <= end)
        {
            file.Position = start;
            var read = file.ReadAtLeast(head, 8, throwOnEndOfStream: false);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var headSize = 8;
            if (size == 1 && read == 16)
            {
                size = BinaryPrimitives.ReadInt64BigEndian(head[8..]);
                headSize = 16;
            }

            if (size < headSize || start + size > end)
            {
                break;
            }

            if (Encoding.ASCII.GetString(head[4..8]) == type)
            {
                found.Add((start + headSize, start + size));
            }

            start += size;
        }

        return found;
    }

    /// <summary>Virenscanner schauen sich neue Dateien gern sofort an und sperren sie kurz.</summary>
    private static FileStream? Open(string path, FileAccess access)
    {
        for (var i = 0; i < 10; i++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, access, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }

        return null;
    }
}
