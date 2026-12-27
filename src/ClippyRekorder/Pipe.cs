using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClippyRekorder.Native;
using Microsoft.Win32.SafeHandles;

namespace ClippyRekorder;

/// <summary>
/// Verbindung zu Clippy und zum Tray-Programm (benannte Pipe nur auf diesem PC, nur für denselben Benutzer). Jede Zeile ist ein kleines JSON:
/// Hin <c>{"cmd":"clip"}</c>, zurück eine Antwort mit derselben <c>n</c>. Mit <c>{"cmd":"levels","on":true}</c> kommen dazu laufend Pegel.
/// Nach draußen ins Internet geht hier nichts.
/// </summary>
internal sealed partial class Pipe(Engine engine)
{
    /// <summary>
    /// Mit Sitzung und Benutzer: Pipes gelten für den ganzen PC. Sind zwei Leute angemeldet, hat so jeder seine eigene, und keiner kann sich
    /// für den anderen ausgeben.
    /// </summary>
    private static readonly string Name = OperatingSystem.IsWindows() ? OwnName() : "ClippyRekorder";
    private const int MaxConnections = 8;

    /// <summary>Länger ist keine echte Nachricht (Einstellungen mit VST-Zustand können groß sein).</summary>
    private const int MaxLine = 16 * 1024 * 1024;

    private static readonly TimeSpan LevelTime = TimeSpan.FromMilliseconds(33);
    private static bool _created;
    private int _watching;

    public void Start() => _ = AcceptAsync();

