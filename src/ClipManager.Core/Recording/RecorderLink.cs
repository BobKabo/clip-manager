namespace ClipManager.Core.Recording;

public enum SignalResult
{
    Sent,
    /// <summary>Die Aufnahme läuft nicht.</summary>
    NotRunning,
    /// <summary>Die Aufnahme läuft als Administrator und Clippy nicht, dann sperrt Windows.</summary>
    Denied,
}

/// <summary>
/// Benannte Windows-Ereignisse, mit denen Clippy der eingebauten Aufnahme Bescheid gibt. Sie ist ein eigenes Programm und teilt keinen
/// Code mit Clippy, dieselben Namen stehen deshalb auch in <c>src/ClippyRekorder</c> (<c>Program.cs</c> und <c>Clippy.cs</c>).
/// </summary>
public static class RecorderLink
{
    /// <summary>Einstellungen neu lesen.</summary>
    public const string Reload = @"Local\ClippyEytRekorderNeuLaden";
    public const string SaveClip = @"Local\ClippyEytRekorderClip";
    public const string Retry = @"Local\ClippyEytRekorderNochmal";

    private const string ChoosingKeyName = @"Local\ClippyEytRekorderTasteWaehlen";

    public static SignalResult Send(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return SignalResult.NotRunning;
        }

        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var handle))
            {
                return SignalResult.NotRunning;
            }

            using (handle)
            {
                handle.Set();
                return SignalResult.Sent;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return SignalResult.Denied;
        }
        catch (IOException)
        {
            return SignalResult.NotRunning;
        }
    }

    /// <summary>
    /// Solange das Ergebnis lebt, löst die Clip-Taste nichts aus (man drückt beim Einstellen vielleicht die alte). Der Rekorder prüft nur,
    /// ob es den Namen gibt: Stürzt Clippy ab, räumt Windows ihn weg und die Taste geht wieder.
    /// </summary>
    public static IDisposable? MuteHotkey()
    {
        try
        {
            return new EventWaitHandle(false, EventResetMode.ManualReset, ChoosingKeyName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or WaitHandleCannotBeOpenedException)
        {
            return null;
        }
    }
}
