using System.Diagnostics;
using System.IO;
using ClipManager.Core;
using ClipManager.Core.Recording;
using ClipManager.Core.Toast;

namespace ClipManager;

/// <summary>
/// Clippys Seite der eingebauten Aufnahme: <c>rekorder\ClippyRekorder.exe</c> starten, beenden, Stand lesen.
/// Aufnehmen tut das eigene Programm, auch wenn Clippy zu ist. Seine Einstellungen stehen in seinem Fenster.
/// </summary>
public static class RecorderApp
{
    private static string ExePath => Path.Combine(App.AppDirectory, "rekorder", "ClippyRekorder.exe");

    /// <summary>Fehlt nur in selbst gebauten Versionen.</summary>
    public static bool IsAvailable { get; } = File.Exists(ExePath);

    public static RecorderStatus Status() =>
        IsAvailable ? RecorderStatus.Read(RecorderStatus.DefaultPath, DateTimeOffset.UtcNow) : RecorderStatus.Closed;

    /// <summary>Beim Start von Clippy: läuft die Aufnahme schon, passiert nichts.</summary>
    public static void OnStartup()
    {
        if (IsAvailable && App.Settings.RecorderEnabled)
        {
            SetAutostart(); // Der Programmordner kann sich geändert haben
            Run("--tray");
        }
    }

    /// <summary>Holt das Fenster der Aufnahme nach vorne, startet sie dafür wenn nötig.</summary>
    public static void ShowWindow() => Run("");

    public static void SetEnabled(bool enabled)
    {
        App.Settings.RecorderEnabled = enabled;
        App.SaveSettings();
        SetAutostart();
        Run(enabled ? "--tray" : "--beenden");
    }

    public static void SetAutostart()
    {
        var on = App.Settings.RecorderEnabled && App.Settings.RecorderAutostart;
        if (!ToastAutostart.Set(on, ExePath, AppIdentity.RecorderAutostart, "--tray"))
        {
            Log.Info("Aufnahme: Autostart konnte nicht geändert werden");
        }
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

    /// <summary>Beenden und warten, bis sie zu ist (ein Clip, der gerade geschrieben wird, wird noch fertig).</summary>
    public static async Task StopAsync()
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(ExePath, "--beenden") { UseShellExecute = false });
            await (process?.WaitForExitAsync() ?? Task.CompletedTask);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Log.Error("Aufnahme beenden", ex);
        }
    }

    private static void Run(string argument)
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(ExePath, argument)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(ExePath),
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Log.Error("Aufnahme starten", ex);
        }
    }
}
