using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace ClippyRekorder;

internal static class Program
{
    // „--beenden“ ruft auch der Installer, der Mutex steht deshalb auch in Clippys RecorderStatus
    private const string MutexName = @"Local\ClippyEytRekorder";
    private const string QuitEvent = @"Local\ClippyEytRekorderBeenden";

    // Diese löst Clippy aus, die Namen stehen auch in seinem RecorderLink
    private const string ReloadEvent = @"Local\ClippyEytRekorderNeuLaden";
    private const string ClipEvent = @"Local\ClippyEytRekorderClip";
    private const string RetryEvent = @"Local\ClippyEytRekorderNochmal";

    /// <summary>
    /// <c>--tray</c> = aufnehmen, zu sehen ist nur das Symbol neben der Uhr. Ohne alles = dasselbe und dazu Clippys Seite „Aufnahme“ öffnen.
    /// <c>--beenden</c> = laufenden Rekorder schließen und warten, bis er zu ist (Installer und Update).
    /// <c>--selbsttest Ordner Game|Monitor</c> = ohne Fenster aufnehmen, einen Clip speichern, beenden (0 = Clip da).
    /// Beim Spiel muss dafür schon ein Vollbild-Programm laufen. Benutzt der Build auf GitHub.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        using var mutex = new Mutex(false, MutexName);
        if (args is ["--beenden"])
        {
            if (!Signal(QuitEvent))
            {
                return 0; // Läuft nicht
            }

            // Ein Clip, der gerade geschrieben wird, wird noch fertig. Danach gibt Windows die Dateien erst kurz später frei
            var closed = Take(mutex, TimeSpan.FromSeconds(30));
            Thread.Sleep(500);
            return closed ? 0 : 1;
        }

        if (!Take(mutex, TimeSpan.Zero))
        {
            if (args is not ["--tray"])
            {
                Clippy.Open(recorderPage: true);
            }

            return 0;
        }

        try
        {
            Log.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Dann eben ohne Protokoll
        }

        if (args is ["--selbsttest", var folder, var picture])
        {
            return SelfTest(folder, Enum.Parse<PictureSource>(picture));
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Engine? engine = null;
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Write($"Absturz: {e.Exception}");
            engine?.Halt();
            Clippy.WriteStatus(new Status("closed", ""));
            MessageBox.Show(Texts.F($"Die Aufnahme ist abgestürzt. Was passiert ist, steht hier:\n{Log.FilePath}"), Texts.T("Clippy Aufnahme"));
            e.Handled = true;
            app.Shutdown(1);
        };

        engine = new Engine();
        app.Exit += (_, _) => engine.Close();
        using var reload = new EventWaitHandle(false, EventResetMode.AutoReset, ReloadEvent);
        using var clip = new EventWaitHandle(false, EventResetMode.AutoReset, ClipEvent);
        using var retry = new EventWaitHandle(false, EventResetMode.AutoReset, RetryEvent);
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEvent);
        foreach (var (signal, action) in new (EventWaitHandle, Action)[]
        {
            (reload, engine.Reload), (clip, engine.OnClip), (retry, engine.Retry), (quit, engine.Quit),
        })
        {
            ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => app.Dispatcher.BeginInvoke(action), null, -1, false);
        }

        // Gleich hier aufräumen: Sobald Windows eine Antwort hat, darf es das Programm jederzeit beenden
        app.SessionEnding += (_, _) => engine.Close();
        app.Startup += (_, _) =>
        {
            if (args is not ["--tray"])
            {
                Clippy.Open(recorderPage: true);
            }

            engine.Reload(); // Falls Clippy etwas geändert hat, bevor es die Ereignisse gab
            engine.Start();
        };
        return app.Run();
    }

    private static bool Signal(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var handle))
        {
            return false;
        }

        using (handle)
        {
            return handle.Set();
        }
    }

    private static bool Take(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // Der andere Rekorder ist abgestürzt, jetzt gehört der Mutex uns
        }
    }

    /// <summary>Größe des Hauptmonitors in echten Pixeln (dafür sorgt PerMonitorV2 in app.manifest).</summary>
    public static Size PrimaryMonitorPixels() => new(GetSystemMetrics(0), GetSystemMetrics(1));

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private static int SelfTest(string folder, PictureSource picture)
    {
        try
        {
            using var recorder = new Recorder();
            recorder.Start(PrimaryMonitorPixels());
            recorder.Apply(
                new RecorderSettings { ClipFolder = Path.GetFullPath(folder), Picture = picture, ClipSeconds = 10,
                    MusicApp = "brave.exe", BrowserApp = "zen.exe" }, PrimaryMonitorPixels());

            var wait = Stopwatch.StartNew();
            while (picture == PictureSource.Game && recorder.CurrentGame is null)
            {
                if (wait.Elapsed > TimeSpan.FromSeconds(30))
                {
                    throw new TimeoutException("Kein Spiel erfasst.");
                }

                recorder.LookForGame();
                Thread.Sleep(500);
            }

            // Länger als der Puffer: So zeigt die Länge des Clips, ob das Wegwerfen alter Sekunden stimmt
            Thread.Sleep(TimeSpan.FromSeconds(15));
            var path = recorder.SaveClipAsync().GetAwaiter().GetResult();
            Log.Write($"Selbsttest fertig: {path}");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Write($"Selbsttest fehlgeschlagen: {ex}");
            return 1;
        }
    }
}
