using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ClipManager.Core.Obs;
using ClipManager.Core.Recording;
using ClipManager.ObsSetup;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClipManager.Recording;

// Reiter „Bild und Qualität“, „Clip“, „Spiele“, „Start und Leistung“
public partial class RecordingPage
{
    // ---------- Bild und Qualität ----------

    private void ShowPicture()
    {
        ShowQuality();
        ShowEncoderRows();
        ShowPictureRows();
    }

    private void ShowQuality()
    {
        QualityTiles.Children.Clear();
        var own = Config.FromObs?.Encoder;
        var asObs = own is not null && own.Id == Config.Encoder.Id && System.Text.Json.Nodes.JsonNode.DeepEquals(own.Settings, Config.Encoder.Settings);
        if (own is not null)
        {
            var name = Config.FromObs!.Profile;
            ChoiceTile.Add(QualityTiles, "Quali", L.T("Wie in OBS"), name.Length > 0 ? L.F($"Genau deine Werte aus „{name}“") : L.T("Genau deine Werte"), RecordingPresets.Describe(own) + Size(own), asObs, () =>
            {
                Config.Encoder = new RecordingEncoder { Id = own.Id, Settings = (System.Text.Json.Nodes.JsonObject)own.Settings.DeepClone() };
                EncoderChanged();
            });
        }

        var quality = asObs ? null : RecordingPresets.QualityOf(Config.Encoder);
        var hints = new Dictionary<ObsQuality, (string Name, string Hint)>
        {
            [ObsQuality.Small] = (L.T("Spart Platz"), L.T("Reicht für die meisten Clips")),
            [ObsQuality.Medium] = (L.T("Mittel"), L.T("Empfohlen, gute Qualität")),
            [ObsQuality.High] = (L.T("Hoch"), L.T("Für 1440p und schnelle Spiele")),
        };
        foreach (var preset in ObsSetupPlan.Presets)
        {
            var encoder = RecordingPresets.Encoder(preset.Quality, Config.Encoder.Id.Length > 0 ? Config.Encoder.Id : BestEncoder() ?? "obs_x264");
            var (name, hint) = hints[preset.Quality];
            ChoiceTile.Add(QualityTiles, "Quali", name, hint, $"{preset.Bitrate / 1000} Mbit/s{Size(encoder)}", quality == preset.Quality, () =>
            {
                Config.Encoder = encoder;
                EncoderChanged();
            });
        }
    }

    /// <summary>„, etwa 75 MB pro Minute“, nur wenn die Bitrate feststeht.</summary>
    private static string Size(RecordingEncoder encoder)
    {
        var rate = ObsValue.Text(encoder.Settings["rate_control"])?.ToUpperInvariant();
        return rate is "VBR" or "CBR" or "ABR" && ObsValue.Number(encoder.Settings["bitrate"]) is { } bitrate ? L.F($", etwa {bitrate * 60 / 8 / 1000:0} MB pro Minute") : "";
    }

    private void EncoderChanged()
    {
        OwnRecorder.Save();
        ShowPicture();
        EncoderForm.Clear();
        _ = ShowFormsAsync();
    }

    private void ShowEncoderRows()
    {
        EncoderRows.Children.Clear();
        var encoders = Encoders(true).ToList();
        if (Config.Encoder.Id.Length > 0 && encoders.All(e => e.Id != Config.Encoder.Id))
        {
            encoders.Insert(0, (Config.Encoder.Id, _catalog is null ? Config.Encoder.Id : L.F($"{Config.Encoder.Id} (geht auf diesem PC nicht)")));
        }

        EncoderRows.Children.Add(ObsForm.Row(L.T("Kodierer"), Combo(encoders.Select(e => (e.Name, e.Id)), Config.Encoder.Id, id =>
        {
            // Jeder Kodierer hat eigene Werte, deshalb mit der passenden Stufe anfangen
            Config.Encoder = RecordingPresets.Encoder(RecordingPresets.QualityOf(Config.Encoder) ?? ObsQuality.Medium, id);
            Dispatcher.BeginInvoke(EncoderChanged);
        })));
        EncoderRows.Children.Add(ObsForm.Row(L.T("Ton-Kodierer"), Combo(
            Encoders(false).Where(e => e.Id != "ffmpeg_aac").Select(e => (e.Name, e.Id)).Prepend((L.T("AAC (Standard, geht überall)"), "")), Config.Audio.Encoder, id => Config.Audio.Encoder = id)));
        EncoderRows.Children.Add(ObsForm.Row(L.T("Abtastrate"), Combo([("48 kHz", 48000), (L.T("44,1 kHz"), 44100)], Config.Audio.SampleRate, rate => Config.Audio.SampleRate = rate)));
        EncoderRows.Children.Add(ObsForm.Row(L.T("Kanäle"), Combo(new[] { "Mono", "Stereo", "2.1", "4.0", "4.1", "5.1", "7.1" }.Select(s => (s, s)), Config.Audio.Speakers, s => Config.Audio.Speakers = s)));
    }

