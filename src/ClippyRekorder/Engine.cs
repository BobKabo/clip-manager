using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClippyRekorder;

/// <summary>
/// Hält die Aufnahme am Laufen: Einstellungen anwenden, Spiele suchen, Clips speichern, nach Abbrüchen neu starten.
/// Ein Fenster gibt es nicht, zu sehen ist nur das Symbol neben der Uhr. Alles andere zeigt Clippy an, es liest dafür den Stand,
/// den <see cref="Clippy.WriteStatus"/> schreibt.
/// </summary>
internal sealed class Engine
{
    /// <summary>So lange braucht OBS höchstens für das erste Bild. Danach stimmt etwas nicht.</summary>
    private static readonly TimeSpan PictureTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MicReport = TimeSpan.FromSeconds(10);
    private const int MaxFailures = 3;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Recorder _recorder = new();
    private readonly Tray _tray;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    // Sammelt schnelle Änderungen, damit nicht jeder Klick einzeln den Puffer neu startet
    private readonly DispatcherTimer _applyTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Stopwatch _recording = new();
    private readonly Stopwatch _stopped = Stopwatch.StartNew();

    private RecorderSettings _settings;
    private DateTimeOffset _bufferedSince;
    private int _micReported; // Sekunden Stille bei der letzten Meldung, 0 = nichts gemeldet
    private int _failures;
    private bool _started;
    private bool _saving;
    private bool _quit;
    private bool _closed;
    private bool _halted;
    private string? _announced;
    private string? _error;
    private string? _said;
    private LastClip? _lastClip;

    public Engine()
    {
        _settings = RecorderSettings.LoadOrCreate();
        _tray = new Tray(OnClip, Quit);
        _timer.Tick += (_, _) => OnTick();
        _applyTimer.Tick += (_, _) => ApplySettings();
        _recorder.GameEnded += () => _announced = null;
        _recorder.BufferEmptied += () => _bufferedSince = DateTimeOffset.UtcNow;
        _recorder.HotkeyPressed += OnHotkey;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void Start()
    {
        ShowState(); // „Startet …“ steht schon in Clippy, OBS lädt auf diesem Thread
        StartRecorder();

        // Auch nach einem Fehler: Clippy hält die Aufnahme ohne Lebenszeichen für beendet und könnte den Grund nicht zeigen
        _timer.Start();
    }

    /// <summary>Beendet das Programm. Ein Clip, der gerade geschrieben wird, wird vorher noch fertig.</summary>
    public void Quit()
    {
        _quit = true;
        if (!_saving)
        {
            Application.Current.Shutdown(); // Räumt über Close auf
        }
    }

    /// <summary>Nach einem Absturz: nichts mehr tun und melden, bis das Programm zu ist.</summary>
    public void Halt()
    {
        _halted = true;
        _timer.Stop();
        _applyTimer.Stop();
    }

    /// <summary>
    /// Räumt auf, egal warum das Programm endet (auch Abmelden, Herunterfahren und Absturz). Wird gerade ein Clip geschrieben,
    /// wartet <see cref="Recorder.Dispose"/> noch auf ihn.
    /// </summary>
    public void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Stop();
        _applyTimer.Stop();
        try
        {
            _recorder.Dispose();
        }
        catch (Exception ex)
        {
            Log.Write($"OBS nicht sauber beendet: {ex}");
        }

        Clippy.WriteStatus(new Status("closed", _settings.ClipFolder));
        _tray.Dispose();
    }

    /// <summary>Clippy hat die Einstellungen geändert.</summary>
    public void Reload()
    {
        if (RecorderSettings.TryLoad() is not { } settings || settings.IsSameAs(_settings))
        {
            return;
        }

        if (settings.DiffersOnlyInMic(_settings))
        {
            _settings = settings;
            _recorder.SetMic(settings);
            ShowState();
            return;
        }

        Log.Write($"Neue Einstellungen: {settings.Picture}, {settings.ClipSeconds} s, {settings.Bitrate} kbit/s, Taste {settings.Hotkey}");
        _settings = settings;
        _failures = 0;
        RestartBuffer();
    }

    /// <summary>„Nochmal versuchen“ in Clippy.</summary>
    public void Retry()
    {
        _failures = 0;
        RestartBuffer();
    }

