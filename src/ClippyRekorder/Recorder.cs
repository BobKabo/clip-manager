using ObsKit.NET;
using ObsKit.NET.Audio;
using ObsKit.NET.Core;
using ObsKit.NET.Encoders;
using ObsKit.NET.Hotkeys;
using ObsKit.NET.Native.Types;
using ObsKit.NET.Outputs;
using ObsKit.NET.Platform;
using ObsKit.NET.Scenes;
using ObsKit.NET.Sources;
using ObsSettings = ObsKit.NET.Core.Settings;

namespace ClippyRekorder;

/// <summary>
/// Der eigentliche Rekorder: startet den OBS-Kern, baut Bild und Tonspuren auf und hält die letzten Sekunden im Speicher.
/// Start, Apply und Dispose immer vom selben Thread aufrufen.
/// </summary>
public sealed class Recorder : IDisposable
{
    /// <summary>H.264 in der Grafikkarte geht nur bis zu dieser Breite.</summary>
    private const int MaxVideoWidth = 4096;
    private const int Fps = 60;
    private const int AudioBitrate = 160;
    private const string FilePrefix = "Replay";
    private static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(30);

    /// <summary>OBS 31+: NVENC-Encoder, der das Bild direkt auf der Grafikkarte lässt.</summary>
    private const string NvencH264 = "obs_nvenc_h264_tex";

    private readonly List<Source> _sources = [];
    private readonly SemaphoreSlim _saving = new(1, 1);
    private ObsContext? _obs;
    private RegisteredHotkey? _hotkey;
    private Scene? _scene;
    private GameCapture? _game;
    private ReplayBuffer? _buffer;
    private Size _canvas;
    private int _clipSeconds;

    private IReadOnlyCollection<string> _notGames = [];

    /// <summary>Leiser ist nur noch digitale Stille (dB). Echte Mikros rauschen lauter, auch wenn niemand redet.</summary>
    private const float MicSilenceDb = -88;
    private AudioInputCapture? _mic;
    private string? _micDevice;
    private AudioMeter? _micMeter;
    private DateTime _micStarted;
    private long _micHeard; // Ticks, geschrieben vom Ton-Thread

    /// <summary>Das erkannte Spiel. OBS hat sein Bild erst etwas später (<see cref="CurrentGame"/>).</summary>
    private Game? _target;
    private DateTime _targetSince;
    private string? _candidate;

    // Fürs Benennen: Wer nach dem Beenden des Spiels noch schnell clippt, hat das Spiel trotzdem im Clip
    private string? _lastGame;
    private DateTime _lastGameSeen;

    /// <summary>Meldet einen Schreibfehler aus dem OBS-Protokoll an den laufenden Speichervorgang, OBS schickt dafür kein Signal.</summary>
    private volatile TaskCompletionSource<string?>? _saveFailed;

    /// <summary>Clip-Taste gedrückt. Kommt von einem OBS-Thread.</summary>
    public event Action? HotkeyPressed;

    /// <summary>Das erkannte Spiel wurde geschlossen. Kommt aus <see cref="LookForGame"/>.</summary>
    public event Action? GameEnded;

    /// <summary>Der Puffer hat neu angefangen, weil vorher kein Spiel zu sehen war. Kommt aus <see cref="LookForGame"/>.</summary>
    public event Action? BufferEmptied;

    public bool IsRunning => _buffer?.IsActive == true;

    /// <summary>Name des erkannten Spiels, auch wenn sein Bild noch fehlt. null = keins.</summary>
    public string? FoundGame => _target?.Name;

    /// <summary>Fenstertitel des erkannten Spiels.</summary>
    public string? FoundTitle => _target?.Title;

    /// <summary>Datei des erkannten Spiels, z. B. „RocketLeague.exe“.</summary>
    public string? FoundExecutable => _target?.Exe;

    /// <summary>So lange ist das Spiel schon erkannt.</summary>
    public TimeSpan FoundFor => _target is null ? TimeSpan.Zero : DateTime.UtcNow - _targetSince;