    private async Task ShowEncoderFormAsync()
    {
        if (Config.Encoder.Id.Length > 0)
        {
            await EncoderForm.ShowAsync("encoder", Config.Encoder.Id, Config.Encoder.Settings);
        }
    }

    private void ShowPictureRows()
    {
        var video = Config.Video;
        PictureRows.Children.Clear();
        var monitors = ObsInstall.Monitors();
        var choices = monitors.Select(m => (m.Name, Id: m.Id)).Prepend((L.T("Immer der Hauptmonitor"), "")).ToList();
        if (choices.All(c => c.Item2 != video.MonitorId))
        {
            choices.Add((L.T("Monitor von OBS (gerade nicht angeschlossen)"), video.MonitorId));
        }

        PictureRows.Children.Add(ObsForm.Row(L.T("Monitor"), Combo(choices, video.MonitorId, id =>
        {
            video.MonitorId = id;
            Dispatcher.BeginInvoke(ShowPictureRows);
        })));

        var monitor = monitors.FirstOrDefault(m => m.Id == video.MonitorId) ?? monitors.FirstOrDefault(m => m.Primary);
        var (width, height) = monitor is null ? (1920, 1080) : (monitor.Width, monitor.Height);
        PictureRows.Children.Add(ObsForm.Row(L.T("Leinwand"), Combo(
            Sizes(width, height, (video.BaseWidth, video.BaseHeight), L.F($"Wie der Monitor ({width}×{height})")), (video.BaseWidth, video.BaseHeight), size =>
            {
                (video.BaseWidth, video.BaseHeight) = size;
                Dispatcher.BeginInvoke(ShowPictureRows);
            })));
        if (video.BaseWidth > 0)
        {
            (width, height) = (video.BaseWidth, video.BaseHeight);
        }

        PictureRows.Children.Add(ObsForm.Row(L.T("Aufnahme-Auflösung"), Combo(
            Sizes(width, height, (video.OutputWidth, video.OutputHeight), L.F($"Wie die Leinwand ({width}×{height})")), (video.OutputWidth, video.OutputHeight), size =>
                (video.OutputWidth, video.OutputHeight) = size)));

        var rates = new[] { (30, 1), (48, 1), (50, 1), (60000, 1001), (60, 1), (75, 1), (90, 1), (120, 1), (144, 1), (165, 1), (240, 1) };
        PictureRows.Children.Add(ObsForm.Row(L.T("Bilder pro Sekunde"), Combo(
            rates.Append((video.FpsNum, video.FpsDen)).Distinct().OrderBy(r => (double)r.Item1 / r.Item2).Select(r => ($"{(double)r.Item1 / r.Item2:0.##}", r)), (video.FpsNum, video.FpsDen),
            rate => (video.FpsNum, video.FpsDen) = rate)));
        PictureRows.Children.Add(ObsForm.Row(L.T("Skalierung"), Combo(
            Known([(L.T("Bilinear (schnell, etwas unscharf)"), "bilinear"), (L.T("Fläche"), "area"), (L.T("Bikubisch (Standard)"), "bicubic"), (L.T("Lanczos (am schärfsten)"), "lanczos")], video.Scale),
            video.Scale, v => video.Scale = v)));
        PictureRows.Children.Add(ObsForm.Row(L.T("Farbformat"), Combo(
            Known([(L.T("NV12 (8 Bit, Standard)"), "NV12"), ("I420 (8 Bit)", "I420"), (L.T("I444 (8 Bit, volle Farbe)"), "I444"), (L.T("P010 (10 Bit, für HDR)"), "P010"), ("RGB", "RGB")], video.Format),
            video.Format, v => video.Format = v)));
        PictureRows.Children.Add(ObsForm.Row(L.T("Farbraum"), Combo(
            Known([(L.T("Rec. 709 (Standard)"), "709"), ("sRGB", "sRGB"), ("Rec. 601", "601"), (L.T("Rec. 2100 (PQ, für HDR)"), "2100PQ"), ("Rec. 2100 (HLG)", "2100HLG")], video.Space),
            video.Space, v => video.Space = v)));
        PictureRows.Children.Add(ObsForm.Row(L.T("Farbbereich"), Combo(Known([(L.T("Begrenzt (Standard)"), "Partial"), (L.T("Voll"), "Full")], video.Range), video.Range, v => video.Range = v)));
    }

