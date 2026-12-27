using System.Runtime.InteropServices;
using System.Text;
using static ClippyMini.Win32;

namespace ClippyMini;

/// <summary>
/// Startet Clippys eigene Aufnahme (<c>rekorder\ClippyRekorder.exe</c>, ein eigenes Programm ohne Fenster) und passt auf, dass sie läuft:
/// Geht sie kaputt, kommt sie von selbst wieder. Gesprochen wird über eine benannte Pipe, zurück kommen Nachrichten (<see cref="ClipManager.Core.Toast.ToastSignal"/>).
/// </summary>
internal static unsafe class Recorder
{
    /// <summary>Rückgabewerte der Aufnahme: „gleich nochmal starten“ und „läuft schon“.</summary>
    private const int ExitRestart = 10, ExitRunning = 3;

    private static readonly uint[] RetryMs = [2000, 5000, 15000, 60000];

    private static IntPtr _process, _wait, _window;
    private static uint _doneMessage;
    private static int _failures;
    private static long _started;

    private static string Exe => Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "rekorder", "ClippyRekorder.exe");

    /// <summary>Die Aufnahme soll laufen.</summary>
    public static bool Wanted { get; private set; }

    /// <summary>Letzter gemeldeter Stand (capturing, idle, paused …) und das Spiel dazu.</summary>
    public static (string Name, string Game, string Error) State { get; set; } = ("", "", "");

    /// <param name="doneMessage">Diese Nachricht bekommt das Fenster, wenn sich die Aufnahme beendet hat.</param>
    /// <returns>Wie <see cref="Launch"/>.</returns>
    public static uint Start(IntPtr window, uint doneMessage)
    {
        (Wanted, _window, _doneMessage) = (true, window, doneMessage);
        _failures = 0;
        return Launch();
    }

    /// <summary>Beendet die Aufnahme. Ein Clip, der gerade geschrieben wird, wird noch fertig, darauf wartet hier aber niemand.</summary>
    public static void Stop()
    {
        Wanted = false;
        State = ("", "", "");
        Send("""{"cmd":"quit"}""");
        Release();
    }

    /// <returns>0 = läuft, sonst in so vielen Millisekunden nochmal versuchen.</returns>
    public static uint Launch()
    {
        if (!Wanted || _process != IntPtr.Zero)
        {
            return 0;
        }

        if (!File.Exists(Exe))
        {
            Log.Write("Aufnahme fehlt: " + Exe);
            State = ("failed", "", "Das Aufnahme-Programm fehlt. Installier Clippy bitte neu.");
            return 0;
        }

        var info = new StartupInfo { Size = (uint)sizeof(StartupInfo) };
        ProcessInfo process;
        var line = $"\"{Exe}\"\0".ToCharArray();
        fixed (char* p = line)
        {
            // 0x08000000 = ohne Konsole, 0x20 = normale Priorität
            if (CreateProcessW(Exe, p, IntPtr.Zero, IntPtr.Zero, 0, 0x08000020, IntPtr.Zero, Path.GetDirectoryName(Exe), &info, &process) == 0)
            {
                Log.Write($"Aufnahme startet nicht: {Marshal.GetLastPInvokeError()}");
                State = ("failed", "", "Das Aufnahme-Programm lässt sich nicht starten. Blockiert es vielleicht der Virenschutz?");
                return Retry();
            }
        }

        CloseHandle(process.Thread);
        _process = process.Process;
        _started = Environment.TickCount64;
        IntPtr wait;
        RegisterWaitForSingleObject(&wait, _process, &OnExit, IntPtr.Zero, 0xFFFFFFFF, 8);
        _wait = wait;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void OnExit(IntPtr context, byte timedOut) => PostMessageW(_window, _doneMessage, 0, 0);

    /// <summary>Die Aufnahme hat sich beendet. Ergebnis: in so vielen Millisekunden neu starten, 0 = gar nicht.</summary>
    public static uint Ended()
    {
        if (_process == IntPtr.Zero)
        {
            return 0;
        }

        uint code;
        GetExitCodeProcess(_process, &code);
        Release();
        if (!Wanted)
        {
            return 0;
        }

        if (code == ExitRestart)
        {
            return 1;
        }

        if (code == ExitRunning)
        {
            // Übrig von einem früheren Mini-Programm. Sobald sie weg ist, übernimmt wieder unsere
            return 20000;
        }

        Log.Write($"Aufnahme beendet, Code 0x{code:X}");
        State = ("failed", "", State.Error.Length > 0 ? State.Error : "Die Aufnahme hat sich beendet und startet gleich neu.");
        return Retry();
    }

    private static uint Retry()
    {
        if (Environment.TickCount64 - _started > 120000)
        {
            _failures = 0;
        }

        return RetryMs[Math.Min(_failures++, RetryMs.Length - 1)];
    }

    /// <summary>Lief sie öfter hintereinander nicht an? Dann soll es der Nutzer einmal erfahren.</summary>
    public static bool IsBroken => _failures == 3;

    private static void Release()
    {
        if (_process != IntPtr.Zero)
        {
            UnregisterWaitEx(_wait, IntPtr.Zero);
            CloseHandle(_process);
            (_process, _wait) = (IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Befehl an die Aufnahme (JSON-Zeile). Eine Antwort braucht hier niemand.</summary>
    public static bool Send(string line)
    {
        var pipe = CreateFileW(@"\\.\pipe\ClippyRekorder", 0x40000000 | 0x80000000, 0, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (pipe == new IntPtr(-1))
        {
            return false;
        }

        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        uint written;
        fixed (byte* data = bytes)
        {
            WriteFile(pipe, data, (uint)bytes.Length, &written, IntPtr.Zero);
        }

        CloseHandle(pipe);
        return written == bytes.Length;
    }

    /// <summary>So steht es im Menü und am Symbol neben der Uhr.</summary>
    public static string Describe() => State.Name switch
    {
        "capturing" when State.Game.Length > 0 => $"Nimmt {State.Game} auf",
        "capturing" => "Nimmt den Bildschirm auf",
        "ending" => "Spiel ist zu, letzter Clip geht noch",
        "idle" => "Wartet auf ein Spiel",
        "paused" => "Aufnahme pausiert",
        "obs" => "Pausiert, solange OBS läuft",
        "failed" => "Aufnahme geht gerade nicht",
        _ => "Aufnahme startet …",
    };
}
