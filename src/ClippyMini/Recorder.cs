using System.Runtime.InteropServices;
using System.Text;
using ClipManager.Core.Toast;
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
    private static int _failures, _busy, _silent;
    private static long _started;
    private static DateTime _alive;

    // Mit Adminrechten startet eine Windows-Aufgabe die Aufnahme. Das Programm selbst dürfen wir dann nicht anfassen, nur nachsehen, ob es da ist
    private static bool _viaTask, _seen, _taskFailed, _pauseAgain;

    /// <summary>Das Programm fehlt, steht schon im Protokoll.</summary>
    private static bool _missing;

    /// <summary>So lange darf die Aufgabe brauchen, bis die Aufnahme da ist.</summary>
    private const int TaskStartMs = 15000;

    /// <summary>Dort schreibt die Aufnahme alle paar Sekunden, dass sie noch lebt.</summary>
    private static readonly string StatusFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppIdentity.DataFolder, "aufnahme-stand.txt");

    private static string Exe => Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "rekorder", "ClippyRekorder.exe");

    /// <summary>Die Aufnahme soll laufen.</summary>
    public static bool Wanted { get; private set; }

    /// <summary>Letzter gemeldeter Stand (capturing, idle, paused …) und das Spiel dazu.</summary>
    public static (string Name, string Game, string Error, string NoPicture) State { get; set; } = ("", "", "", "");

    /// <param name="doneMessage">Diese Nachricht bekommt das Fenster, wenn sich die Aufnahme beendet hat.</param>
    /// <returns>Wie <see cref="Launch"/>.</returns>
    public static uint Start(IntPtr window, uint doneMessage)
    {
        (Wanted, _window, _doneMessage) = (true, window, doneMessage);
        (_failures, _busy, _taskFailed) = (0, 0, false);
        return Launch();
    }

    /// <summary>Beendet die Aufnahme. Ein Clip, der gerade geschrieben wird, wird noch fertig, darauf wartet hier aber niemand.</summary>
    public static void Stop()
    {
        Wanted = false;
        State = ("", "", "", "");
        _pauseAgain = false;
        var quit = OpenEventW(0x2, 0, "Local\\ClippyEytRekorderBeenden");
        if (quit != IntPtr.Zero)
        {
            SetEvent(quit);
            CloseHandle(quit);
        }
        else
        {
            // Läuft vielleicht als Administrator
            Send("""{"cmd":"quit"}""");
        }

        Release();
    }

    /// <summary>
    /// Alle 30 Sekunden: Lebt sie noch? Hängt sie im Grafiktreiber fest, merkt das sonst niemand, bis der wichtige Clip fehlt. Verglichen wird nur,
    /// ob sich die Datei seit dem letzten Mal geändert hat, so stört es nicht, wenn der PC geschlafen hat.
    /// </summary>
    public static void CheckAlive()
    {
        if (_process == IntPtr.Zero && !(_viaTask && _seen))
        {
            return;
        }

        var written = File.GetLastWriteTimeUtc(StatusFile);
        _silent = written == _alive ? _silent + 1 : 0;
        _alive = written;
        if (_silent >= 3)
        {
            Log.Write("Die Aufnahme antwortet nicht mehr und wird neu gestartet");
            _silent = 0;
            if (_viaTask)
            {
                Schedule("/End");
            }
            else
            {
                TerminateProcess(_process, 1);
            }
        }
    }

    /// <returns>0 = läuft, sonst in so vielen Millisekunden nochmal versuchen.</returns>
    public static uint Launch()
    {
        if (!Wanted || _process != IntPtr.Zero || _viaTask)
        {
            return 0;
        }

        // Ein Fehlschlag überschreibt gleich den Stand, die Pause soll ihn überleben
        _pauseAgain |= State.Name == "paused";

        if (!File.Exists(Exe))
        {
            // Vielleicht holt es der Virenscanner oder ein laufendes Update gleich zurück: weiter nachsehen
            if (!_missing)
            {
                Log.Write("Aufnahme fehlt: " + Exe);
            }

            _missing = true;
            State = ("failed", "", L.T("Das Aufnahme-Programm fehlt. Installier Clippy bitte neu."), "");
            return Retry();
        }

        _missing = false;

        // Nach einem Update ist die Kopie mit Adminrechten vielleicht zu alt, dann geht es normal weiter, bis man in Clippy einmal bestätigt hat
        if (!_taskFailed && ToastConfig.Load(ToastConfig.DefaultPath).RecordingAdmin && RecorderAdmin.IsReady(Path.GetDirectoryName(Exe)!) && LaunchTask())
        {
            return 0;
        }

        var info = new StartupInfo { Size = (uint)sizeof(StartupInfo) };
        ProcessInfo process;

        // Nach einem Neustart soll sie nicht von selbst wieder loslegen, wenn man sie angehalten hatte
        var line = $"\"{Exe}\"{(_pauseAgain ? " --pausiert" : "")}\0".ToCharArray();
        fixed (char* p = line)
        {
            // 0x08000000 = ohne Konsole, 0x20 = normale Priorität
            if (CreateProcessW(Exe, p, IntPtr.Zero, IntPtr.Zero, 0, 0x08000020, IntPtr.Zero, Path.GetDirectoryName(Exe), &info, &process) == 0)
            {
                Log.Write($"Aufnahme startet nicht: {Marshal.GetLastPInvokeError()}");
                State = ("failed", "", L.T("Das Aufnahme-Programm lässt sich nicht starten. Blockiert es vielleicht der Virenschutz?"), "");
                return Retry();
            }
        }

        CloseHandle(process.Thread);
        _process = process.Process;
        (_started, _silent) = (Environment.TickCount64, 0);
        IntPtr wait;
        RegisterWaitForSingleObject(&wait, _process, &OnExit, IntPtr.Zero, 0xFFFFFFFF, 8);
        _wait = wait;
        return 0;
    }

    /// <summary>Läuft über die Aufgabe, <see cref="Watch"/> muss regelmäßig nachsehen.</summary>
    public static bool ViaTask => _viaTask;

    private static bool LaunchTask()
    {
        // Noch eine von vorher da? Dann einfach die weiter beobachten
        if (!IsRunning() && !Schedule("/Run"))
        {
            _taskFailed = true;
            return false;
        }

        (_viaTask, _seen, _silent, _started) = (true, false, 0, Environment.TickCount64);
        return true;
    }

    /// <summary>Alle paar Sekunden, solange <see cref="ViaTask"/>: Ist die Aufnahme mit Adminrechten noch da?</summary>
    /// <returns>Wie <see cref="Launch"/>.</returns>
    public static uint Watch()
    {
        if (!_viaTask)
        {
            return 0;
        }

        if (IsRunning())
        {
            _seen = true;
            return 0;
        }

        if (!_seen && Environment.TickCount64 - _started < TaskStartMs)
        {
            return 0;
        }

        _viaTask = false;
        if (!_seen)
        {
            Log.Write("Die Aufnahme mit Adminrechten ist nicht gestartet, dann eben normal");
            _taskFailed = true;
            return Launch();
        }

        if (!Wanted)
        {
            return 0;
        }

        Log.Write("Aufnahme mit Adminrechten beendet");
        ForgetFailures();
        return Retry();
    }

    /// <summary>Nach einem Neustart mit Adminrechten soll sie nicht von selbst loslegen, wenn man sie angehalten hatte.</summary>
    public static void StateChanged()
    {
        // Wer sich meldet, ist auch gestartet, selbst wenn sie gleich danach abstürzt
        _seen = true;
        if (_pauseAgain && State.Name != "paused")
        {
            Send("""{"cmd":"pause","on":true}""");
        }

        _pauseAgain = false;
    }

    private static bool IsRunning()
    {
        var mutex = OpenMutexW(0x100000, 0, "Local\\ClippyEytRekorder");
        if (mutex == IntPtr.Zero)
        {
            return Marshal.GetLastPInvokeError() == 5; // gibt es, gehört aber einem Programm mit mehr Rechten
        }

        CloseHandle(mutex);
        return true;
    }

    private static bool Schedule(string action)
    {
        var exe = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        var info = new StartupInfo { Size = (uint)sizeof(StartupInfo) };
        ProcessInfo process;
        fixed (char* line = $"\"{exe}\" {action} /TN \"{RecorderAdmin.TaskName(User)}\"\0".ToCharArray())
        {
            if (CreateProcessW(exe, line, IntPtr.Zero, IntPtr.Zero, 0, 0x08000000, IntPtr.Zero, null, &info, &process) == 0)
            {
                Log.Write($"schtasks {action} startet nicht: {Marshal.GetLastPInvokeError()}");
                return false;
            }
        }

        // Dauert normalerweise unter einer Zehntelsekunde
        uint code = 1;
        if (WaitForSingleObject(process.Process, 5000) == 0)
        {
            GetExitCodeProcess(process.Process, &code);
        }

        CloseHandle(process.Thread);
        CloseHandle(process.Process);
        if (code != 0)
        {
            Log.Write($"schtasks {action}: Code {code}");
        }

        return code == 0;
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
            // Übrig von einem früheren Mini-Programm, oder gerade aus- und wieder eingeschaltet und die alte schreibt noch ihren Clip fertig.
            // Sobald sie weg ist, übernimmt unsere
            return _busy++ < 5 ? 2000u : 20000u;
        }

        _busy = 0;

        Log.Write($"Aufnahme beendet, Code 0x{code:X}");
        ForgetFailures();
        if (!File.Exists(Exe))
        {
            // Der Grund steht schon fest, den soll man nicht erst beim nächsten Versuch erfahren
            return Launch();
        }

        if (State.Name == "paused")
        {
            return Retry();
        }

        State = ("failed", "", State.Error.Length > 0 ? State.Error : L.T("Die Aufnahme hat sich beendet und startet gleich neu."), "");
        return Retry();
    }

    /// <summary>
    /// Lief sie eine Weile, war es kein Fehlstart. Nur aufrufen, wenn sie wirklich lief: Sonst zählt es nie bis <see cref="IsBroken"/>, und
    /// niemand erfährt davon.
    /// </summary>
    private static void ForgetFailures()
    {
        if (Environment.TickCount64 - _started > 120000)
        {
            _failures = 0;
        }
    }

    private static uint Retry() => RetryMs[Math.Min(_failures++, RetryMs.Length - 1)];

    /// <summary>Lief sie öfter hintereinander nicht an? Dann soll es der Nutzer einmal erfahren.</summary>
    public static bool IsBroken => _failures == 3;

    private static void Release()
    {
        _viaTask = false;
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
        // 0x110000: Die andere Seite darf sehen, wer wir sind, aber nichts in unserem Namen tun
        var pipe = CreateFileW(PipeName, 0x40000000 | 0x80000000, 0, IntPtr.Zero, 3, 0x110000, IntPtr.Zero);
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

    /// <summary>Kennung (SID) des angemeldeten Benutzers.</summary>
    private static readonly string User = ReadUser();

    /// <summary>Die Pipe heißt für jeden Benutzer und jede Anmeldung anders.</summary>
    private static readonly string PipeName = ReadPipeName();

    private static string ReadPipeName()
    {
        uint session = 0;
        ProcessIdToSessionId(GetCurrentProcessId(), &session);
        return $@"\\.\pipe\ClippyEytRekorder-{session}-{User}";
    }

    private static string ReadUser()
    {
        uint needed;
        var user = "";
        IntPtr token;
        if (OpenProcessToken(GetCurrentProcess(), 0x8, &token) != 0)
        {
            // TokenUser: ein Zeiger auf die Kennung, dahinter liegt sie selbst
            var data = stackalloc byte[256];
            char* text;
            if (GetTokenInformation(token, 1, data, 256, &needed) != 0 && ConvertSidToStringSidW(*(IntPtr*)data, &text) != 0)
            {
                user = new string(text);
                LocalFree((IntPtr)text);
            }

            CloseHandle(token);
        }

        return user;
    }

    /// <summary>Ein Spiel läuft, aber es ist nicht im Bild (Anti-Cheat, läuft als Administrator).</summary>
    public static bool HasNoPicture => State.Name is "idle" or "capturing" && State.NoPicture.Length > 0;

    /// <summary>So steht es im Menü und am Symbol neben der Uhr.</summary>
    public static string Describe() => State.Name switch
    {
        "idle" when HasNoPicture => L.F($"Kein Bild von {State.NoPicture}"),
        "capturing" when HasNoPicture => L.F($"Nimmt den Desktop auf, kein Bild von {State.NoPicture}"),
        "capturing" when State.Game.Length > 0 => L.F($"Nimmt {State.Game} auf"),
        "capturing" => L.T("Nimmt den Desktop auf"),
        "ending" => L.T("Spiel ist zu, letzter Clip geht noch"),
        "idle" => L.T("Wartet auf ein Spiel"),
        "paused" => L.T("Aufnahme pausiert"),
        "obs" => L.T("Pausiert, solange OBS läuft"),
        "failed" => L.T("Aufnahme geht gerade nicht"),
        _ => L.T("Aufnahme startet …"),
    };
}
