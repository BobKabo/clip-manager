using System.Diagnostics;
using System.IO;
using ClipManager.Core;
using ClipManager.Core.Recording;
using ClipManager.Core.Toast;

namespace ClipManager;

/// <summary>
/// Clippys Seite der eingebauten Aufnahme: <c>rekorder\ClippyRekorder.exe</c> starten, beenden, Stand lesen, Einstellungen ändern.
/// Aufnehmen tut das eigene Programm, auch wenn Clippy zu ist. Es hat kein Fenster, bedient wird es unter Einstellungen → Aufnahme.
/// </summary>
public static class RecorderApp
{
    /// <summary>So lange braucht die Aufnahme höchstens, bis sie sich das erste Mal meldet.</summary>
    private static readonly TimeSpan StartTime = TimeSpan.FromSeconds(15);

    /// <summary>Starten und Beenden nacheinander: Solange die alte Aufnahme noch schließt, würde eine neue gleich wieder aufgeben.</summary>
    private static Task _queue = Task.CompletedTask;
    private static DateTime _startedAt;

    private static string ExePath => Path.Combine(App.AppDirectory, "rekorder", "ClippyRekorder.exe");

    /// <summary>Fehlt nur in selbst gebauten Versionen.</summary>
    public static bool IsAvailable { get; } = File.Exists(ExePath);

    /// <summary>Gerade gestartet, hat sich aber noch nicht gemeldet.</summary>
    public static bool IsStarting => DateTime.UtcNow - _startedAt < StartTime;

    /// <summary>Wird gerade beendet (oder dabei neu gestartet).</summary>
    public static bool IsBusy => !_queue.IsCompleted;

    public static RecorderStatus Status() =>
        IsAvailable ? RecorderStatus.Read(RecorderStatus.DefaultPath, DateTimeOffset.UtcNow) : RecorderStatus.Closed;

    /// <summary>Beim Start von Clippy: läuft die Aufnahme schon, passiert nichts.</summary>
    public static void OnStartup()
    {
        if (IsAvailable && App.Settings.RecorderEnabled)
        {
            SetAutostart(); // Der Programmordner kann sich geändert haben
            Start();
        }
    }

    public static void Start()
    {
        _startedAt = DateTime.UtcNow;
        Enqueue("--tray");
    }

    /// <summary>Ganz neu starten, wenn der Aufnahme-Kern nicht hochgekommen ist.</summary>
    public static void Restart()
    {
        Enqueue("--beenden");
        Start();
    }

    public static void SetEnabled(bool enabled)
    {
        App.Settings.RecorderEnabled = enabled;
        App.SaveSettings();
        SetAutostart();
        if (enabled)
        {
            Start();
        }
        else
        {
            _startedAt = default;
            Enqueue("--beenden");
        }
    }

    public static void SetAutostart()
    {
        var on = App.Settings.RecorderEnabled && App.Settings.RecorderAutostart;
        if (!ToastAutostart.Set(on, ExePath, AppIdentity.RecorderAutostart, "--tray"))
        {
            Log.Info("Aufnahme: Autostart konnte nicht geändert werden");
        }
    }

    /// <summary>Einstellungen der Aufnahme, null = sie ist noch nie gelaufen.</summary>
    public static RecorderConfig? LoadConfig() => RecorderConfig.TryLoad(RecorderConfig.DefaultPath);

    /// <summary>Ändert die Einstellungen und sagt der Aufnahme Bescheid. Immer vom Stand auf der Platte aus, nie von einem alten.</summary>
    /// <returns>Die neuen Einstellungen, null = Datei fehlt.</returns>
    public static RecorderConfig? ChangeConfig(Action<RecorderConfig> change, out SignalResult result)
    {
        result = SignalResult.NotRunning;
        if (LoadConfig() is not { } config)
        {
            return null;
        }

        var before = config.ToString();
        change(config);
        if (config.ToString() != before)
        {
            config.Save(RecorderConfig.DefaultPath);
            result = RecorderLink.Send(RecorderLink.Reload);
        }

        return config;
    }

    /// <summary>
    /// Nimmt den Ordner der Aufnahme in die Bibliothek auf. Nur wenn er neu ist: Wer ihn dort entfernt, bekommt ihn nicht wieder.
    /// </summary>
    public static bool AddClipFolder(RecorderStatus status)
    {
        if (status.Folder.Length == 0 || status.Folder == App.Settings.RecorderFolder || !Directory.Exists(status.Folder))
        {
            return false;
        }

        App.Settings.RecorderFolder = status.Folder;
        var added = App.Settings.AddClipFolder(status.Folder);
        App.SaveSettings();
        return added;
    }

    private static void Enqueue(string argument)
    {
        if (IsAvailable)
        {
            _queue = _queue.ContinueWith(_ => Run(argument), TaskScheduler.Default);
        }
    }

    /// <summary>Beenden und warten, bis sie zu ist (ein Clip, der gerade geschrieben wird, wird noch fertig).</summary>
    public static Task StopAsync()
    {
        Enqueue("--beenden");
        return _queue;
    }

    private static void Run(string argument)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(ExePath, argument)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(ExePath),
            });
            if (argument == "--beenden")
            {
                process?.WaitForExit(TimeSpan.FromSeconds(40)); // Ein Clip, der gerade geschrieben wird, wird noch fertig
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Log.Error("Aufnahme starten", ex);
        }
    }
}
