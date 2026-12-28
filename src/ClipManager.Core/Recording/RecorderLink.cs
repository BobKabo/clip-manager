using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClipManager.Core.Recording;

/// <summary>
/// Leitung von Clippy zum Aufnahme-Programm (benannte Pipe auf diesem PC): Befehle, Pegel, Einstellseiten aus OBS. Verbindet sich von selbst
/// neu, wenn die Aufnahme neu startet. Alle Ereignisse kommen aus einem Hintergrund-Thread.
/// </summary>
public sealed class RecorderLink : IAsyncDisposable
{
    /// <summary>Für jeden Benutzer und jede Anmeldung eine eigene, damit sich niemand anders dafür ausgeben kann.</summary>
    public static string PipeName { get; } = ReadName();

    /// <summary>Leiser zeigt die Anzeige nichts mehr an (dB).</summary>
    private const double Silence = -100;

    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(8);

    private readonly string _name;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _waiting = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private Task _loop = Task.CompletedTask;
    private int _number;
    private bool _levels;

    public RecorderLink(string? name = null) => _name = name ?? PipeName;

    private static string ReadName()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "ClippyRekorder";
        }

        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        return $"ClippyEytRekorder-{process.SessionId}-{identity.User!.Value}";
    }

    /// <summary>Pegel je Quelle in dB: Spitze links, rechts, Mittel links, rechts.</summary>
    public event Action<IReadOnlyDictionary<string, double[]>>? Levels;

    /// <summary>Verbunden oder wieder getrennt.</summary>
    public event Action<bool>? Connected;

    public bool IsConnected => _pipe?.IsConnected == true;

    public void Start() => _loop = Task.Run(RunAsync);

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
                await pipe.ConnectAsync(2000, _stop.Token);
                if (OperatingSystem.IsWindows() && !IsOurs(pipe))
                {
                    await Task.Delay(5000, _stop.Token);
                    continue;
                }

                _pipe = pipe;
                Connected?.Invoke(true);
                if (_levels)
                {
                    await SendAsync("levels", new JsonObject { ["on"] = true });
                }

                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
                while (await reader.ReadLineAsync(_stop.Token) is { } line)
                {
                    Receive(line);
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // Läuft gerade nicht, gleich nochmal
            }

            if (_pipe is not null)
            {
                _pipe = null;
                foreach (var number in _waiting.Keys)
                {
                    if (_waiting.TryRemove(number, out var waiting))
                    {
                        waiting.TrySetCanceled();
                    }
                }

                Connected?.Invoke(false);
            }

            await Task.Delay(700, _stop.Token).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    /// <summary>Hat wirklich derselbe Benutzer die Pipe angelegt?</summary>
    [SupportedOSPlatform("windows")]
    private static bool IsOurs(NamedPipeClientStream pipe)
    {
        using var identity = WindowsIdentity.GetCurrent();
        try
        {
            return pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && owner == identity.User;
        }
        catch (Exception ex) when (ex is not IOException)
        {
            return false; // Lässt sich nicht nachsehen, dann lieber nicht reden
        }
    }

    private void Receive(string line)
    {
        JsonObject? message;
        try
        {
            message = JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return;
        }

        if (message?["levels"] is JsonObject levels)
        {
            Levels?.Invoke(levels.Where(l => l.Value is JsonArray { Count: 4 })
                .ToDictionary(l => l.Key, l => l.Value!.AsArray().Select(v => ObsValue.Number(v) ?? Silence).ToArray()));
        }
        else if (message?["n"] is JsonValue n && n.TryGetValue(out int number) && _waiting.TryRemove(number, out var waiting))
        {
            waiting.TrySetResult(message);
        }
    }

    /// <summary>Befehl schicken und auf die Antwort warten. null = keine Verbindung oder es ging nicht.</summary>
    public async Task<JsonObject?> AskAsync(string command, JsonObject? values = null)
    {
        var number = Interlocked.Increment(ref _number);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[number] = answer;
        try
        {
            if (!await SendAsync(command, values, number))
            {
                return null;
            }

            var result = await answer.Task.WaitAsync(AnswerTime);
            return result["ok"] is JsonValue ok && ok.TryGetValue(out bool good) && good ? result : null;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            _waiting.TryRemove(number, out _);
        }
    }

    /// <summary>Befehl ohne Antwort.</summary>
    public async Task<bool> SendAsync(string command, JsonObject? values = null, int? number = null)
    {
        if (_pipe is not { IsConnected: true } pipe)
        {
            return false;
        }

        var message = values is null ? [] : (JsonObject)values.DeepClone();
        message["cmd"] = command;
        if (number is not null)
        {
            message["n"] = number;
        }

        await _sending.WaitAsync();
        try
        {
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(message.ToJsonString() + "\n"), _stop.Token);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>Pegel nur, solange jemand hinschaut. Gilt auch nach einem Neustart der Aufnahme weiter.</summary>
    public Task ShowLevelsAsync(bool on)
    {
        _levels = on;
        return SendAsync("levels", new JsonObject { ["on"] = on });
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _pipe?.Dispose();
        await _loop;
    }
}
