using ClippyRekorder.Native;

namespace ClippyRekorder;

internal static class Program
{
    /// <summary>Daran erkennen auch Installer und Update, ob die Aufnahme noch läuft.</summary>
    private const string MutexName = @"Local\ClippyRekorder";

    private const int AlreadyRunning = 3;

    private const string QuitName = @"Local\ClippyRekorderBeenden";

    /// <summary>
    /// Ohne alles = aufnehmen, bis das Tray-Programm weg ist. Startet es selbst.
    /// <c>--beenden</c> = laufende Aufnahme schließen und warten, bis sie zu ist (Installer und Update). Ein Clip, der gerade geschrieben wird, wird noch fertig.
    /// </summary>
    private static int Main(string[] args)
    {
        using var mutex = new Mutex(false, MutexName);
        if (args.Contains("--beenden"))
        {
            return StopRunning(mutex);
        }

        if (!Take(mutex, TimeSpan.FromSeconds(1)))
        {
            return AlreadyRunning;
        }

        Log.Start();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Absturz: {e.ExceptionObject}");
        if (Settings.Load() is not { } settings)
        {
            Log.Write("Keine Einstellungen da, Clippy legt sie beim Einschalten an");
            return 2;
        }

        if (OperatingSystem.IsWindows())
        {
            Win32.PrepareForRecording();
        }

        var engine = new Engine(settings);
        using var quit = OperatingSystem.IsWindows() ? new EventWaitHandle(false, EventResetMode.AutoReset, QuitName) : new EventWaitHandle(false, EventResetMode.AutoReset);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => engine.Post(() => engine.Quit()), null, -1, false);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Log.Write("Programmende");
        new Pipe(engine).Start();
        return engine.Run();
    }

    private static int StopRunning(Mutex mutex)
    {
        if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(QuitName, out var quit))
        {
            using (quit)
            {
                quit.Set();
            }
        }

        // Danach gibt Windows die Dateien erst kurz später frei
        var closed = Take(mutex, TimeSpan.FromSeconds(30));
        Thread.Sleep(300);
        return closed ? 0 : 1;
    }

    private static bool Take(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // Die andere Aufnahme ist abgestürzt, jetzt gehört der Name uns
        }
    }
}
