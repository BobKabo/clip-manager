using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace ClippyRekorder;

internal static class Program
{
    /// <summary>
    /// Ohne alles = Fenster. <c>--selbsttest Ordner Game|Monitor</c> = ohne Fenster aufnehmen, einen Clip speichern, beenden
    /// (0 = Clip da). Beim Spiel muss dafür schon ein Vollbild-Programm laufen. Benutzt der Build auf GitHub.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\ClippyTestrekorder", out var first);
        if (!first)
        {
            MessageBox.Show("Der Testrekorder läuft schon.", "Clippy Testrekorder");
            return 1;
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

        var app = new Application();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Write($"Absturz: {e.Exception}");
            MessageBox.Show($"Der Testrekorder ist abgestürzt. Was passiert ist, steht hier:\n{Log.FilePath}", "Clippy Testrekorder");
            e.Handled = true;
            app.Shutdown(1);
        };
        return app.Run(new MainWindow());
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