    /// <summary>Was in OBS eingestellt war, taucht immer auf, auch wenn Clippy es sonst nicht anbietet.</summary>
    private static List<(string, string)> Known(List<(string Text, string Value)> choices, string current)
    {
        if (choices.All(c => c.Value != current))
        {
            choices.Add((current, current));
        }

        return choices;
    }

    private static IEnumerable<(string Text, (int, int) Value)> Sizes(int width, int height, (int Width, int Height) current, string same)
    {
        yield return (same, (0, 0));
        var sizes = new[] { 2160, 1440, 1080, 900, 720, 480 }.Where(h => h <= height)
            .Select(h => ((int)Math.Round((double)width / height * h / 2) * 2, h)).Append((width, height)).Append(current)
            .Where(s => s.Item1 > 0).Distinct().OrderByDescending(s => s.Item2);
        foreach (var size in sizes)
        {
            yield return ($"{size.Item1}×{size.Item2}", size);
        }
    }

    // ---------- Clip ----------

    private void ShowClip()
    {
        var clip = Config.Clip;
        ClipRows.Children.Clear();

        var seconds = Number(5, 3600, 0, "s", clip.Seconds, v =>
        {
            clip.Seconds = (int)v;
            OwnRecorder.Save();
            ShowClip();
            ShowStatus();
        });
        seconds.ToolTip = L.T("Eigene Länge in Sekunden");
        seconds.Margin = new Thickness(10, 0, 0, 0);
        seconds.HorizontalAlignment = HorizontalAlignment.Stretch;
        var length = Combo(new[] { 15, 30, 60, 90, 120, 180, 300, 600 }.Append(clip.Seconds).Distinct().Order().Select(s => (Words(s), s)), clip.Seconds, s =>
        {
            clip.Seconds = s;
            seconds.Value = s;
            Dispatcher.BeginInvoke(ShowStatus);
        });
        var both = new DockPanel();
        DockPanel.SetDock(seconds, Dock.Right);
        both.Children.Add(seconds);
        both.Children.Add(length);
        ClipRows.Children.Add(ObsForm.Row(L.T("Länge"), both));

        ClipRows.Children.Add(ObsForm.Row(L.T("Clip-Taste"), Hotkey(Config.Hotkeys.Clip, k => Config.Hotkeys.Clip = k, () => Config.Hotkeys.Pause)));
        ClipRows.Children.Add(ObsForm.Row(L.T("Taste für Pause"), Hotkey(Config.Hotkeys.Pause, k => Config.Hotkeys.Pause = k, () => Config.Hotkeys.Clip)));

        var folder = new TextBlock { Text = clip.Folder.Length > 0 ? clip.Folder : L.T("noch keiner"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = clip.Folder };
        var pick = new Button { Content = L.T("Ändern …"), Margin = new Thickness(10, 0, 0, 0) };
        pick.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = L.T("Wohin sollen die Clips?"), InitialDirectory = Directory.Exists(clip.Folder) ? clip.Folder : "" };
            if (dialog.ShowDialog() == true)
            {
                clip.Folder = dialog.FolderName;
                OwnRecorder.Save();
                App.Settings.AddClipFolder(clip.Folder);
                App.SaveSettings();
                ShowClip();
            }
        };
        var folderRow = new DockPanel();
        DockPanel.SetDock(pick, Dock.Right);
        folderRow.Children.Add(pick);
        folderRow.Children.Add(folder);
        ClipRows.Children.Add(ObsForm.Row(L.T("Ordner"), folderRow));
        ClipRows.Children.Add(ObsForm.Row(L.T("Format"), Combo([(L.T("MP4 (Standard, genau wie Clips aus OBS)"), "mp4"), ("MKV", "mkv"), ("MOV", "mov")], clip.Extension, v => clip.Extension = v)));
        ClipRows.Children.Add(Dim(L.T("„Hybrid MP4“ gibt es in OBS nur für lange Aufnahmen. Clips aus dem Replaypuffer waren auch dort schon immer normale MP4.")));
        ShowSound();

