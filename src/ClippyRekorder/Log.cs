namespace ClippyRekorder;

/// <summary>Protokoll des letzten Starts, damit man bei Problemen etwas zum Weiterschicken hat.</summary>
internal static class Log
{
    private static readonly Lock Gate = new();

    public static string FilePath { get; } = Path.Combine(RecorderSettings.DataFolder, "protokoll.txt");

    public static void Start()
    {
        Directory.CreateDirectory(RecorderSettings.DataFolder);
        File.WriteAllText(FilePath, "");
    }

    /// <summary>Wird auch von OBS-Threads gerufen, darf also nie eine Ausnahme werfen.</summary>
    public static void Write(string text)
    {
        lock (Gate)
        {
            try
            {
                File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} {text.TrimEnd()}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ohne Protokoll weiter
            }
        }
    }
}