    /// <summary>„Clip speichern“ in Clippy oder am Symbol neben der Uhr.</summary>
    public void OnClip()
    {
        if (_recorder.IsRunning && !_applyTimer.IsEnabled)
        {
            _ = SaveClipAsync();
        }
        else
        {
            // Im Spiel sieht man nichts davon: Ohne Ton glaubt man, der Clip wäre da
            SystemSounds.Hand.Play();
        }
    }

    /// <summary>Kommt von einem OBS-Thread.</summary>
    private void OnHotkey()
    {
        // Beim Einstellen drückt man vielleicht die alte Taste. Gleich hier prüfen, danach ist die Abfrage schon vorbei
        if (!Clippy.IsChoosingKey)
        {
            _dispatcher.BeginInvoke(OnClip);
        }
    }

    private void StartRecorder()
    {
        try
        {
            _recorder.Start(Program.PrimaryMonitorPixels());
            _started = true;
        }
        catch (Exception ex)
        {
            Fail(ex);
            ShowState();
            return;
        }

        ApplySettings();
    }

    /// <summary>Startet den Puffer gleich neu, „Startet neu …“ ist vorher noch zu sehen.</summary>
    private void RestartBuffer()
    {
        if (_started && !_closed && !_halted)
        {
            _applyTimer.Stop();
            _applyTimer.Start();
            ShowState();
        }
    }

    private void ApplySettings()
    {
        if (_saving)
        {
            return; // Der nächste Tick versucht es wieder
        }

        _applyTimer.Stop();
        _error = null;
        try
        {
            _recorder.Apply(_settings, Program.PrimaryMonitorPixels());
        }
        catch (Exception ex)
        {
            Fail(ex);
        }

        _bufferedSince = DateTimeOffset.UtcNow;
        ShowState();
    }

