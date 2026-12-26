using ClipManager.Core.Toast;

namespace ClippyMini;

/// <summary>Kleines Fehler-Protokoll neben dem von Clippy (%LocalAppData%\Clippy-eyt\mini-log.txt).</summary>
internal static class Log
{
    private const long MaxBytes = 64 * 1024;

    public static void Write(string text)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.DataFolder);
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "mini-log.txt");
            if (File.Exists(file) && new FileInfo(file).Length > MaxBytes)
            {
                File.Delete(file);
            }

            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}\r\n");
        }
        catch (Exception)
        {
            // Protokoll ist nie wichtig genug, um etwas abzubrechen
        }
    }
}
