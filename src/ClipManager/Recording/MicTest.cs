using System.Windows;
using System.Windows.Media;
using ClipManager.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ClipManager.Recording;

/// <summary>Hört beim Einrichten kurz am gewählten Mikro mit, damit man sieht, ob es das richtige ist. Gespeichert wird davon nichts.</summary>
internal sealed class MicTest : IDisposable
{
    private readonly WasapiRecorder _capture;
    private readonly MMDevice _device;
    private readonly Lock _lock = new();
    private float _peak;

    /// <param name="id">Gerät wie in OBS, „default“ = Standard von Windows.</param>
    public MicTest(string id)
    {
        using var devices = new MMDeviceEnumerator();

        // OBS nimmt bei „default“ auch das Standardgerät für Gespräche
        _device = id == "default" ? devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications) : devices.GetDevice(id);
        try
        {
            _capture = new WasapiRecorderBuilder().WithDevice(_device).WithSharedMode().WithEventSync().WithBufferLength(50).Build();
            _capture.DataAvailable += (buffer, _, _, _) => Listen(buffer, _capture.WaveFormat.BitsPerSample);
            _capture.StartRecording();
        }
        catch
        {
            _capture?.Dispose();
            _device.Dispose();
            throw;
        }
    }

    private void Listen(ReadOnlySpan<byte> bytes, int bits)
    {
        var peak = 0f;
        if (bits == 32)
        {
            foreach (var sample in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes))
            {
                peak = Math.Max(peak, Math.Abs(sample));
            }
        }
        else if (bits == 16)
        {
            foreach (var sample in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes))
            {
                peak = Math.Max(peak, Math.Abs(sample / 32768f));
            }
        }

        lock (_lock)
        {
            _peak = Math.Max(_peak, peak);
        }
    }

    /// <summary>Lautester Wert seit dem letzten Mal, in dB.</summary>
    public double TakePeak()
    {
        lock (_lock)
        {
            var peak = _peak;
            _peak = 0;
            return peak <= 0.00001f ? -100 : 20 * Math.Log10(peak);
        }
    }

    public void Dispose()
    {
        // Wartet auf den Aufnahme-Thread, das soll die Oberfläche nicht anhalten
        _ = Task.Run(() =>
        {
            try
            {
                _capture.StopRecording();
                _capture.Dispose();
                _device.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error("Mikro-Test beenden", ex);
            }
        });
    }
}

/// <summary>Liegender Pegel aus kleinen Blöcken, Farben wie im Mixer.</summary>
internal sealed class LevelBar : FrameworkElement
{
    private const int Blocks = 48;
    private const double Bottom = -60;
    private static readonly Brush Green = Frozen(0x45, 0xDD, 0x74), Yellow = Frozen(0xF2, 0xC5, 0x3D), Red = Frozen(0xFF, 0x4B, 0x58);
    private double _shown = -100;

    public LevelBar() => Height = 14;

    /// <summary>Rauf sofort, runter langsam. Alle 40 ms aufrufen.</summary>
    public void Show(double db)
    {
        _shown = Math.Max(db, _shown - 1.4);
        InvalidateVisual();
    }

    public void Clear()
    {
        _shown = -100;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext d)
    {
        var step = ActualWidth / Blocks;
        for (var i = 0; i < Blocks; i++)
        {
            var db = Bottom - Bottom * (i + 1) / Blocks;
            if (_shown < db)
            {
                d.PushOpacity(0.22);
            }

            d.DrawRoundedRectangle(db > -9 ? Red : db > -20 ? Yellow : Green, null, new Rect(i * step, 0, Math.Max(1, step - 2), ActualHeight), 1.5, 1.5);
            if (_shown < db)
            {
                d.Pop();
            }
        }
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
