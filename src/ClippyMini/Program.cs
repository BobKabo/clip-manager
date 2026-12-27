using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using ClipManager.Core.Toast;
using static ClippyMini.Win32;

namespace ClippyMini;

/// <summary>
/// Clippys Mini-Programm im Tray. Wartet auf Nachrichten der Aufnahme („Clip gespeichert“, „Spiel gestartet“, „Mikro ist still“) und
/// zeigt dann kurz die Einblendung. Dazwischen schläft es komplett (kein Abfragen im Takt, 0 % CPU), alles fürs Zeichnen wird erst dann geladen
/// und danach wieder weggeworfen.
/// Aufruf: ohne alles = starten, <c>--beenden</c> = das laufende beenden (Update, Installer), <c>--einmal</c> = nur für einen
/// Test aus den Einstellungen, danach geht es wieder zu (Einblendung ist noch ausgeschaltet).
/// </summary>
internal static unsafe class Program
{
    private const uint MsgTray = WmApp + 1, MsgShow = WmApp + 2, MsgPicture = WmApp + 3;
    private const nuint TimerTray = 1, TimerMenu = 2, TimerOnce = 3, TimerMic = 4;
    private const int CmdOpen = 1, CmdTest = 2, CmdShow = 3, CmdAutostart = 4, CmdQuit = 5;

    /// <summary>So lange wartet das Design „Vorschaubild“ höchstens auf sein Bild, bevor es losgeht.</summary>
    private const double PictureWait = 1.2;

    private const double FrameSeconds = 1 / 60.0;

    /// <summary>So lange nach der letzten Meldung gilt „Mikro still“ noch (die Aufnahme meldet sich alle 10 s, außer sie ist abgestürzt).</summary>
    private const uint MicSignalTimeout = 40000;

    private static readonly List<Popup> Popups = [];

    /// <summary>Kleines Symbol nach der Mikro-Warnung. Steht still, die Schleife unten hat damit nichts zu tun.</summary>
    private static readonly List<Popup> Symbol = [];

    /// <summary>Was nach der laufenden Einblendung noch kommt (nur beim Testen der Mikro-Warnung).</summary>
    private static readonly Queue<string> Next = new();

    /// <summary>„Recording: Spiel“ wartet, bis die laufende Einblendung fertig ist. Bleibt auch nach einem Clip dazwischen, denn das Skript meldet es nur einmal.</summary>
    private static ToastSignal? _nextStart;
    private static readonly Stopwatch Clock = new();
    private static IntPtr _window, _icon, _frameTimer;
    private static uint _taskbarCreated;
    private static int _trayTries;
    private static long _lastClip, _lastStart;
    private static string _lastGame = "";
    private static ToastGraphics? _graphics;
    private static ToastImage? _logo, _shot;
    private static ClipPicture? _picture;