    /// <summary>Name des Spiels, das gerade aufgenommen wird, null = keins. Beim ganzen Bildschirm reicht, dass es läuft.</summary>
    public string? CurrentGame => _game is { IsHooked: false } ? null : _target?.Name;

    /// <summary>Name des Spiels, das noch im Puffer zu sehen ist, auch wenn es gerade beendet wurde.</summary>
    public string? RecentGame =>
        CurrentGame ?? (IsGameInBuffer ? _lastGame : null);

    /// <summary>War in den letzten Sekunden ein Spiel zu sehen? Sonst ist beim Aufnehmen von Spielen alles im Puffer schwarz.</summary>
    private bool IsGameInBuffer => _lastGame is not null && DateTime.UtcNow - _lastGameSeen < TimeSpan.FromSeconds(_clipSeconds);

    /// <summary>So lange kommt vom Mikro schon gar nichts an, auch wenn es abgesteckt ist. null = Mikro nicht eingestellt.</summary>
    public TimeSpan? MicSilence => _micMeter is null ? null
        : DateTime.UtcNow - (MicHeard ? new DateTime(Interlocked.Read(ref _micHeard), DateTimeKind.Utc) : _micStarted);

    /// <summary>Kam seit dem Start der Aufnahme schon Ton vom Mikro?</summary>
    public bool MicHeard => Interlocked.Read(ref _micHeard) != 0;

    public string EncoderName { get; private set; } = "";

    /// <summary>Namen der Tonspuren im Clip, Spur 1 zuerst.</summary>
    public IReadOnlyList<string> Tracks { get; private set; } = [];

