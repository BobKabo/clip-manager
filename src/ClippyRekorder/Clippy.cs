using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ClippyRekorder;

/// <summary>
/// Verbindung zu Clippy. Beide bleiben eigene Programme: Clippy liest eine kleine Textdatei mit dem Stand, ändert die
/// Einstellungen in <see cref="RecorderSettings"/> und meldet sich über benannte Ereignisse (<see cref="Program"/>). Das Mini-Programm für die
/// Einblendungen bekommt eine kurze Nachricht. Läuft beides nicht, nimmt der Rekorder trotzdem auf.
/// </summary>
internal static class Clippy
{
    /// <summary>Muss zu <c>RecorderStatus</c> in Clippy passen.</summary>
    private static readonly string StatusFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clippy-eyt", "rekorder.txt");

    private const string ChoosingKey = @"Local\ClippyEytRekorderTasteWaehlen";
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(5);
    private static readonly string AppPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "ClipManager.exe"));

    private static string _written = "";
    private static DateTime _writtenAt;

    /// <summary>Der Rekorder liegt in Clippys Programmordner unter „rekorder“.</summary>
    public static bool IsInstalled => File.Exists(AppPath);

    /// <param name="recorderPage">Gleich Einstellungen → Aufnahme zeigen. Läuft Clippy schon, kommt es damit nach vorne.</param>
    public static void Open(bool recorderPage = false)
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppPath, recorderPage ? "--aufnahme" : "") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Log.Write($"Clippy startet nicht: {ex.Message}");
        }
    }

    /// <summary>Schreibt den Stand, wenn er sich geändert hat, sonst alle 5 s als Lebenszeichen.</summary>
    public static void WriteStatus(Status status)
    {
        var text = status.ToText();
        if (text == _written && DateTime.UtcNow - _writtenAt < Heartbeat)
        {
            return;
        }

        try
        {
            // Erst daneben schreiben und dann tauschen: So liest Clippy nie eine halbe Datei
            Directory.CreateDirectory(Path.GetDirectoryName(StatusFile)!);
            var part = StatusFile + ".neu";
            File.WriteAllText(part, $"{text}time={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n");
            File.Move(part, StatusFile, overwrite: true);
            _written = text;
            _writtenAt = DateTime.UtcNow;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Clippy liest gerade, beim nächsten Mal klappt es
            _written = "";
        }
    }

    /// <summary>Clippy fragt gerade eine neue Clip-Taste ab. Solange gibt es diesen Namen in Windows.</summary>
    public static bool IsChoosingKey
    {
        get
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(ChoosingKey, out var handle))
                {
                    return false;
                }

                handle.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true; // Es gibt ihn, Clippy läuft nur als Administrator
            }
            catch (IOException)
            {
                return false;
            }
        }
    }

    /// <summary>Einblendung auf dem Monitor („clip“, „start“, „mic“, „micok“ oder „micoff“). Ob und wie sie aussieht, entscheidet das Mini-Programm.</summary>
    public static void Notify(string name, string? game, string? windowTitle, string path = "", int seconds = 0)
    {
        var window = FindWindow("ClippyEytMini", null);
        if (window == 0)
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes($"event={name}\ngame={game}\ntitle={windowTitle}\npath={path}\nseconds={seconds}\n");
        var memory = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            var data = new CopyData { Id = 0x434C4950, Bytes = bytes.Length, Data = memory };
            SendMessageTimeout(window, 0x4A, 0, ref data, 2, 200, out _);
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData
    {
        public nint Id;
        public int Bytes;
        public nint Data;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")]
    private static extern nint FindWindow(string className, string? title);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, ref CopyData data, uint flags, uint timeout, out nint result);
}