        NameSwitch.IsChecked = clip.NameByGame;
        var mini = ToastMini.Load();
        (ToastSwitch.IsChecked, WarnSwitch.IsChecked) = (mini.Enabled, mini.WarnEnabled);
    }

    private static HotkeyBox Hotkey(RecordingHotkey? current, Action<RecordingHotkey?> changed, Func<RecordingHotkey?> other)
    {
        var box = new HotkeyBox { Hotkey = current, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = L.T("Anklicken und Taste drücken, auch mit Strg, Shift, Alt oder einer Maustaste. Esc = abbrechen, Entf = keine Taste.") };
        box.IsTaken = key => key.IsSame(other());
        box.Edited += key =>
        {
            changed(key);
            OwnRecorder.Save();
        };
        return box;
    }

    private void ShowSound()
    {
        var mini = ToastMini.Load();
        var sounds = ClipSounds.List(mini.ClipSound.Length > 0 ? mini.ClipSound : null);
        sounds.Insert(sounds.Count - 1, new ClipSoundChoice("", L.T("Kein Ton")));
        var volume = new Slider { Minimum = 0, Maximum = 100, Value = mini.ClipSoundVolume, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(volume, L.T("Lautstärke vom Clip-Ton"));
        var combo = new ComboBox { ItemsSource = sounds, DisplayMemberPath = "Name", MaxDropDownHeight = 420 };
        combo.SelectedItem = sounds.FirstOrDefault(s => mini.ClipSound.Length == 0 ? s.Path == "" : ClipSounds.SamePath(s.Path, mini.ClipSound));
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not ClipSoundChoice choice)
            {
                return;
            }

            var path = choice.Path;
            if (path is null)
            {
                var dialog = new OpenFileDialog { Title = L.T("Clip-Ton auswählen"), Filter = L.T("WAV-Dateien (*.wav)|*.wav") };
                path = dialog.ShowDialog() == true ? dialog.FileName : null;
            }

            if (path is not null)
            {
                ToastMini.Change(c => c.ClipSound = path);
                ClipSounds.Play(path, volume.Value / 100);
            }

            if (choice.Path is null)
            {
                Dispatcher.BeginInvoke(ShowClip);
            }
        };

        var play = new Button { Content = L.T("Anhören"), Margin = new Thickness(10, 0, 0, 0) };
        play.Click += (_, _) => ClipSounds.Play((combo.SelectedItem as ClipSoundChoice)?.Path, volume.Value / 100);
        var row = new DockPanel();
        DockPanel.SetDock(play, Dock.Right);
        row.Children.Add(play);
        row.Children.Add(combo);
        ClipRows.Children.Add(ObsForm.Row(L.T("Clip-Ton"), row));

        var save = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        save.Tick += (_, _) =>
        {
            save.Stop();
            ToastMini.Change(c => c.ClipSoundVolume = Math.Round(volume.Value));
        };
        var percent = new TextBlock { Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = $"{volume.Value:0} %" };
        volume.ValueChanged += (_, _) =>
        {
            percent.Text = $"{volume.Value:0} %";
            save.Stop();
            save.Start();
        };
        var loud = new DockPanel();
        DockPanel.SetDock(percent, Dock.Right);
        loud.Children.Add(percent);
        loud.Children.Add(volume);
        ClipRows.Children.Add(ObsForm.Row(L.T("Lautstärke vom Clip-Ton"), loud));
    }

    private void Name_Click(object sender, RoutedEventArgs e)
    {
        Config.Clip.NameByGame = NameSwitch.IsChecked == true;
        OwnRecorder.Save();
    }

    private void Toast_Click(object sender, RoutedEventArgs e) => ToastMini.Change(c => (c.Enabled, c.Paused) = (ToastSwitch.IsChecked == true, false));

    private void Warn_Click(object sender, RoutedEventArgs e) => ToastMini.Change(c => c.WarnEnabled = WarnSwitch.IsChecked == true);

    // ---------- Spiele ----------

    private void ShowGames()
    {
        PictureTiles.Children.Clear();
        void Add(string source, string name, string hint, string extra) => ChoiceTile.Add(PictureTiles, "Quelle", name, hint, extra, Config.Video.Source == source, () =>
        {
            Config.Video.Source = source;
            OwnRecorder.Save();
            ShowOnlyGame();
        });
        Add(RecordingPicture.Game, L.T("Nur das Spiel"), L.T("Dein Desktop landet nie im Clip"), L.T("Empfohlen"));
        Add(RecordingPicture.GameOrMonitor, L.T("Spiel, sonst Desktop"), L.T("Ohne Spiel wird der Desktop aufgenommen"), "");
        Add(RecordingPicture.Monitor, L.T("Ganzer Desktop"), L.T("Nimmt immer alles auf, was auf dem Monitor ist"), "");
        ShowOnlyGame();
        UnknownSwitch.IsChecked = Config.UnknownFullscreen;
        ShowPrograms(AlwaysPanel, Config.AlwaysGames, Config.NotGames);
        ShowPrograms(NeverPanel, Config.NotGames, Config.AlwaysGames);
    }

    private void ShowOnlyGame()
    {
        OnlyGamePanel.Visibility = Config.Video.Source == RecordingPicture.Game ? Visibility.Collapsed : Visibility.Visible;
        OnlyGameSwitch.IsChecked = Config.OnlyWithGame;
    }

    private void OnlyGame_Click(object sender, RoutedEventArgs e)
    {
        Config.OnlyWithGame = OnlyGameSwitch.IsChecked == true;
        OwnRecorder.Save();
    }

    private void Unknown_Click(object sender, RoutedEventArgs e)
    {
        Config.UnknownFullscreen = UnknownSwitch.IsChecked == true;
        OwnRecorder.Save();
    }

    /// <summary>Liste mit Programmen. Was hier dazukommt, verschwindet aus der anderen.</summary>
    private void ShowPrograms(StackPanel panel, List<string> list, List<string> other)
    {
        panel.Children.Clear();
        foreach (var exe in list.Order(StringComparer.OrdinalIgnoreCase))
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var remove = Small(SymbolRegular.Dismiss24, L.F($"{exe} entfernen"), () =>
            {
                list.Remove(exe);
                OwnRecorder.Save();
                ShowGames();
            });
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(new TextBlock { Text = exe, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(row);
        }

        void Take(string exe)
        {
            other.RemoveAll(o => o.Equals(exe, StringComparison.OrdinalIgnoreCase));
            if (!list.Contains(exe, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(exe);
            }

            OwnRecorder.Save();
            ShowGames();
        }

        var add = new Button { Content = L.T("+ Programm"), Margin = new Thickness(0, 4, 0, 0) };
        add.Click += async (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var program in await ProgramsAsync())
            {
                Item(menu, $"{program.Name} ({program.Exe})", () => Take(program.Exe));
            }

            Item(menu, L.T("Datei auswählen …"), () =>
            {
                var dialog = new OpenFileDialog { Title = L.T("Programm auswählen"), Filter = L.T("Programme (*.exe)|*.exe") };
                if (dialog.ShowDialog() == true)
                {
                    Take(Path.GetFileName(dialog.FileName));
                }
            });
            menu.IsOpen = true;
        };
        panel.Children.Add(add);
    }

    // ---------- Start und Leistung ----------

    private void ShowStart()
    {
        AutostartSwitch.IsChecked = ToastMini.Load().Autostart;
        ObsPauseSwitch.IsChecked = Config.PauseWhenObsRuns;
        SaveGpuSwitch.IsChecked = Config.SaveGpu;
        ShowAdmin();
        StartRows.Children.Clear();
        StartRows.Children.Add(ObsForm.Row(L.T("Speicher für den Puffer"), Combo(
            new[] { 0, 512, 1024, 2048, 4096, 8192, 16384 }.Append(Config.Clip.MaxMegabytes).Distinct().Order().Select(m => (m == 0 ? L.T("So viel wie nötig") : m >= 1024 ? L.F($"höchstens {m / 1024.0:0.#} GB") : L.F($"höchstens {m} MB"), m)),
            Config.Clip.MaxMegabytes, m => Config.Clip.MaxMegabytes = m)));
        StartRows.Children.Add(Dim(L.T("Die letzten Minuten liegen im Arbeitsspeicher, nicht auf der Festplatte. Reicht die Grenze nicht, werden die Clips kürzer.")));
    }

    private void Autostart_Click(object sender, RoutedEventArgs e) => ToastMini.Change(c => c.Autostart = AutostartSwitch.IsChecked == true);

    private void SaveGpu_Click(object sender, RoutedEventArgs e)
    {
        Config.SaveGpu = SaveGpuSwitch.IsChecked == true;
        OwnRecorder.Save();
    }

    private void ObsPause_Click(object sender, RoutedEventArgs e)
    {
        Config.PauseWhenObsRuns = ObsPauseSwitch.IsChecked == true;
        OwnRecorder.Save();
    }
}
