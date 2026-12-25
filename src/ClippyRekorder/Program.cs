using System.Diagnostics;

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
        ApplicationConfiguration.Initialize();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        using var mutex = new Mutex(true, @"Local\ClippyTestrekorder", out var first);
        if (!first)
        {
            MessageBox.Show("Der Testrekorder läuft schon.", "Clippy Testrekorder");
            return 1;
        }

        Log.Start();
        if (args is ["--selbsttest", var folder, var picture])
        {
            return SelfTest(folder, Enum.Parse<PictureSource>(picture));
        }

        Application.Run(new MainWindow());
        return 0;
    }

    private static int SelfTest(string folder, PictureSource picture)
    {
        try
        {
            using var recorder = new Recorder();
            recorder.Start(Screen.PrimaryScreen!.Bounds.Size);
            recorder.Apply(new RecorderSettings { ClipFolder = Path.GetFullPath(folder), Picture = picture, Media = true, ClipSeconds = 10 });

            var wait = Stopwatch.StartNew();
            while (picture == PictureSource.Game && recorder.CurrentGame is null)
            {
                if (wait.Elapsed > TimeSpan.FromSeconds(30))
                {
                    throw new TimeoutException("Kein Spiel erfasst.");
                }

                Thread.Sleep(100);
            }

            Thread.Sleep(TimeSpan.FromSeconds(6));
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
