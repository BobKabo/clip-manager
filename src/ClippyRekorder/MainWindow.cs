using System.Diagnostics;
using System.Media;

namespace ClippyRekorder;

/// <summary>Das einzige Fenster: oben der Stand, darunter die Einstellungen (gelten sofort).</summary>
internal sealed class MainWindow : Form
{
    private static readonly Color Back = Color.FromArgb(12, 13, 10);
    private static readonly Color Panel = Color.FromArgb(28, 30, 24);
    private static readonly Color Signal = Color.FromArgb(200, 255, 0);
    private static readonly Color Fore = Color.FromArgb(232, 235, 222);
    private static readonly Color Muted = Color.FromArgb(150, 154, 138);
    private static readonly Color Bad = Color.FromArgb(255, 110, 90);

    private readonly Recorder _recorder = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly Label _status = new() { AutoSize = true, Font = new Font("Segoe UI", 15, FontStyle.Bold), Text = "Startet …" };
    private readonly Label _detail = new() { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(440, 0) };
    private readonly Label _last = new() { AutoSize = true, MaximumSize = new Size(440, 0), Text = "Noch kein Clip gespeichert." };
    private readonly Button _clip;
    private readonly FlowLayoutPanel _layout = new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(20),
    };

    private RecorderSettings _settings = RecorderSettings.Load();
    private string? _error;

    public MainWindow()
    {
        Text = "Clippy Testrekorder";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        BackColor = Back;
        ForeColor = Fore;
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        _clip = MakeButton("Clip speichern", async (_, _) => await SaveClipAsync());
        _clip.BackColor = Signal;
        _clip.ForeColor = Color.Black;
        _clip.Enabled = false;

        _layout.Controls.AddRange([_status, _detail, _clip, _last]);
        AddChoice("Bild", [("Spiel im Vollbild (automatisch)", PictureSource.Game), ("Ganzer Bildschirm", PictureSource.Monitor)],
            s => s.Picture, (s, v) => s with { Picture = v });
        AddChoice("Clip-Taste", [.. Enumerable.Range(1, 12).Select(i => ($"F{i}", $"F{i}")), ("Maus 4 (Daumen)", "Mouse4"), ("Maus 5 (Daumen)", "Mouse5")],
            s => s.Hotkey, (s, v) => s with { Hotkey = v });
        AddChoice("Clip-Länge", [("30 Sekunden", 30), ("1 Minute", 60), ("2 Minuten", 120), ("5 Minuten", 300)],
            s => s.ClipSeconds, (s, v) => s with { ClipSeconds = v });
        AddChoice("Qualität", [("Spart Platz (6 Mbit/s)", 6000), ("Mittel (10 Mbit/s)", 10000), ("Hoch (20 Mbit/s)", 20000)],
            s => s.Bitrate, (s, v) => s with { Bitrate = v });
        AddCheck("Mikro auf eigener Spur", s => s.Microphone, (s, v) => s with { Microphone = v });
        AddCheck("Discord auf eigener Spur", s => s.Discord, (s, v) => s with { Discord = v });
        AddCheck("Spotify und Browser auf eigener Spur", s => s.Media, (s, v) => s with { Media = v });

        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.Add(MakeButton("Clip-Ordner öffnen", (_, _) => Open(_settings.ClipFolder)));
        buttons.Controls.Add(MakeButton("Protokoll öffnen", (_, _) => Open(Log.FilePath)));
        _layout.Controls.Add(buttons);
        Controls.Add(_layout);

        _recorder.HotkeyPressed += () => BeginInvoke(async () => await SaveClipAsync());
        _timer.Tick += (_, _) => ShowState();
        Shown += (_, _) => BeginInvoke(StartRecorder);
        FormClosed += (_, _) =>
        {
            _timer.Stop();
            _recorder.Dispose();
        };
    }

    private void StartRecorder()
    {
        Update(); // „Startet …“ zeichnen, bevor OBS lädt
        try
        {
            _recorder.Start(Screen.PrimaryScreen!.Bounds.Size);
        }
        catch (Exception ex)
        {
            Fail(ex);
            ShowState();
            return;
        }

        Apply(_settings);
        _timer.Start();
    }

    private void Change(RecorderSettings settings)
    {
        if (settings == _settings || !_timer.Enabled)
        {
            return;
        }

        _settings = settings;
        settings.Save();
        Apply(settings);
    }

    private void Apply(RecorderSettings settings)
    {
        _error = null;
        try
        {
            _recorder.Apply(settings);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }

        ShowState();
    }

    private async Task SaveClipAsync()
    {
        if (!_recorder.IsRunning)
        {
            return;
        }

        var game = _recorder.CurrentGame;
        try
        {
            if (await _recorder.SaveClipAsync() is not { } path)
            {
                return;
            }

            SystemSounds.Asterisk.Play();
            var size = new FileInfo(path).Length / 1024.0 / 1024;
            _last.ForeColor = Fore;
            _last.Text = $"Gespeichert: {Path.GetFileName(path)}\n{size:0.0} MB, {_recorder.Tracks.Count} Tonspuren"
                + (_settings.Picture == PictureSource.Game && game is null ? "\nAchtung: Es war kein Spiel erfasst, das Bild ist vermutlich schwarz." : "");
        }
        catch (Exception ex)
        {
            Log.Write($"Clip nicht gespeichert: {ex}");
            _last.ForeColor = Bad;
            _last.Text = $"Clip nicht gespeichert: {ex.Message}";
        }
    }

    private void Fail(Exception ex)
    {
        Log.Write($"Fehler: {ex}");
        _error = ex.Message;
    }

    private void ShowState()
    {
        var running = _recorder.IsRunning;
        _clip.Enabled = running;
        if (!running)
        {
            _status.ForeColor = Bad;
            _status.Text = "Nimmt nicht auf";
            _detail.Text = _error ?? "Die Aufnahme wurde unterbrochen. Mehr steht im Protokoll.";
            return;
        }

        var waiting = _settings.Picture == PictureSource.Game && _recorder.CurrentGame is null;
        _status.ForeColor = waiting ? Fore : Signal;
        _status.Text = waiting ? "Bereit, wartet auf ein Spiel"
            : _settings.Picture == PictureSource.Monitor ? "Nimmt den Bildschirm auf" : $"Nimmt auf: {_recorder.CurrentGame}";
        _detail.Text = $"{_recorder.EncoderName}\nTonspuren: {string.Join(" · ", _recorder.Tracks.Select((t, i) => $"{i + 1} {t}"))}";
    }

    private void AddChoice<T>(string label, (string Text, T Value)[] items, Func<RecorderSettings, T> get, Func<RecorderSettings, T, RecorderSettings> set)
    {
        var box = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = Fore, Width = 280,
        };
        box.Items.AddRange([.. items.Select(i => (object)i.Text)]);
        box.SelectedIndex = Math.Max(0, Array.FindIndex(items, i => Equals(i.Value, get(_settings))));
        box.SelectionChangeCommitted += (_, _) => Change(set(_settings, items[box.SelectedIndex].Value));

        var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        row.Controls.Add(new Label { Text = label, Width = 110, Height = box.Height, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Muted });
        row.Controls.Add(box);
        _layout.Controls.Add(row);
    }

    private void AddCheck(string label, Func<RecorderSettings, bool> get, Func<RecorderSettings, bool, RecorderSettings> set)
    {
        var box = new CheckBox { Text = label, AutoSize = true, Checked = get(_settings), Margin = new Padding(3, 8, 0, 0) };
        box.CheckedChanged += (_, _) => Change(set(_settings, box.Checked));
        _layout.Controls.Add(box);
    }

    private static Button MakeButton(string text, EventHandler click)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = Fore,
            Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 10, 10, 10),
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += click;
        return button;
    }

    private static void Open(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(path);
        }

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }
}
