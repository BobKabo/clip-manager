using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace ClippyRekorder;

internal static class Program
{
    // „--beenden“ ruft auch der Installer, der Mutex steht deshalb auch in Clippys RecorderStatus
    private const string MutexName = @"Local\ClippyEytRekorder";
    private const string ShowEvent = @"Local\ClippyEytRekorderZeigen";
    private const string QuitEvent = @"Local\ClippyEytRekorderBeenden";

    /// <summary>
    /// Ohne alles = Fenster zeigen (auch das eines schon laufenden Rekorders). <c>--tray</c> = nur Symbol neben der Uhr.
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
                // Sonst darf sich das andere Fenster nicht nach vorne holen
                AllowSetForegroundWindow(-1);
                Signal(ShowEvent);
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
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Write($"Absturz: {e.Exception}");
            MessageBox.Show(Texts.F($"Die Aufnahme ist abgestürzt. Was passiert ist, steht hier:\n{Log.FilePath}"), Texts.T("Clippy Aufnahme"));
            e.Handled = true;
            app.Shutdown(1);
        };

        var window = new MainWindow();
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEvent);
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => window.Dispatcher.BeginInvoke(window.BringToFront), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => window.Dispatcher.BeginInvoke(window.Quit), null, -1, false);
        app.SessionEnding += (_, _) => window.Quit();
        app.Startup += (_, _) =>
        {
            if (args is ["--tray"])
            {
                window.StartHidden();
            }
            else
            {
                window.Show();
            }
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

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int process);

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