    [SupportedOSPlatform("windows")]
    private static string OwnName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        return $"ClippyEytRekorder-{process.SessionId}-{identity.User!.Value}";
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = Create();
                await pipe.WaitForConnectionAsync();
                _ = ServeAsync(pipe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
            {
                Log.Write($"Verbindung: {ex.Message}");
                pipe?.Dispose();
                await Task.Delay(1000);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        var client = new Client(pipe);
        try
        {
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
            while (await reader.ReadLineAsync() is { } line)
            {
                if (line.Length > MaxLine)
                {
                    break;
                }

                JsonObject? message = null;
                try
                {
                    message = JsonNode.Parse(line) as JsonObject;
                }
                catch (JsonException)
                {
                    // Unsinn überspringen
                }

                if (message is not null)
                {
                    engine.Post(() => Handle(client, message));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Clippy ist zu
        }

        client.Dispose();

        // Auch das der Reihe nach: Ein Befehl von eben, der noch wartet, würde die Pegel sonst gleich wieder einschalten
        engine.Post(() =>
        {
            SetLevels(client, false);
            if (client.Testing)
            {
                engine.SetTest(false);
            }

            if (client.HotkeysOff)
            {
                engine.HotkeysOff = false;
            }
        });
    }

    /// <summary>Läuft auf dem Aufnahme-Thread, denn dort darf man OBS anfassen.</summary>
    private void Handle(Client client, JsonObject message)
    {
        var answer = new JsonObject { ["n"] = message["n"]?.DeepClone(), ["ok"] = true };
        try
        {
            switch (Text(message, "cmd"))
            {
                case "reload":
                    engine.Reload();
                    break;
                case "clip":
                    engine.SaveClip();
                    break;
                case "retry":
                    engine.TryAgain();
                    break;
                case "pause":
                    engine.SetPaused(Flag(message, "on"));
                    break;
                case "volume":
                    engine.SetVolume(Text(message, "key"), (float)Real(message, "volume"), Flag(message, "muted"));
                    break;
                case "test":
                    client.Testing = Flag(message, "on") && !client.IsGone;
                    engine.SetTest(client.Testing);
                    break;
                case "levels":
                    SetLevels(client, Flag(message, "on") && !client.IsGone);
                    break;
                case "hotkeys":
                    client.HotkeysOff = !Flag(message, "on") && !client.IsGone;
                    engine.HotkeysOff = client.HotkeysOff;
                    break;
                case "state":
                    answer["data"] = engine.State();
                    break;
                case "catalog":
                    answer["data"] = Describe.Catalog();
                    break;
                case "page":
                    answer["data"] = Describe.Page(Text(message, "kind"), Text(message, "id"), message["settings"] as JsonObject ?? []);
                    answer["ok"] = answer["data"] is not null;
                    break;
                case "quit":
                    engine.Quit();
                    break;
                default:
                    answer["ok"] = false;
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"{Text(message, "cmd")}: {ex}");
            answer["ok"] = false;
        }

        if (message["n"] is not null)
        {
            client.Send(answer);
        }
    }

    private void SetLevels(Client client, bool on)
    {
        if (client.Levels == on)
        {
            return;
        }

        client.Levels = on;
        if (on)
        {
            engine.LevelsWanted = Interlocked.Increment(ref _watching) > 0;
            _ = SendLevelsAsync(client);
        }
        else
        {
            engine.LevelsWanted = Interlocked.Decrement(ref _watching) > 0;
            engine.Post(engine.MeasureOnlyIfWanted);
        }
    }

    private async Task SendLevelsAsync(Client client)
    {
        using var timer = new PeriodicTimer(LevelTime);
        while (client.Levels && await timer.WaitForNextTickAsync())
        {
            // Kommt Clippy nicht hinterher, fällt ein Bild aus, statt dass sich alles staut
            if (!client.IsBusy)
            {
                engine.Post(() =>
                {
                    if (client.Levels)
                    {
                        client.Send(new JsonObject { ["levels"] = engine.Levels() });
                    }
                });
            }
        }
    }

    private static string Text(JsonObject message, string name) => message[name] is JsonValue v && v.TryGetValue(out string? s) ? s : "";

    private static bool Flag(JsonObject message, string name) => message[name] is JsonValue v && v.TryGetValue(out bool b) && b;

    private static double Real(JsonObject message, string name) => message[name] is JsonValue v && v.TryGetValue(out double d) ? d : 0;

    /// <summary>Jemand, der gerade verbunden ist.</summary>
    private sealed class Client(NamedPipeServerStream pipe) : IDisposable
    {
        private readonly Lock _gate = new();
        private Task _last = Task.CompletedTask;
        private int _waiting;

        public volatile bool Levels;
        public volatile bool HotkeysOff;

        /// <summary>Macht gerade einen Test-Clip. Geht Clippy dabei zu, ist auch der Test vorbei.</summary>
        public volatile bool Testing;

        public bool IsBusy => Volatile.Read(ref _waiting) > 1;

        /// <summary>Schickt im Hintergrund: Der Aufnahme-Thread wartet nie auf Clippy.</summary>
        public void Send(JsonObject message)
        {
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString() + "\n");
            Interlocked.Increment(ref _waiting);
            lock (_gate)
            {
                _last = WriteAsync(_last, bytes);
            }
        }

        private async Task WriteAsync(Task before, byte[] bytes)
        {
            await before;
            try
            {
                await pipe.WriteAsync(bytes);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // Clippy ist zu
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
            }
        }

        public volatile bool IsGone;

        public void Dispose()
        {
            IsGone = true;
            pipe.Dispose();
        }
    }

    // ---------- Pipe anlegen ----------

    /// <summary>
    /// Nur der eigene Benutzer kommt dran, übers Netz niemand. Läuft die Aufnahme als Administrator, soll Clippy (ohne Admin) sie trotzdem
    /// bedienen können, dafür sorgt die „mittlere“ Stufe im Text unten.
    /// </summary>
    private static unsafe NamedPipeServerStream Create()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new NamedPipeServerStream(Path.Combine(Files.LogFolder, "rekorder.sock"), PipeDirection.InOut, MaxConnections, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        }

        using var identity = WindowsIdentity.GetCurrent();
        var rights = $"O:{identity.User!.Value}D:P(D;;GA;;;NU)(A;;GA;;;{identity.User.Value})S:(ML;;NW;;;ME)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(rights, 1, out var descriptor, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var attributes = new SecurityAttributes { Length = sizeof(SecurityAttributes), Descriptor = descriptor };

            // Beide Richtungen, überlappend; Nachrichten von anderen PCs ablehnen. Die erste muss wirklich die erste sein (0x80000):
            // Gibt es den Namen schon, gehört er nicht uns
            var handle = CreateNamedPipe($@"\\.\pipe\{Name}", 0x3 | 0x40000000 | (_created ? 0u : 0x80000u), 0x8, MaxConnections, 65536, 65536, 0, &attributes);
            if (handle == -1)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            _created = true;

            return new NamedPipeServerStream(PipeDirection.InOut, true, false, new SafePipeHandle(handle, true));
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint Descriptor;
        public int Inherit;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text, uint revision, out nint descriptor, nint size);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial nint CreateNamedPipe(string name, uint mode, uint pipeMode, uint instances, uint outBuffer, uint inBuffer, uint timeout, SecurityAttributes* attributes);
}
