using System.Runtime.InteropServices;

namespace ClipManager.Core.Toast;

/// <summary>
/// Mini-Programm oder Aufnahme mit Windows starten (Eintrag unter HKCU\…\Run, sichtbar im Task-Manager unter „Autostart“).
/// Direkt über Windows-Funktionen, weil Clippy und das Mini-Programm denselben Code benutzen.
/// </summary>
public static class ToastAutostart
{
    public const string ValueName = AppIdentity.MiniAutostart;
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly IntPtr CurrentUser = unchecked((IntPtr)(int)0x80000001);

    /// <summary>Eintrag anlegen (auch neuer Ort nach Umzug) oder entfernen.</summary>
    public static bool Set(bool enabled, string exePath, string name = ValueName, string arguments = "")
    {
        if (!enabled)
        {
            // 2 = gab es nicht
            return RegDeleteKeyValueW(CurrentUser, Key, name) is 0 or 2;
        }

        var value = $"\"{exePath}\" {arguments}".TrimEnd();
        return RegSetKeyValueW(CurrentUser, Key, name, 1, value, (value.Length + 1) * 2) == 0;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegSetKeyValueW(IntPtr key, string subKey, string name, int type, string data, int bytes);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteKeyValueW(IntPtr key, string subKey, string name);
}