    /// <summary>Startet den OBS-Kern. <paramref name="monitor"/> ist die Größe des Hauptmonitors in echten Pixeln.</summary>
    public void Start(Size monitor)
    {
        var folder = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(folder, "obs.dll")))
        {
            throw new RecorderException(Texts.T("Der Aufnahme-Kern fehlt. Installier Clippy bitte neu."));
        }

        _canvas = Even(monitor);

        // OBS sucht die Dateien für Vulkan-Spiele beim Laden unter „..\..\core“, weil obs64.exe sonst in bin\64bit läuft
        var before = Environment.CurrentDirectory;
        Environment.CurrentDirectory = Path.Combine(folder, "data", "libobs");
        try
        {
            _obs = Obs.Initialize(config => config
                .WithDataPath(Path.Combine(folder, "data", "libobs"))
                .WithModulePath(Path.Combine(folder, "core", "%module%"), Path.Combine(folder, "core", "%module%", "data"))
                .WithModuleConfigPath(Path.Combine(RecorderSettings.DataFolder, "module"))
                .WithVideo(SetVideo)
                .WithAudio(a => a.WithSampleRate(48000))
                .WithLogging((level, message) => OnObsLog($"[OBS {level}] {message}"))
                .WithCrashHandler(message => Log.Write($"[OBS ABSTURZ] {message}")));
        }
        finally
        {
            Environment.CurrentDirectory = before;
        }

        // Sonst räumt ObsKit den Puffer beim Anhalten selbst weg, während wir ihn noch halten
        Obs.AutoDispose = false;
        Log.Write($"OBS-Kern {Obs.Version}");

        _hotkey = Obs.RegisterHotkey("clippy_clip", "Clip speichern", pressed =>
        {
            if (pressed)
            {
                HotkeyPressed?.Invoke();
            }
        });
    }

    private void SetVideo(VideoSettings video)
    {
        var output = _canvas;
        if (output.Width > MaxVideoWidth)
        {
            output = Even(new Size(MaxVideoWidth, (int)((long)_canvas.Height * MaxVideoWidth / _canvas.Width)));
        }

        video.BaseResolution((uint)_canvas.Width, (uint)_canvas.Height)
            .OutputResolution((uint)output.Width, (uint)output.Height)
            .Fps(Fps);
        Log.Write($"Bild {_canvas.Width}x{_canvas.Height}, Video {output.Width}x{output.Height}");
    }

    private static Size Even(Size size) => new(size.Width & ~1, size.Height & ~1);

    private void OnObsLog(string message)
    {
        Log.Write(message);
        if (_saveFailed is { } failed && (message.Contains("Could not write packet") || message.Contains("Could not write headers")
            || message.Contains("Failed to create process pipe")))
        {
            failed.TrySetException(new RecorderException(Texts.T("Die Datei ließ sich nicht schreiben. Ist der Datenträger voll oder der Ordner gesperrt?")));
        }
    }

    /// <summary>Übernimmt die Einstellungen und startet den Puffer neu. Was bis dahin im Puffer war, ist weg.</summary>
    public void Apply(RecorderSettings settings, Size monitor)
    {
        // Nicht mitten im Speichern den Puffer wegziehen
        if (!_saving.Wait(TimeSpan.FromSeconds(30)))
        {
            throw new RecorderException(Texts.T("Der letzte Clip wird noch gespeichert."));
        }

        try
        {
            TearDown();
            Directory.CreateDirectory(settings.ClipFolder);
            if (Even(monitor) != _canvas)
            {
                _canvas = Even(monitor);
                Obs.SetVideo(SetVideo);
            }

            _lastGame = null; // Der Puffer fängt leer an
            _clipSeconds = settings.ClipSeconds;
            string?[] apps = [settings.MusicApp, settings.BrowserApp, settings.VoiceApp];
            _notGames = [.. settings.NotGames, .. apps.OfType<string>()];
            _hotkey!.Bind(new ObsKeyCombination(Enum.Parse<ObsKey>(settings.Hotkey)));
            BuildSources(settings);
            StartBuffer(settings);
        }
        catch
        {
            TearDown();
            throw;
        }
        finally
        {
            _saving.Release();
        }
    }

    /// <summary>Schaut, welches Spiel vorne ist, und nimmt es auf. Etwa jede Sekunde aufrufen, vom selben Thread wie <see cref="Apply"/>.</summary>
    public void LookForGame()
    {
        if (_scene is null)
        {
            return;
        }

        if (CurrentGame is { } current)
        {
            if (_game is not null && !IsGameInBuffer && !EmptyBuffer())
            {
                return; // Gleich nochmal
            }

            _lastGame = current;
            _lastGameSeen = DateTime.UtcNow;
        }

        if (_target is not null && !GameFinder.IsRunning(_target))
        {
            Log.Write($"Spiel beendet: {_target.Name}");
            SetTarget(null);
            GameEnded?.Invoke();
        }

        // Erst beim zweiten Mal zählt es, sonst reicht schon ein kurz aufblitzendes Fenster
        var found = GameFinder.InForeground(_notGames);
        var settled = found is not null && found.Path == _candidate;
        _candidate = found?.Path;
        if (!settled || found!.Path == _target?.Path)
        {
            return;
        }

        // Ein unbekanntes Vollbild-Programm verdrängt kein Spiel, das gerade aufgenommen wird
        if (found.Certain || CurrentGame is null)
        {
            Log.Write($"Spiel erkannt: {found.Name} ({found.Exe}){(found.Certain ? "" : ", nur wegen Vollbild")}");
            SetTarget(found);
        }
    }

    /// <summary>
    /// Wirft das schwarze Warten aufs Spiel weg, sonst fängt jeder Clip aus der ersten Minute damit an. false = es wird gerade gespeichert.
    /// Startet der Puffer nicht wieder, ist <see cref="IsRunning"/> false und <see cref="Engine"/> baut alles neu auf.
    /// </summary>
    private bool EmptyBuffer()
    {
        if (_buffer is not { } buffer || !_saving.Wait(0))
        {
            return false;
        }

        try
        {
            if (!buffer.Stop(timeoutMs: 5000))
            {
                buffer.ForceStop();
            }

            Log.Write(buffer.Start() ? "Puffer fängt mit dem Spiel neu an" : $"Puffer startet nicht wieder: {buffer.LastError ?? "ohne Angabe"}");
        }
        finally
        {
            _saving.Release();
        }

        BufferEmptied?.Invoke();
        return true;
    }

    private void SetTarget(Game? game)
    {
        _target = game;
        _targetSince = DateTime.UtcNow;
        _game?.SetWindow(game is null ? "" : WindowSpec.Build(game.Title, game.WindowClass, game.Exe));
    }

    /// <summary>Schreibt die letzten Sekunden in eine Datei. null = es wird schon gespeichert.</summary>
    public async Task<string?> SaveClipAsync()
    {
        if (!await _saving.WaitAsync(0).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var buffer = _buffer ?? throw new RecorderException(Texts.T("Der Rekorder läuft nicht."));
            var game = RecentGame;
            var tracks = Tracks;
            _saveFailed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            string? path;
            try
            {
                path = await (await Task.WhenAny(buffer.SaveAsync(SaveTimeout), _saveFailed.Task).ConfigureAwait(false)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Eine verspätete Fertig-Meldung würde sonst zum nächsten Clip zählen. Der Puffer muss neu gestartet werden.
                buffer.ForceStop();
                throw new RecorderException(Texts.T("Das Speichern hat zu lange gedauert. Der Puffer startet neu."));
            }
            finally
            {
                _saveFailed = null;
            }

            if (path is null || !Mp4File.IsComplete(path))
            {
                TryDelete(path);
                throw new RecorderException(Texts.T("Die Datei ist unvollständig. Ist der Datenträger voll?"));
            }

            try
            {
                Mp4File.NameTracks(path, tracks);
            }
            catch (IOException ex)
            {
                Log.Write($"Spurnamen fehlen im Clip: {ex.Message}");
            }

            path = NameAfterGame(path, game);
            Log.Write($"Clip gespeichert: {Path.GetFileName(path)}, {new FileInfo(path).Length / 1024} KB, Spiel: {game ?? "keins"}");
            return path;
        }
        finally
        {
            _saving.Release();
        }
    }

    private static void TryDelete(string? path)
    {
        try
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Kaputte Datei bleibt liegen: {ex.Message}");
        }
    }

    /// <summary>„Replay 2026-12-26 …“ wird zu „Rocket League 2026-12-26 …“. Clippy sortiert danach die Bibliothek nach Spielen.</summary>
    private static string NameAfterGame(string path, string? game)
    {
        if (game is null)
        {
            return path;
        }

        var target = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileName(path).Replace(FilePrefix, game));
        try
        {
            File.Move(path, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Clip behält seinen Namen: {ex.Message}");
            return path;
        }
    }

    private void BuildSources(RecorderSettings settings)
    {
        var tracks = new List<string> { "Alles" };
        uint channel = 1; // Kanal 0 ist das Bild

        // Nimmt eine Ton-Quelle auf eine eigene Spur und, wenn gewünscht, zusätzlich auf Spur 1 (alles)
        void AddTrack(string name, bool inMix, Source source)
        {
            tracks.Add(name);
            source.SetAudioTracks(inMix ? [1, tracks.Count] : [tracks.Count]);
            _sources.Add(source);
            Obs.SetOutputSource(channel++, source);
        }

        _scene = Obs.Scenes.Create("Clippy");
        var game = settings.Picture == PictureSource.Game;
        if (game)
        {
            // Bewusst nicht „jedes Vollbild-Programm“: Damit nimmt OBS auch Browser und Videoplayer auf
            _game = new GameCapture("Spiel", GameCapture.CaptureMode.SpecificWindow).SetCaptureAudio();
            _game.Hooked += g => Log.Write($"Bild vom Spiel da: {g.HookedExecutable}");
            _game.Unhooked += _ => Log.Write("Bild vom Spiel weg");
            tracks.Add("Spiel");
            _game.SetAudioTracks(1, tracks.Count);
            AddPicture(_game);
        }
        else
        {
            AddPicture(MonitorCapture.FromPrimary("Bildschirm"));
            AddTrack("PC-Ton", inMix: true, AudioOutputCapture.FromDefault("PC-Ton"));
        }

        if (settings.Microphone)
        {
            _micDevice = settings.MicrophoneDevice;
            _mic = _micDevice is null ? AudioInputCapture.FromDefault("Mikro") : AudioInputCapture.FromDevice(_micDevice, "Mikro");
            _mic.VolumeDb = settings.MicrophoneDb;
            AddTrack("Mikro", inMix: true, _mic);
            ListenTo(_mic);
        }

        // Beim Bildschirm steckt der Ton dieser Programme schon im PC-Ton: nicht doppelt auf Spur 1
        foreach (var (name, exe) in new[]
        {
            ("Discord", settings.VoiceApp), ("Musik", settings.MusicApp), ("Browser", settings.BrowserApp),
        })
        {
            if (exe is not null)
            {
                Log.Write($"Tonspur {name}: {exe}");
                AddTrack(name, inMix: game, ApplicationAudioCapture.FromExecutable(exe, name));
            }
        }

        Obs.SetOutputSource(0, _scene);
        Tracks = tracks;
    }

    /// <summary>Anderes Mikro oder andere Lautstärke, der Puffer läuft dabei weiter. Vom selben Thread wie <see cref="Apply"/>.</summary>
    public void SetMic(RecorderSettings settings)
    {
        if (_mic is null)
        {
            return; // Gerade läuft nichts, Apply nimmt gleich die neuen Werte
        }

        _mic.VolumeDb = settings.MicrophoneDb;
        if (settings.MicrophoneDevice != _micDevice)
        {
            _micDevice = settings.MicrophoneDevice;
            _mic.SetDevice(_micDevice ?? "default");
            ResetMicSilence();
        }

        Log.Write($"Mikro: {_micDevice ?? "Standard"}, {settings.MicrophoneDb} dB");
    }

    private void ResetMicSilence()
    {
        _micStarted = DateTime.UtcNow;
        Interlocked.Exchange(ref _micHeard, 0);
    }

    private void ListenTo(Source mic)
    {
        ResetMicSilence();
        _micMeter = new AudioMeter(FaderType.Log);
        _micMeter.LevelsUpdated += (_, levels) =>
        {
            // Vor dem Regler gemessen, sonst gälte ein leise gestelltes Mikro als stumm
            foreach (var peak in levels.InputPeak)
            {
                if (peak > MicSilenceDb)
                {
                    Interlocked.Exchange(ref _micHeard, DateTime.UtcNow.Ticks);
                    return;
                }
            }
        };
        _micMeter.AttachSource(mic);
    }

    private void AddPicture(Source source)
    {
        _sources.Add(source);
        _scene!.AddSource(source).SetBounds(ObsBoundsType.ScaleInner, _canvas.Width, _canvas.Height);
    }

    private void StartBuffer(RecorderSettings settings)
    {
        foreach (var create in VideoEncoders(settings.Bitrate))
        {
            var encoder = create();

            // OBS wirft immer ganze Abschnitte zwischen zwei Schlüsselbildern weg. Mit 1 s stimmt die Clip-Länge.
            encoder.Update(s => s.Set("keyint_sec", 1));
            var buffer = CreateBuffer(settings, encoder);
            if (buffer.Start())
            {
                _buffer = buffer;
                EncoderName = encoder.DisplayName ?? encoder.TypeId ?? "";
                Log.Write($"Puffer läuft: {settings.ClipSeconds} s, {EncoderName}, Spuren: {string.Join(", ", Tracks)}");
                return;
            }

            Log.Write($"{encoder.TypeId} startet nicht: {buffer.LastError ?? "ohne Angabe"}");
            buffer.Dispose();
        }

        throw new RecorderException(Texts.T("Weder die Grafikkarte noch der Prozessor kann gerade aufnehmen. Schließ andere Aufnahme-Programme und versuch es nochmal."));
    }

    /// <summary>Erst die Grafikkarte, zuletzt der Prozessor. Manche melden sich an, starten dann aber doch nicht.</summary>
    private static IEnumerable<Func<VideoEncoder>> VideoEncoders(int bitrate)
    {
        if (EncoderInfo.IsAvailable(NvencH264))
        {
            yield return () =>
            {
                using var options = new ObsSettings();
                options.Set("rate_control", "VBR");
                options.Set("bitrate", bitrate);
                options.Set("max_bitrate", bitrate * 5 / 4);
                options.Set("preset", "p5");
                return new VideoEncoder(NvencH264, "Video", options);
            };
        }

        if (EncoderInfo.IsAvailable(VideoEncoder.Types.AmfH264))
        {
            yield return () => VideoEncoder.CreateAmfH264("Video", bitrate, rateControl: RateControl.VBR);
        }

        if (EncoderInfo.IsAvailable(VideoEncoder.Types.QsvH264))
        {
            yield return () => VideoEncoder.CreateQsvH264("Video", bitrate, rateControl: RateControl.VBR);
        }

        yield return () => VideoEncoder.CreateX264("Video", bitrate);
    }

    private ReplayBuffer CreateBuffer(RecorderSettings settings, VideoEncoder encoder)
    {
        // Platz für Bild und alle Tonspuren plus Luft, sonst wird der Clip kürzer als eingestellt
        var kilobits = settings.Bitrate * 5 / 4 + Tracks.Count * AudioBitrate;
        var megabytes = (int)(kilobits / 8.0 / 1000 * settings.ClipSeconds * 1.25) + 64;

        var buffer = new ReplayBuffer("Clippy", settings.ClipSeconds + 1, megabytes)
            .SetDirectory(settings.ClipFolder)
            .SetFilenameFormat($"{FilePrefix} %CCYY-%MM-%DD %hh-%mm-%ss")
            .WithVideoEncoder(encoder, takeOwnership: true);
        buffer.Update(s => s.Set("extension", "mp4").Set("allow_spaces", true));
        for (var i = 0; i < Tracks.Count; i++)
        {
            buffer.WithAudioEncoder(AudioEncoder.CreateAac(Tracks[i], AudioBitrate, i), takeOwnership: true, track: i);
        }

        return buffer;
    }

    private void TearDown()
    {
        if (_buffer is { } buffer)
        {
            if (!buffer.Stop(timeoutMs: 5000))
            {
                buffer.ForceStop();
            }

            buffer.Dispose();
            _buffer = null;
        }

        if (_obs is not null)
        {
            for (uint channel = 0; channel <= _sources.Count; channel++)
            {
                Obs.ClearOutputSource(channel);
            }
        }

        _micMeter?.Dispose();
        _micMeter = null;
        _mic = null;
        _scene?.Dispose();
        _scene = null;
        _game = null;
        _target = null;
        _candidate = null;
        foreach (var source in _sources)
        {
            source.Dispose();
        }

        _sources.Clear();
        if (_obs is not null)
        {
            // OBS räumt im Hintergrund auf. Ohne Warten hält der alte Spiel-Haken das Spiel noch fest.
            Obs.WaitForDestroyQueue();
        }
    }

    public void Dispose()
    {
        // Einen Clip, der gerade geschrieben wird, noch fertig werden lassen
        _saving.Wait(TimeSpan.FromSeconds(15));
        TearDown();
        _hotkey?.Dispose();
        _hotkey = null;
        _obs?.Dispose();
        _obs = null;
    }
}

/// <summary>Fehler mit einer Meldung, die man dem Nutzer so zeigen kann.</summary>
public sealed class RecorderException(string message) : Exception(message);