    /// <summary>Bricht die Aufnahme ab (z. B. neuer Grafiktreiber), startet sie von selbst neu. Klappt das nicht, nach drei Mal Schluss.</summary>
    private void OnTick()
    {
        if (_recorder.IsRunning && DateTimeOffset.UtcNow - _bufferedSince > TimeSpan.FromSeconds(60))
        {
            // Läuft stabil
            _failures = 0;
            _said = null;
        }

        if (_started && !_recorder.IsRunning && !_applyTimer.IsEnabled && !_saving && _failures < MaxFailures
            && _stopped.Elapsed > TimeSpan.FromSeconds(5))
        {
            Log.Write("Die Aufnahme steht, Neustart");
            SystemSounds.Hand.Play();
            _failures++;
            _stopped.Restart();
            RestartBuffer();
            return;
        }

        if (_recorder.IsRunning && !_applyTimer.IsEnabled)
        {
            _recorder.LookForGame();
        }

        CheckMic();
        ShowState();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            // Direkt nach dem Aufwachen fehlen Grafikkarte und Tongeräte oft noch
            _dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(8));
                Retry();
            });
        }
    }

    private async Task SaveClipAsync()
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        ShowState();
        var black = _settings.Picture == PictureSource.Game && _recorder.RecentGame is null;
        var tracks = _recorder.Tracks.Count;
        try
        {
            if (await _recorder.SaveClipAsync() is { } path)
            {
                (black ? SystemSounds.Exclamation : SystemSounds.Asterisk).Play();
                _lastClip = new LastClip(DateTimeOffset.UtcNow, path, new FileInfo(path).Length, tracks, black);
                Clippy.Notify("clip", _recorder.RecentGame, _recorder.FoundTitle, path);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Clip nicht gespeichert: {ex}");
            SystemSounds.Hand.Play();
            _lastClip = new LastClip(DateTimeOffset.UtcNow, Error: Explain(ex));
            _tray.Say(Texts.F($"Clip nicht gespeichert. {Explain(ex)}"), warning: true);
        }

        _saving = false;
        if (_quit)
        {
            Quit();
            return;
        }

        ShowState();
    }

    private void Fail(Exception ex)
    {
        Log.Write($"Fehler: {ex}");
        _error = Explain(ex);
    }

    /// <summary>Eigene Meldungen sind schon verständlich, die von Windows und OBS stehen nur im Protokoll.</summary>
    private static string Explain(Exception ex) => ex is RecorderException ? ex.Message
        : ex is IOException or UnauthorizedAccessException ? Texts.T("Der Clip-Ordner ist gerade nicht erreichbar oder gesperrt. Wähle einen anderen.")
        : Texts.T("Da ist etwas schiefgegangen. Genaueres steht im Protokoll.");

    /// <summary>Sagt Clippy und dem Symbol neben der Uhr, was gerade los ist.</summary>
    private void ShowState()
    {
        if (_closed || _halted)
        {
            return;
        }

        var running = _recorder.IsRunning;
        var starting = _applyTimer.IsEnabled || !_started && _error is null;
        var monitor = _settings.Picture == PictureSource.Monitor;
        var game = running && !starting ? _recorder.FoundGame : null;
        var picture = _recorder.CurrentGame is not null;
        var failed = !running && !starting;

        var status = new Status(failed ? "failed" : running && !starting && (picture || monitor) ? "capturing" : "waiting", _settings.ClipFolder)
        {
            Game = game,
            Executable = game is null ? null : _recorder.FoundExecutable,
            Starting = starting,
            Monitor = monitor,
            NoPicture = game is not null && !picture && !monitor && _recorder.FoundFor > PictureTimeout,
            Error = failed ? _error ?? Texts.T("Die Aufnahme wurde unterbrochen. Mehr steht im Protokoll.") : null,
            NeedsRestart = !_started && !starting,
            Mic = _recorder.MicSilence is not { } silence ? "off" : silence < MicReport ? "ok" : "silent",
            BufferedSince = running && !starting ? _bufferedSince : null,
            ClipSeconds = _settings.ClipSeconds,
            Tracks = running ? _recorder.Tracks : [],
            Encoder = running ? _recorder.EncoderName : null,
            Saving = _saving,
            Clip = _lastClip,
        };
        Clippy.WriteStatus(status);
        _tray.Show(starting ? Texts.T("Startet …") : failed ? Texts.T("Nimmt nicht auf") : monitor ? Texts.T("Nimmt Bildschirm auf")
            : game is null ? Texts.T("Wartet auf Spiel") : picture ? Texts.F($"Nimmt auf: {game}") : Texts.F($"Erkannt: {game}"), running && !starting);
        SayError(status.Error);
        AnnounceGame();
    }

    /// <summary>Niemand schaut immer in Clippy nach: Geht es nicht weiter, kommt einmal eine Meldung neben der Uhr.</summary>
    private void SayError(string? error)
    {
        // Ohne Fehlertext hilft oft schon der Neustart, der gleich von selbst kommt
        if (error is not null && error != _said && (_error is not null || _failures >= MaxFailures))
        {
            _said = error;
            _tray.Say(error, warning: true);
        }
    }

    /// <summary>
    /// Meldet dem Mini-Programm alle 10 s, wie lange vom Mikro nichts kommt. Ab wann es warnt, steht in Clippys Einstellungen.
    /// Gezählt wird nur, während ein Spiel oder der Bildschirm aufgenommen wird.
    /// </summary>
    private void CheckMic()
    {
        var recording = _recorder.IsRunning && (_settings.Picture == PictureSource.Monitor || _recorder.CurrentGame is not null);
        if (!recording || _recorder.MicSilence is not { } silence)
        {
            _recording.Reset();
            EndMicWarning("micoff");
            return;
        }

        _recording.Start();
        if (silence < MicReport)
        {
            // Ohne Ton seit dem Start hat nur die Aufnahme neu angefangen, das Mikro ist nicht wieder da
            EndMicWarning(_recorder.MicHeard ? "micok" : "micoff");
            return;
        }

        var seconds = (int)Math.Min(silence.TotalSeconds, _recording.Elapsed.TotalSeconds);
        if (seconds >= _micReported + MicReport.TotalSeconds)
        {
            _micReported = seconds;
            Clippy.Notify("mic", _recorder.CurrentGame, _recorder.FoundTitle, seconds: seconds);
        }
    }

    private void EndMicWarning(string name)
    {
        if (_micReported > 0)
        {
            _micReported = 0;
            Clippy.Notify(name, _recorder.CurrentGame, _recorder.FoundTitle);
        }
    }

    /// <summary>„Recording: Valorant“ auf dem Monitor, einmal pro Spielstart.</summary>
    private void AnnounceGame()
    {
        if (_recorder.CurrentGame is { } game && game != _announced)
        {
            _announced = game;
            Clippy.Notify("start", game, _recorder.FoundTitle);
        }
    }
}
