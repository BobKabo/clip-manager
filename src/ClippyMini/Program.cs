using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using ClipManager.Core.Toast;
using static ClippyMini.Win32;

namespace ClippyMini;

/// <summary>
/// Clippys Mini-Programm im Tray. Wartet auf die Nachricht des OBS-Skripts „Clip gespeichert“ und zeigt dann kurz die
/// Einblendung. Dazwischen schläft es komplett (kein Abfragen im Takt, 0 % CPU), alles fürs Zeichnen wird erst dann geladen
/// und danach wieder weggeworfen.
/// Aufruf: ohne alles = starten, <c>--beenden</c> = das laufende beenden (Update, Installer), <c>--einmal</c> = nur für einen
/// Test aus den Einstellungen, danach geht es wieder zu (Einblendung ist noch ausgeschaltet).
/// </summary>
internal static unsafe class Program
{
    private const uint MsgTray = WmApp + 1, MsgShow = WmApp + 2, MsgPicture = WmApp + 3;
    private const nuint TimerTray = 1, TimerMenu = 2, TimerOnce = 3;
    private const int CmdOpen = 1, CmdTest = 2, CmdShow = 3, CmdAutostart = 4, CmdQuit = 5;

    /// <summary>So lange wartet das Design „Vorschaubild“ höchstens auf sein Bild, bevor es losgeht.</summary>
    private const double PictureWait = 1.2;

    private const double FrameSeconds = 1 / 60.0;

    private static readonly List<Popup> Popups = [];
    private static readonly Stopwatch Clock = new();
    private static IntPtr _window, _icon, _frameTimer;
    private static uint _taskbarCreated;
    private static int _trayTries;
    private static long _lastClip;
    private static ToastGraphics? _graphics;
    private static ToastImage? _wolf, _shot;
    private static ClipPicture? _picture;
    private static ToastSignal? _next;
    private static double _duration;
    private static bool _waitingForPicture, _once;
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

    private static int Run(bool once)
    {
        if (!once && !ToastConfig.Load(ToastConfig.DefaultPath).Enabled)
        {
            return 0; // ausgeschaltet, nur der Autostart-Eintrag war noch da
        }

        _once = once;
        for (var i = 0; ; i++)
        {
            var mutex = CreateMutexW(IntPtr.Zero, 0, "Local\\ClippyMini");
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

        // Unsichtbares, aber normales Fenster: reine Nachrichten-Fenster findet FindWindow aus dem OBS-Skript nicht
        _window = CreateWindowExW(0x80, ToastSignal.WindowClass, "Clippy Einblendung", 0x80000000, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        // Falls Clippy (und damit dieses Programm) als Admin läuft, OBS aber nicht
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
            // Manche haben das Skript doppelt in OBS: nur einmal zeigen
            var now = Environment.TickCount64;
            var twice = _lastClip != 0 && now - _lastClip < 700;
            _lastClip = now;
            if (twice || config.Paused)
            {
                return;
            }
        }

        EndToast(trim: false);
        try
        {
            _graphics = new ToastGraphics();
            _wolf = LoadWolf();
            var (a, b) = config.Colors();
            var game = signal.Event == ToastSignal.Test && signal.Game.Length == 0 ? "Dein Spiel" : signal.Game;
            var scene = new ToastScene(a, b, config.DisplayText, config.SubLine(game, DateTime.Now), _wolf, null, "", 0, 0);
            foreach (var monitor in Monitors.Pick(config.Monitor, signal.Title))
            {
                Popups.Add(new Popup(config, monitor, scene));
            }

            _duration = Popups.Count > 0 ? Popups[0].Renderer.Seconds : 0;
            _waitingForPicture = false;
            if (Popups.Count > 0 && Popups[0].Renderer.Design.HasPicture && signal.Path.Length > 0)
            {
                StartPicture(config, signal.Path);
            }

            Clock.Restart();
        }
        catch (Exception ex)
        {
            Log.Write("Einblendung: " + ex);
            EndToast();
        }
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

    private static ToastImage LoadWolf()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("wolf.png")!;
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
        _wolf?.Dispose();
        _wolf = null;
        _graphics.Dispose();
        _graphics = null;
        if (trim)
        {
            CloseIfOnce();
            TrimMemory();
        }
    }

    /// <summary>Nur für einen Test gestartet: wieder zumachen, außer die Einblendung wurde inzwischen eingeschaltet.</summary>
    private static void CloseIfOnce()
    {
        if (_once && !(_once = !ToastConfig.Load(ToastConfig.DefaultPath).Enabled))
        {
            KillTimer(_window, TimerOnce);
        }
        else if (_once && _next is null)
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
        const string tip = "Clippy (Clip-Einblendung)";
        tip.CopyTo(new Span<char>(data.Tip, 127));
        return Shell_NotifyIconW(action, &data) != 0;
    }

    private static void ShowMenu()
    {
        var config = ToastConfig.Load(ToastConfig.DefaultPath);
        var menu = CreatePopupMenu();
        AppendMenuW(menu, 0, CmdOpen, "Clippy öffnen");
        SetMenuDefaultItem(menu, CmdOpen, 0);
        AppendMenuW(menu, 0x800, 0, null);
        AppendMenuW(menu, 0, CmdTest, "Einblendung testen");
        AppendMenuW(menu, config.Paused ? 0u : 8u, CmdShow, "Einblendung zeigen");
        AppendMenuW(menu, config.Autostart ? 8u : 0u, CmdAutostart, "Mit Windows starten");
        AppendMenuW(menu, 0x800, 0, null);
        AppendMenuW(menu, 0, CmdQuit, "Beenden");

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
                Change(c => c.Paused = !config.Paused);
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
            // Nur merken: OBS soll nicht warten, bis die Einblendung fertig geladen ist
            _next = signal;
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
                case MsgShow when _next is { } signal:
                    _next = null;
                    ShowToast(signal);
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
