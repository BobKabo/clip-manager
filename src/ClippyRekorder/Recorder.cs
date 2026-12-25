using ObsKit.NET;
using ObsKit.NET.Encoders;
using ObsKit.NET.Hotkeys;
using ObsKit.NET.Native.Types;
using ObsKit.NET.Outputs;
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

    private static readonly string[] MediaApps = ["Spotify.exe", "chrome.exe", "firefox.exe", "opera.exe", "brave.exe"];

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

    /// <summary>Clip-Taste gedrückt. Kommt von einem OBS-Thread.</summary>
    public event Action? HotkeyPressed;

    public bool IsRunning => _buffer?.IsActive == true;

    /// <summary>exe des erfassten Spiels, null = gerade keins.</summary>
    public string? CurrentGame => _game is { IsHooked: true } game ? game.HookedExecutable : null;

    public string EncoderName { get; private set; } = "";

    /// <summary>Namen der Tonspuren im Clip, Spur 1 zuerst.</summary>
    public IReadOnlyList<string> Tracks { get; private set; } = [];

    /// <summary>Startet den OBS-Kern. <paramref name="monitor"/> ist die Größe des Hauptmonitors in echten Pixeln.</summary>
    public void Start(Size monitor)
    {
        var folder = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(folder, "obs.dll")))
        {
            throw new FileNotFoundException("Der OBS-Kern fehlt. Bitte das ZIP ganz entpacken und das Programm aus diesem Ordner starten.");
        }

        _canvas = new Size(monitor.Width & ~1, monitor.Height & ~1);
        var output = _canvas;
        if (output.Width > MaxVideoWidth)
        {
            output = new Size(MaxVideoWidth, (int)((long)_canvas.Height * MaxVideoWidth / _canvas.Width) & ~1);
        }

        _obs = Obs.Initialize(config => config
            .WithDataPath(Path.Combine(folder, "data", "libobs"))
            .WithModulePath(Path.Combine(folder, "core", "%module%"), Path.Combine(folder, "core", "%module%", "data"))
            .WithModuleConfigPath(Path.Combine(RecorderSettings.DataFolder, "module"))
            .WithVideo(v => v
                .BaseResolution((uint)_canvas.Width, (uint)_canvas.Height)
                .OutputResolution((uint)output.Width, (uint)output.Height)
                .Fps(Fps))
            .WithAudio(a => a.WithSampleRate(48000))
            .WithLogging((level, message) => Log.Write($"[OBS {level}] {message}"))
            .WithCrashHandler(message => Log.Write($"[OBS ABSTURZ] {message}")));

        // Sonst räumt ObsKit den Puffer beim Anhalten selbst weg, während wir ihn noch halten
        Obs.AutoDispose = false;
        Log.Write($"OBS-Kern {Obs.Version}, Bild {_canvas.Width}x{_canvas.Height}, Video {output.Width}x{output.Height}");

        _hotkey = Obs.RegisterHotkey("clippy_clip", "Clip speichern", pressed =>
        {
            if (pressed)
            {
                HotkeyPressed?.Invoke();
            }
        });
    }

    /// <summary>Übernimmt die Einstellungen und startet den Puffer neu. Was bis dahin im Puffer war, ist weg.</summary>
    public void Apply(RecorderSettings settings)
    {
        // Nicht mitten im Speichern den Puffer wegziehen
        if (!_saving.Wait(TimeSpan.FromSeconds(30)))
        {
            throw new InvalidOperationException("Der letzte Clip wird noch gespeichert.");
        }

        try
        {
            TearDown();
            Directory.CreateDirectory(settings.ClipFolder);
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

    /// <summary>Schreibt die letzten Sekunden in eine Datei. null = es wird schon gespeichert.</summary>
    public async Task<string?> SaveClipAsync()
    {
        if (!await _saving.WaitAsync(0).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var buffer = _buffer ?? throw new InvalidOperationException("Der Rekorder läuft nicht.");
            var path = await buffer.SaveAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            if (path is null || !File.Exists(path))
            {
                throw new IOException("OBS hat keine Datei geschrieben.");
            }

            Log.Write($"Clip gespeichert: {Path.GetFileName(path)}, {new FileInfo(path).Length / 1024} KB, Spiel: {CurrentGame ?? "keins"}");
            return path;
        }
        finally
        {
            _saving.Release();
        }
    }

    private void BuildSources(RecorderSettings settings)
    {
        var tracks = new List<string> { "Alles" };
        uint channel = 1; // Kanal 0 ist das Bild

        // Nimmt Ton-Quellen auf eine eigene Spur und, wenn gewünscht, zusätzlich auf Spur 1 (alles)
        void AddTrack(string name, bool inMix, params Source[] sources)
        {
            tracks.Add(name);
            foreach (var source in sources)
            {
                source.SetAudioTracks(inMix ? [1, tracks.Count] : [tracks.Count]);
                _sources.Add(source);
                Obs.SetOutputSource(channel++, source);
            }
        }

        _scene = Obs.Scenes.Create("Clippy");
        var game = settings.Picture == PictureSource.Game;
        if (game)
        {
            _game = new GameCapture("Spiel", GameCapture.CaptureMode.AnyFullscreen).SetCaptureAudio();
            _game.Hooked += g => Log.Write($"Spiel erfasst: {g.HookedExecutable}");
            _game.Unhooked += _ => Log.Write("Spiel losgelassen");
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
            AddTrack("Mikro", inMix: true, AudioInputCapture.FromDefault("Mikro"));
        }

        // Beim Bildschirm steckt der Ton dieser Programme schon im PC-Ton: nicht doppelt auf Spur 1
        if (settings.Discord)
        {
            AddTrack("Discord", inMix: game, ApplicationAudioCapture.FromExecutable("Discord.exe", "Discord"));
        }

        if (settings.Media)
        {
            AddTrack("Spotify & Browser", inMix: game, [.. MediaApps.Select(exe => ApplicationAudioCapture.FromExecutable(exe, exe))]);
        }

        Obs.SetOutputSource(0, _scene);
        Tracks = tracks;
    }

    private void AddPicture(Source source)
    {
        _sources.Add(source);
        _scene!.AddSource(source).SetBounds(ObsBoundsType.ScaleInner, _canvas.Width, _canvas.Height);
    }

    private void StartBuffer(RecorderSettings settings)
    {
        string? firstError = null;
        foreach (var create in VideoEncoders(settings.Bitrate))
        {
            var encoder = create();
            var buffer = CreateBuffer(settings, encoder);
            if (buffer.Start())
            {
                _buffer = buffer;
                EncoderName = encoder.DisplayName ?? encoder.TypeId ?? "";
                Log.Write($"Puffer läuft: {settings.ClipSeconds} s, {EncoderName}, Spuren: {string.Join(", ", Tracks)}");
                return;
            }

            firstError ??= buffer.LastError;
            Log.Write($"{encoder.TypeId} startet nicht: {buffer.LastError ?? "ohne Angabe"}");
            buffer.Dispose();
        }

        throw new InvalidOperationException($"Die Aufnahme startet nicht. {firstError}".TrimEnd());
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

        var buffer = new ReplayBuffer("Clippy", settings.ClipSeconds, megabytes)
            .SetDirectory(settings.ClipFolder)
            .SetFilenameFormat("Replay %CCYY-%MM-%DD %hh-%mm-%ss")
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

        _scene?.Dispose();
        _scene = null;
        _game = null;
        foreach (var source in _sources)
        {
            source.Dispose();
        }

        _sources.Clear();
    }

    public void Dispose()
    {
        TearDown();
        _hotkey?.Dispose();
        _hotkey = null;
        _obs?.Dispose();
        _obs = null;
    }
}