    /// <summary>Angekommen, aber noch nicht dran. Clip und Mikro können sich gleichzeitig melden.</summary>
    private static readonly Queue<ToastSignal> Waiting = new();
    private static double _duration;
    private static bool _waitingForPicture, _once, _micWarned;
    private static string _micTitle = "", _symbolLook = "";
    private static int _pictureNumber;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            return args.Contains("--beenden") ? StopRunning() : Run(args.Contains("--einmal"));
        }
        catch (Exception ex)
        {
            Log.Write("Abgebrochen: " + ex);
            return 1;
        }
    }

    private static int StopRunning()
    {
        var running = FindWindowW(ToastSignal.WindowClass, null);
        if (running == IntPtr.Zero)
        {
            return 0;
        }

        uint pid;
        GetWindowThreadProcessId(running, &pid);
        var process = OpenProcess(0x100000, 0, pid);
        PostMessageW(running, WmClose, 0, 0);
        var ok = process == IntPtr.Zero || WaitForSingleObject(process, 5000) == 0;
        if (process != IntPtr.Zero)
        {
            CloseHandle(process);
        }

        return ok ? 0 : 2;
    }

    /// <summary>Clippy schreibt seine Sprache neben die Einstellungen der Einblendung.</summary>
    private static void ReadLanguage()
    {
        try
        {
            L.Set(File.ReadAllText(Path.Combine(Path.GetDirectoryName(ToastConfig.DefaultPath)!, L.FileName)).Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Clippy lief mit dieser Version noch nicht: Deutsch
        }
    }

    private static int Run(bool once)
    {
        if (!once && !ToastConfig.Load(ToastConfig.DefaultPath).Active)
        {
            return 0; // ausgeschaltet, nur der Autostart-Eintrag war noch da
        }

        ReadLanguage();
        _once = once;
        for (var i = 0; ; i++)
        {
            var mutex = CreateMutexW(IntPtr.Zero, 0, AppIdentity.MiniMutex);
            if (Marshal.GetLastPInvokeError() != 183)
            {
                break;
            }

            // Läuft schon. Ohne Fenster macht das andere gerade zu (oder startet erst): kurz abwarten
            if (i >= 60 || FindWindowW(ToastSignal.WindowClass, null) != IntPtr.Zero)
            {
                return 0;
            }

            CloseHandle(mutex);
            Thread.Sleep(50);
        }

        // Echte Pixel auf jedem Monitor, sonst wäre die Einblendung bei 125 % Skalierung unscharf und verrutscht
        SetProcessDpiAwarenessContext(-4);
        Register(ToastSignal.WindowClass, &WndProc);
        Register(Popup.ClassName, &PopupProc);

        // Unsichtbares, aber normales Fenster: reine Nachrichten-Fenster findet FindWindow aus der Aufnahme nicht
        _window = CreateWindowExW(0x80, ToastSignal.WindowClass, "Clippy Einblendung", 0x80000000, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        // Falls Clippy (und damit dieses Programm) als Admin läuft, die Aufnahme aber nicht
        ChangeWindowMessageFilterEx(_window, WmCopyData, 1, IntPtr.Zero);
        ChangeWindowMessageFilterEx(_window, _taskbarCreated, 1, IntPtr.Zero);
        ChangeWindowMessageFilterEx(_window, WmClose, 1, IntPtr.Zero);

        _icon = LoadImageW(GetModuleHandleW(null), 32512, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0);
        AddTray();

        // 2 = genauer Takt (ab Windows 10 1803), sonst der normale
        _frameTimer = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x1F0003);
        if (_frameTimer == IntPtr.Zero)
        {
            _frameTimer = CreateWaitableTimerExW(IntPtr.Zero, null, 0, 0x1F0003);
        }

        if (once)
        {
            // Kommt kein Test an, nicht ewig stehen bleiben
            SetTimer(_window, TimerOnce, 10000, IntPtr.Zero);
        }

        TrimMemory();
        Loop();
        Next.Clear();
        _nextStart = null;
        _micWarned = false;
        HideSymbol();
        EndToast();
        Tray(2);
        return 0;
    }

    private static void Register(string name, delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> proc)
    {
        fixed (char* p = name)
        {
            var wc = new WndClassEx { Size = (uint)sizeof(WndClassEx), WndProc = proc, Instance = GetModuleHandleW(null), ClassName = p };
            RegisterClassExW(&wc);
        }
    }

    private static void Loop()
    {
        Msg msg;
        while (true)
        {
            if (Popups.Count == 0)
            {
                // Nichts zu tun: schlafen, bis eine Nachricht kommt
                if (GetMessageW(&msg, IntPtr.Zero, 0, 0) <= 0)
                {
                    return;
                }

                TranslateMessage(&msg);
                DispatchMessageW(&msg);
                continue;
            }

            while (PeekMessageW(&msg, IntPtr.Zero, 0, 0, 1) != 0)
            {
                if (msg.Message == 0x12)
                {
                    return;
                }

                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }

            var began = Clock.Elapsed.TotalSeconds;
            Tick();
            if (Popups.Count == 0)
            {
                continue;
            }

            var wait = Math.Max(0.001, FrameSeconds - (Clock.Elapsed.TotalSeconds - began));
            var due = -(long)(wait * 10_000_000);
            var timer = _frameTimer;
            SetWaitableTimer(timer, &due, 0, IntPtr.Zero, IntPtr.Zero, 0);
            MsgWaitForMultipleObjectsEx(1, &timer, 100, 0x4FF, 4);
        }
    }

    /// <summary>Nächstes Bild der Animation.</summary>
    private static void Tick()
    {
        if (Popups.Count == 0)
        {
            return;
        }

        var t = Clock.Elapsed.TotalSeconds;
        if (_waitingForPicture)
        {
            if (t < PictureWait)
            {
                return;
            }

            _waitingForPicture = false;
            Clock.Restart();
            t = 0;
        }

        if (t >= _duration)
        {
            EndToast();
            return;
        }

        try
        {
            foreach (var p in Popups)
            {
                p.Draw(t);
            }
        }
        catch (Exception ex)
        {
            Log.Write("Zeichnen: " + ex.Message);
            EndToast();
        }
    }

    // ---------- Einblendung ----------

    private static void ShowToast(ToastSignal signal)
    {
        var config = ToastConfig.Load(ToastConfig.DefaultPath);
        if (signal.Event == ToastSignal.Clip)
        {
            // Kommt dieselbe Meldung doppelt an: nur einmal zeigen
            var now = Environment.TickCount64;
            var twice = _lastClip != 0 && now - _lastClip < 700;
            _lastClip = now;
            if (twice || config.Paused || !config.Enabled)
            {
                return;
            }
        }

        Next.Clear();
        if (_micWarned && IsWarning)
        {
            // Der Clip geht vor. Die Warnung war kaum zu sehen, sie kommt mit der nächsten Meldung nochmal
            _micWarned = false;
            KillTimer(_window, TimerMic);
        }

        var game = signal.Event == ToastSignal.Test && signal.Game.Length == 0 ? L.T("Dein Spiel") : signal.Game;
        Play(config, config.SubLine(game, DateTime.Now), signal.Title, signal.Path);
    }

    /// <summary>Einblendung starten. Eine laufende und das Mikro-Symbol machen Platz, sie sitzen an derselben Stelle.</summary>
    private static void Play(ToastConfig config, string sub, string title, string clip = "")
    {
        EndToast(trim: false);
        HideSymbol();
        try
        {
            _graphics = new ToastGraphics();
            _logo = LoadLogo();
            var (a, b) = config.Colors();
            var scene = new ToastScene(a, b, config.DisplayText, sub, _logo, null, "", 0, 0);
            foreach (var monitor in Monitors.Pick(config.Monitor, title))
            {
                Popups.Add(new Popup(config, monitor, scene));
            }

            _duration = Popups.Count > 0 ? Popups[0].Renderer.Seconds : 0;
            _waitingForPicture = false;
            if (Popups.Count > 0 && Popups[0].Renderer.Design.HasPicture && clip.Length > 0)
            {
                StartPicture(config, clip);
            }

            Clock.Restart();
        }
        catch (Exception ex)
        {
            Log.Write("Einblendung: " + ex);
            EndToast();
        }
    }

    // ---------- „Recording: Spiel“ ----------

    private static void StartSignal(ToastSignal signal)
    {
        var config = ToastConfig.Load(ToastConfig.DefaultPath);
        var test = signal.Event == ToastSignal.StartTest;
        if (!test)
        {
            // Kommt dieselbe Meldung doppelt an: nur einmal zeigen
            var now = Environment.TickCount64;
            var twice = _lastStart != 0 && now - _lastStart < 3000 && signal.Game == _lastGame;
            (_lastStart, _lastGame) = (now, signal.Game);
            if (twice || config.Paused || !config.StartEnabled || signal.Game.Length == 0)
            {
                return;
            }
        }

        if (Popups.Count > 0 && !test)
        {
            // Läuft gerade etwas anderes, kommt es gleich danach
            _nextStart = signal;
            return;
        }

        Next.Clear();
        Play(config.ForStart(), signal.Game.Length > 0 ? signal.Game : L.T("Dein Spiel"), signal.Title);
    }

    // ---------- Mikro-Warnung ----------

    private static bool IsWarning => Popups.Count > 0 && ToastDesigns.Mic.Contains(Popups[0].Renderer.Design);

    private static void MicSignal(ToastSignal signal)
    {
        var config = ToastConfig.Load(ToastConfig.DefaultPath);
        if (signal.Event == ToastSignal.MicTest)
        {
            Next.Clear();
            Play(config.ForMic(config.MicDesign), "", "");
            if (config.MicSymbol)
            {
                Next.Enqueue(ToastDesigns.MicSymbolId);
            }

            Next.Enqueue(ToastDesigns.MicBackId);
            return;
        }

        if (signal.Event != ToastSignal.MicSilent || config.Paused || !config.MicEnabled)
        {
            MicOver(signal.Event == ToastSignal.MicBack && !config.Paused && config.MicEnabled ? config : null);
            return;
        }

        _micTitle = signal.Title;
        if (_micWarned)
        {
            SetTimer(_window, TimerMic, MicSignalTimeout, IntPtr.Zero);
            foreach (var p in Symbol)
            {
                // Manche Spiele schieben sich nach vorne
                p.BringToTop();
            }

            // Symbol, Platz oder Größe in den Einstellungen geändert
            if (Popups.Count == 0 && (config.MicSymbol != Symbol.Count > 0 || (config.MicSymbol && _symbolLook != config.Serialize())))
            {
                ShowSymbol();
            }
        }
        else if (signal.Seconds >= config.MicMinutes * 60 && Popups.Count == 0)
        {
            // Läuft gerade „Clip gespeichert“, kommt die Warnung mit der nächsten Meldung
            _micWarned = true;
            SetTimer(_window, TimerMic, MicSignalTimeout, IntPtr.Zero);
            Play(config.ForMic(config.MicDesign), "", _micTitle);
        }
    }

    /// <summary>Nichts mehr zu warnen. Mit Einstellungen: Das Mikro ist wieder da, das wird kurz gezeigt.</summary>
    private static void MicOver(ToastConfig? back)
    {
        if (!_micWarned)
        {
            return;
        }

        _micWarned = false;
        KillTimer(_window, TimerMic);
        Next.Clear();
        var warning = IsWarning;
        if (back is not null && (Popups.Count == 0 || warning))
        {
            Play(back.ForMic(ToastDesigns.MicBackId), "", _micTitle);
            return;
        }

        HideSymbol();
        if (warning)
        {
            EndToast();
        }
    }

    private static void ShowSymbol()
    {
        HideSymbol();
        var config = ToastConfig.Load(ToastConfig.DefaultPath);
        if (!_micWarned || !config.MicSymbol || !config.MicEnabled || config.Paused)
        {
            return;
        }

        ToastGraphics? graphics = null;
        try
        {
            graphics = new ToastGraphics();
            _symbolLook = config.Serialize();
            var symbol = config.ForMic(ToastDesigns.MicSymbolId);
            var (a, b) = symbol.Colors();
            foreach (var monitor in Monitors.Pick(symbol.Monitor, _micTitle))
            {
                var popup = new Popup(symbol, monitor, new ToastScene(a, b, "", "", null, null, "", 0, 0));
                Symbol.Add(popup);
                popup.Draw(0);
                popup.FreeDrawing();
            }
        }
        catch (Exception ex)
        {
            Log.Write("Mikro-Symbol: " + ex);
            HideSymbol();
        }
        finally
        {
            graphics?.Dispose();
        }
    }

    private static void HideSymbol()
    {
        foreach (var p in Symbol)
        {
            p.Dispose();
        }

        Symbol.Clear();
    }

    private static void StartPicture(ToastConfig config, string clip)
    {
        var ffmpeg = config.Ffmpeg.Length > 0 && File.Exists(config.Ffmpeg)
            ? config.Ffmpeg
            : Path.Combine(AppFolder, "ffmpeg", "ffmpeg.exe");
        if (!File.Exists(ffmpeg) || !File.Exists(clip))
        {
            return;
        }

        var scale = Popups.Max(p => p.Renderer.Layout.Scale);
        _waitingForPicture = true;
        var number = ++_pictureNumber;
        _picture = ClipPicture.Start(ffmpeg, clip, (int)Math.Ceiling(164 * scale), (int)Math.Ceiling(92 * scale),
            () => PostMessageW(_window, MsgPicture, number, 0));
    }

    private static void PictureReady(int number)
    {
        // Gehört zu einer Einblendung, die schon weg ist
        if (Popups.Count == 0 || number != _pictureNumber || _picture is not { } picture)
        {
            return;
        }

        if (picture.Pixels is { } pixels && _shot is null)
        {
            _shot = new ToastImage(pixels, picture.Width, picture.Height);
            foreach (var p in Popups)
            {
                p.Renderer.SetShot(_shot, picture.Length);
            }
        }

        if (_waitingForPicture)
        {
            _waitingForPicture = false;
            Clock.Restart();
        }
    }

    private static ToastImage LoadLogo()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("logo.png")!;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return new ToastImage(data);
    }

    private static void EndToast(bool trim = true)
    {
        if (_graphics is null)
        {
            return;
        }

        foreach (var p in Popups)
        {
            p.Dispose();
        }

        Popups.Clear();
        _picture = null;
        _shot?.Dispose();
        _shot = null;
        _logo?.Dispose();
        _logo = null;
        _graphics.Dispose();
        _graphics = null;
        if (trim)
        {
            if (Next.TryDequeue(out var design))
            {
                Play(ToastConfig.Load(ToastConfig.DefaultPath).ForMic(design), "", "");
                return;
            }

            if (_nextStart is { } start)
            {
                _nextStart = null;
                var config = ToastConfig.Load(ToastConfig.DefaultPath);
                if (config.StartEnabled && !config.Paused)
                {
                    Play(config.ForStart(), start.Game, start.Title);
                    return;
                }
            }

            ShowSymbol();
            CloseIfOnce();
            TrimMemory();
        }
    }

    /// <summary>Nur für einen Test gestartet: wieder zumachen, außer die Einblendung wurde inzwischen eingeschaltet.</summary>
    private static void CloseIfOnce()
    {
        if (_once && !(_once = !ToastConfig.Load(ToastConfig.DefaultPath).Active))
        {
            KillTimer(_window, TimerOnce);
        }
        else if (_once && Waiting.Count == 0)
        {
            // Sofort zu statt per Nachricht: In der Zwischenzeit käme sonst noch ein Test an, den keiner mehr zeigt
            DestroyWindow(_window);
        }
    }

    /// <summary>Speicher zurückgeben: Bis zum nächsten Clip kann es Stunden dauern.</summary>
    private static void TrimMemory()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    // ---------- Tray ----------

    private static string AppFolder => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    private static void AddTray()
    {
        // Direkt nach dem Anmelden ist die Taskleiste manchmal noch nicht da
        if (Tray(0) || ++_trayTries > 10)
        {
            KillTimer(_window, TimerTray);
        }
        else
        {
            SetTimer(_window, TimerTray, 2000, IntPtr.Zero);
        }
    }

    private static bool Tray(uint action)
    {
        var data = new NotifyIconData
        {
            Size = (uint)sizeof(NotifyIconData), Hwnd = _window, Id = 1, Flags = 1 | 2 | 4, CallbackMessage = MsgTray, Icon = _icon,
        };
        var tip = L.T("Clippy (Clip-Einblendung)");
        tip.CopyTo(new Span<char>(data.Tip, 127));
        return Shell_NotifyIconW(action, &data) != 0;
    }

    private static void ShowMenu()
    {
        var config = ToastConfig.Load(ToastConfig.DefaultPath);
        var menu = CreatePopupMenu();
        AppendMenuW(menu, 0, CmdOpen, L.T("Clippy öffnen"));
        SetMenuDefaultItem(menu, CmdOpen, 0);
        AppendMenuW(menu, 0x800, 0, null);
        AppendMenuW(menu, 0, CmdTest, L.T("Einblendung testen"));
        AppendMenuW(menu, config.Paused ? 0u : 8u, CmdShow, L.T("Einblendung zeigen"));
        AppendMenuW(menu, config.Autostart ? 8u : 0u, CmdAutostart, L.T("Mit Windows starten"));
        AppendMenuW(menu, 0x800, 0, null);
        AppendMenuW(menu, 0, CmdQuit, L.T("Beenden"));

        Point pt;
        GetCursorPos(&pt);
        // Ohne das bleibt das Menü stehen, wenn man woanders hinklickt
        SetForegroundWindow(_window);
        SetTimer(_window, TimerMenu, 15, IntPtr.Zero);
        var command = TrackPopupMenuEx(menu, 0x100 | 0x2 | 0x20, pt.X, pt.Y, _window, IntPtr.Zero);
        KillTimer(_window, TimerMenu);
        PostMessageW(_window, 0, 0, 0);
        DestroyMenu(menu);

        switch (command)
        {
            case CmdOpen:
                OpenClippy();
                break;
            case CmdTest:
                ShowToast(new ToastSignal(ToastSignal.Test));
                break;
            case CmdShow:
                if (Change(c => c.Paused = !config.Paused) && !config.Paused)
                {
                    MicOver(null);
                }

                break;
            case CmdAutostart:
                if (Change(c => c.Autostart = !config.Autostart))
                {
                    ToastAutostart.Set(!config.Autostart, Environment.ProcessPath!);
                }

                break;
            case CmdQuit:
                DestroyWindow(_window);
                break;
        }
    }

    /// <summary>Nur diesen einen Wert ändern: Clippy kann die Datei geändert haben, während das Menü offen war.</summary>
    private static bool Change(Action<ToastConfig> change)
    {
        try
        {
            ToastConfig.Update(ToastConfig.DefaultPath, change);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Speichern: " + ex.Message);
            return false;
        }
    }

    private static void OpenClippy()
    {
        // Läuft Clippy schon, holt der zweite Start das offene Fenster nach vorne; dafür darf es das auch
        AllowSetForegroundWindow(-1);
        ShellExecuteW(IntPtr.Zero, "open", Path.Combine(AppFolder, "ClipManager.exe"), null, AppFolder, 1);
    }

    // ---------- Nachrichten ----------

    private static void Receive(CopyData* data)
    {
        if (data->Id != ToastSignal.CopyDataId || data->Bytes is 0 or > ToastSignal.MaxBytes)
        {
            return;
        }

        if (ToastSignal.Parse(Encoding.UTF8.GetString(data->Data, (int)data->Bytes)) is { } signal)
        {
            // Nur merken: die Aufnahme soll nicht warten, bis die Einblendung fertig geladen ist
            Waiting.Enqueue(signal);
            PostMessageW(_window, MsgShow, 0, 0);
        }
    }

    [UnmanagedCallersOnly]
    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        try
        {
            switch (msg)
            {
                case WmCopyData:
                    Receive((CopyData*)l);
                    return 1;
                case MsgShow when Waiting.TryDequeue(out var signal):
                    if (signal.Event is ToastSignal.Clip or ToastSignal.Test)
                    {
                        ShowToast(signal);
                    }
                    else if (signal.Event is ToastSignal.Start or ToastSignal.StartTest)
                    {
                        StartSignal(signal);
                    }
                    else
                    {
                        MicSignal(signal);
                    }

                    return 0;
                case MsgPicture:
                    PictureReady((int)w);
                    return 0;
                case MsgTray when (uint)l == WmRButtonUp:
                    ShowMenu();
                    return 0;
                case MsgTray when (uint)l == WmLButtonDblClk:
                    OpenClippy();
                    return 0;
                case WmTimer when (nuint)w == TimerTray:
                    AddTray();
                    return 0;
                case WmTimer when (nuint)w == TimerOnce:
                    if (Popups.Count == 0)
                    {
                        CloseIfOnce();
                    }

                    return 0;
                case WmTimer when (nuint)w == TimerMic:
                    MicOver(null);
                    return 0;
                case WmDisplayChange when Symbol.Count > 0:
                    // Andere Auflösung oder Monitor weg: Symbol neu hinsetzen
                    ShowSymbol();
                    return 0;
                case WmTimer when (nuint)w == TimerMenu:
                    Tick();
                    return 0;
                case WmDestroy:
                    PostQuitMessage(0);
                    return 0;
            }

            if (msg == _taskbarCreated && msg != 0)
            {
                _trayTries = 0;
                AddTray();
                return 0;
            }
        }
        catch (Exception ex)
        {
            Log.Write("Nachricht: " + ex);
            return 0;
        }

        return DefWindowProcW(hwnd, msg, w, l);
    }

    [UnmanagedCallersOnly]
    private static IntPtr PopupProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l) => DefWindowProcW(hwnd, msg, w, l);
}
