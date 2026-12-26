namespace ClipManager.Core.Toast;

/// <summary>
/// Namen, an denen Windows dieses Clippy erkennt. Sie unterscheiden sich vom Original (KevOnFire/clip-manager),
/// damit beide nebeneinander installiert sein und laufen können, ohne sich Einstellungen oder Fenster zu teilen.
/// Liegt bei der Einblendung, weil auch das Mini-Programm sie braucht.
/// Dieselben Werte stehen in <c>installer/Clippy.iss</c>, <c>obs/spiel-erfassung.lua</c> und den Test-Skripten.
/// </summary>
public static class AppIdentity
{
    /// <summary>Ordnername unter %AppData%, %LocalAppData% und %TEMP%.</summary>
    public const string DataFolder = "Clippy-eyt";

    public const string InstanceMutex = @"Local\Clippy.Eyt.SingleInstance";
    public const string ShowWindowEvent = @"Local\Clippy.Eyt.ShowWindow";
    public const string MiniMutex = @"Local\ClippyEytMini";

    /// <summary>Fensterklasse des Mini-Programms, danach sucht das OBS-Skript.</summary>
    public const string MiniWindowClass = "ClippyEytMini";

    /// <summary>Autostart-Eintrag des Mini-Programms in der Registry.</summary>
    public const string MiniAutostart = "Clippy eyt Einblendung";

    /// <summary>Autostart-Eintrag der eingebauten Aufnahme.</summary>
    public const string RecorderAutostart = "Clippy eyt Aufnahme";
}
