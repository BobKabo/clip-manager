using ClipManager.Core.Toast;
using static ClippyMini.Win32;

namespace ClippyMini;

/// <summary>Der Ton nach einem gespeicherten Clip. Bei der Aufnahme mit OBS spielt ihn weiter das OBS-Skript.</summary>
internal static unsafe class ClipSound
{
    private const uint Async = 1, NoDefault = 2, Memory = 4, FileName = 0x20000;

    /// <summary>Windows liest beim Abspielen direkt aus diesem Speicher, er muss also bleiben, bis der nächste Ton kommt.</summary>
    private static byte[]? _playing;

    public static void Play(string path, double volume)
    {
        if (path.Length == 0 || volume <= 0 || !File.Exists(path))
        {
            return;
        }

        try
        {
            if (volume < 100 && new FileInfo(path).Length < 32 * 1024 * 1024 && ToastSound.Scale(File.ReadAllBytes(path), volume / 100) is { } quiet)
            {
                // Erst den alten Ton anhalten, dann seinen Speicher freigeben
                PlaySoundW(null, IntPtr.Zero, 0);
                _playing = GC.AllocateUninitializedArray<byte>(quiet.Length, pinned: true);
                quiet.CopyTo(_playing, 0);
                fixed (byte* data = _playing)
                {
                    PlaySoundW((char*)data, IntPtr.Zero, Memory | Async | NoDefault);
                }

                return;
            }

            fixed (char* file = path)
            {
                PlaySoundW(file, IntPtr.Zero, FileName | Async);
            }

            _playing = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Clip-Ton: " + ex.Message);
        }
    }

    /// <summary>Kurzer Windows-Fehlerton: Im Spiel sieht man sonst nicht, dass es keinen Clip gibt.</summary>
    public static void Failed() => MessageBeep(0x10);
}
