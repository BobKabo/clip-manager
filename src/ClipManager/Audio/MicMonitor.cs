using System.Runtime.InteropServices;
using ClipManager.Core;
using ClipManager.Core.Recording;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ClipManager.Audio;

public sealed record MicDevice(string Id, string Name);

public enum MicMonitorState
{
    Opening,
    Listening,
    /// <summary>Abgesteckt, ausgeschaltet oder gar kein Mikro da.</summary>
    Missing,
    /// <summary>In Windows gesperrt (Datenschutz → Mikrofon).</summary>
    Denied,
    Failed,
}

/// <summary>
/// Hört beim gewählten Mikro mit, damit die Einstellungen den Ausschlag zeigen können. Hört dasselbe wie die Aufnahme, aber unabhängig von ihr
/// (die ist ein eigenes Programm und nimmt nur auf). Nichts davon wird gespeichert. Läuft nur, solange die Seite zu sehen ist.
/// </summary>
public sealed class MicMonitor : IDisposable
{
    private static readonly TimeSpan CheckTime = TimeSpan.FromSeconds(2);

    private const int AccessDenied = unchecked((int)0x80070005);

    private readonly string? _deviceId;
    private readonly CancellationTokenSource _cancel = new();
    private volatile MicMonitorState _state = MicMonitorState.Opening;

    /// <param name="deviceId">null = Standard-Mikro von Windows.</param>
    public MicMonitor(string? deviceId)
    {
        _deviceId = deviceId;
        _ = Task.Run(() => RunAsync(_cancel.Token));
    }

    public MicLevel Level { get; } = new();

    public MicMonitorState State => _state;

    /// <summary>Angeschlossene Mikros, nach Namen sortiert. Dauert bei manchen Treibern, deshalb im Hintergrund.</summary>
    public static Task<IReadOnlyList<MicDevice>> FindDevicesAsync() => Task.Run<IReadOnlyList<MicDevice>>(() =>
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var found = new List<MicDevice>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (device)
                {
                    found.Add(new MicDevice(device.ID, device.FriendlyName));
                }
            }

            return [.. found.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception ex) when (IsAudioError(ex))
        {
            Log.Error("Mikros suchen", ex);
            return [];
        }
    });

    public void Dispose() => _cancel.Cancel();

    /// <summary>Öffnet das Mikro und versucht es immer wieder, falls es fehlt oder zwischendurch abgesteckt wird.</summary>
    private async Task RunAsync(CancellationToken cancel)
    {
        string? logged = null;
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(cancel);
            }
            catch (Exception ex) when (IsAudioError(ex))
            {
                _state = ex.HResult == AccessDenied ? MicMonitorState.Denied : MicMonitorState.Failed;
                if (logged != ex.Message)
                {
                    logged = ex.Message;
                    Log.Error("Mikro anhören", ex);
                }
            }

            await Task.Delay(CheckTime, cancel).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Hört zu, bis Schluss ist, das Gerät weg ist oder Windows ein anderes Standard-Mikro hat.</summary>
    private async Task ListenAsync(CancellationToken cancel)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var device = Find(enumerator);
        if (device is null)
        {
            _state = MicMonitorState.Missing;
            return;
        }

        var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var recorder = new WasapiRecorderBuilder().WithDevice(device).Build();
        if (recorder.WaveFormat.BitsPerSample != 32)
        {
            throw new NotSupportedException($"Unbekanntes Tonformat: {recorder.WaveFormat}"); // Windows mischt immer in 32-Bit-Kommazahlen
        }

        recorder.DataAvailable += (buffer, flags, _, _) =>
            Level.Add(flags.HasFlag(AudioClientBufferFlags.Silent) ? [] : MemoryMarshal.Cast<byte, float>(buffer));
        recorder.RecordingStopped += (_, e) => stopped.TrySetResult(e.Exception);
        recorder.StartRecording();
        _state = MicMonitorState.Listening;

        while (!cancel.IsCancellationRequested)
        {
            await Task.WhenAny(stopped.Task, Task.Delay(CheckTime, cancel));
            if (stopped.Task.IsCompleted)
            {
                _state = MicMonitorState.Missing;
                return;
            }

            using var now = _deviceId is null ? Find(enumerator) : null;
            if (_deviceId is null && now?.ID != device.ID)
            {
                return;
            }
        }
    }

    private MMDevice? Find(MMDeviceEnumerator enumerator)
    {
        if (_deviceId is null)
        {
            // „Kommunikation“, weil auch OBS dieses als Standard nimmt
            return enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications, out var standard) ? standard : null;
        }

        try
        {
            var device = enumerator.GetDevice(_deviceId);
            if (device.State == DeviceState.Active)
            {
                return device;
            }

            device.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException)
        {
            // Windows kennt es nicht mehr
        }

        return null;
    }

    private static bool IsAudioError(Exception ex) =>
        ex is COMException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or ArgumentException or InvalidCastException;
}
