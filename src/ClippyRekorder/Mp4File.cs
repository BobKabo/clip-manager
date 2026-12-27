using System.Buffers.Binary;
using System.Text;

namespace ClippyRekorder;

/// <summary>Prüft fertige Clips. Von eyt (GPL-2.0).</summary>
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

        using var file = Open(path);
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

    /// <summary>Virenscanner schauen sich neue Dateien gern sofort an und sperren sie kurz.</summary>
    private static FileStream? Open(string path)
    {
        for (var i = 0; i < 10; i++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }

        return null;
    }
}
