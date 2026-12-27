using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClipManager.Core.Recording;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClipManager.Recording;

// Reiter „Ton“: Mixer mit Pegeln, Filter, Tonquellen, Spuren
public partial class RecordingPage
{
    private static readonly SolidColorBrush RedSoft = new(Color.FromArgb(0x4D, 0xFF, 0x6B, 0x6B)), Red = new(Color.FromRgb(0xFF, 0x6B, 0x6B));
    private readonly Dictionary<string, Strip> _strips = [];
    private RecordingSource? _source;
    private RecordingFilter? _filter;
    private const double AddWidth = 92;
    private volatile IReadOnlyDictionary<string, double[]>? _levels;
    private int _levelsPending;

    private sealed record Strip(Border Frame, MeterFader Fader, TextBlock Text);

    private void ShowMixer()
    {
        _strips.Clear();
        MixerPanel.Children.Clear();
        if (_source is null || !Config.Sources.Contains(_source))
        {
            _source = Config.Sources.FirstOrDefault();
            _filter = _source?.Filters.FirstOrDefault();
        }

        foreach (var source in Config.Sources)
        {
            MixerPanel.Children.Add(NewStrip(source));
        }

        MixerPanel.Children.Add(NewSourceButton());
        FitStrips();
        MarkSelected();
        ShowSource();
    }

    private void Mixer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            FitStrips();
        }
    }

    /// <summary>Bis zu fünf Quellen sollen ohne seitliches Scrollen passen, dafür werden die Streifen etwas schmaler.</summary>
    private void FitStrips()
    {
        if (MixerScroller.ActualWidth <= 0 || _strips.Count == 0)
        {
            return;
        }

        var width = Math.Clamp(Math.Floor((MixerScroller.ActualWidth - AddWidth) / _strips.Count) - 10, 112, 150);
        foreach (var strip in _strips.Values)
        {
            strip.Frame.Width = width;
        }
    }

    private Border NewStrip(RecordingSource source)
    {
        var panel = new StackPanel();
        var frame = new Border
        {
            Width = 150, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(10, 8, 10, 9), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5),
            Background = new SolidColorBrush(Color.FromArgb(0x5C, 0, 0, 0)), Child = panel, Cursor = Cursors.Hand,
        };
        frame.MouseLeftButtonDown += (_, _) => Select(source, null);

        var name = new TextBlock { Text = source.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = Explain(source) };
        name.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        var text = new TextBlock { FontSize = 13, Margin = new Thickness(0, 1, 0, 4) };
        text.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        var fader = new MeterFader { Value = source.Decibel, Muted = source.Muted };
        System.Windows.Automation.AutomationProperties.SetName(fader, "Lautstärke " + source.Name);
        fader.PreviewMouseLeftButtonDown += (_, _) => Select(source, null);
        fader.Moved += db =>
        {
            source.Decibel = db;
            text.Text = Decibel(db);
            SendVolume(source);
            if (_source == source)
            {
                ShowSourceRows();
            }
        };
        text.Text = Decibel(source.Decibel);

        var tracks = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = Math.Max(6, Config.Audio.Tracks.Count), Margin = new Thickness(-1, 6, -1, 0) };
        for (var i = 0; i < Config.Audio.Tracks.Count; i++)
        {
            tracks.Children.Add(TrackButton(source, i));
        }

        var mute = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(2, 5, 2, 6), FontSize = 13 };
        void ShowMute()
        {
            mute.Content = source.Muted ? "Stumm" : "Laut";
            mute.ToolTip = source.Muted ? "Wieder einschalten" : "Stumm schalten";
            if (source.Muted)
            {
                (mute.Background, mute.BorderBrush) = (RedSoft, Red);
            }
            else
            {
                mute.ClearValue(BackgroundProperty);
                mute.ClearValue(BorderBrushProperty);
            }

            fader.Muted = source.Muted;
        }

        mute.Click += (_, _) =>
        {
            source.Muted = !source.Muted;
            ShowMute();
            SendVolume(source);
        };
        ShowMute();

        var on = source.Filters.Count(f => f.Enabled);
        var filters = new Button
        {
            Content = source.Filters.Count > 0 ? $"FX {source.Filters.Count}" : "FX", HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(2, 5, 2, 6), FontSize = 13,
            ToolTip = source.Filters.Count == 0 ? "Noch kein Filter" : string.Join("\n", source.Filters.Select(f => f.Name + (f.Enabled ? "" : " (aus)"))),
        };
        if (on > 0)
        {
            filters.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
            filters.SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush");
        }

        filters.Click += (_, _) => Select(source, source.Filters.FirstOrDefault());
        var buttons = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(filters, 2);
        buttons.Children.Add(mute);
        buttons.Children.Add(filters);

        foreach (var child in new UIElement[] { name, text, fader, tracks, buttons })
        {
            panel.Children.Add(child);
        }

        _strips[source.Key] = new Strip(frame, fader, text);
        return frame;
    }

    private System.Windows.Controls.Button TrackButton(RecordingSource source, int track)
    {
        var button = new System.Windows.Controls.Button
        {
            Content = (track + 1).ToString(), Height = 24, Margin = new Thickness(1), Padding = new Thickness(0), FontSize = 12, Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, MinWidth = 0,
        };
        void Look()
        {
            var on = source.IsOn(track);
            button.SetResourceReference(BackgroundProperty, on ? "AccentButtonBackground" : "GlassBrush");
            button.SetResourceReference(ForegroundProperty, on ? "AccentButtonForeground" : "TextFillColorSecondaryBrush");
            button.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
            var name = Config.Audio.Tracks[track].Name;
            button.ToolTip = $"Spur {track + 1}{(name.Length > 0 ? $" „{name}“" : "")}: {(on ? "ist drauf" : "ist nicht drauf")}";
            System.Windows.Automation.AutomationProperties.SetName(button, button.ToolTip.ToString());
        }

        button.Click += (_, _) =>
        {
            source.SetTrack(track, !source.IsOn(track));
            Look();
            OwnRecorder.Save();
        };
        Look();
        return button;
    }

    private Button NewSourceButton()
    {
        var button = new Button
        {
            Width = AddWidth, VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
            ToolTip = "Mikro, PC-Ton oder ein Programm dazunehmen",
        };
        button.Content = new TextBlock { Text = "+\nTonquelle", TextAlignment = TextAlignment.Center };
        button.Click += async (_, _) => await AddSourceMenuAsync(button);
        return button;
    }

    private static string Explain(RecordingSource source) => source.ObsId switch
    {
        RecordingSourceKind.Game => "Der Ton von dem Spiel, das gerade aufgenommen wird",
        RecordingSourceKind.Program => $"Der Ton von {source.Program}",
        RecordingSourceKind.Speakers => "Alles, was aus diesen Boxen oder Kopfhörern kommt",
        _ => source.Name,
    };

    private static string Decibel(double db) => db <= -60 ? "−∞ dB" : string.Create(German, $"{db:0.0} dB").Replace("-", "−");

    private void SendVolume(RecordingSource source)
    {
        _ = OwnRecorder.Link?.SendAsync("volume", new JsonObject { ["key"] = source.Key, ["volume"] = source.Volume, ["muted"] = source.Muted });
        OwnRecorder.Save();
    }

    /// <summary>Kommt 30 mal pro Sekunde aus einem Hintergrund-Thread. Ist die Oberfläche beschäftigt, zählt nur das neueste.</summary>
    private void OnLevels(IReadOnlyDictionary<string, double[]> levels)
    {
        _levels = levels;
        if (Interlocked.Exchange(ref _levelsPending, 1) == 1)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _levelsPending = 0;
            if (_levels is not { } now)
            {
                return;
            }

            foreach (var (key, strip) in _strips)
            {
                var v = now.GetValueOrDefault(key);
                strip.Fader.Show(v?[0] ?? -100, v?[1] ?? -100);
            }
        });
    }

    private void Mixer_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Das Mausrad soll die Seite scrollen, nicht hier hängen bleiben. Mit Umschalttaste geht es seitwärts
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            var scroller = (ScrollViewer)sender;
            scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta);
            return;
        }

        ((UIElement)Parent).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = sender });
    }

    // ---------- Gewählte Quelle ----------

    private void Select(RecordingSource source, RecordingFilter? filter)
    {
        if (_source == source && filter is null)
        {
            return;
        }

        (_source, _filter) = (source, filter ?? source.Filters.FirstOrDefault());
        MarkSelected();
        ShowSource();
        _ = ShowFormsAsync();
    }

    private void MarkSelected()
    {
        foreach (var (key, strip) in _strips)
        {
            strip.Frame.SetResourceReference(Border.BorderBrushProperty, key == _source?.Key ? "AccentFillColorDefaultBrush" : "GlassEdgeBrush");
        }
    }

    private void ShowSource()
    {
        SourceDetail.Visibility = _source is null ? Visibility.Collapsed : Visibility.Visible;
        if (_source is null)
        {
            return;
        }

        FilterTitle.Text = $"Filter auf „{_source.Name}“";
        ShowFilters();
        ShowSourceRows();
    }

    private void ShowFilters()
    {
        FilterPanel.Children.Clear();
        var source = _source!;
        foreach (var filter in source.Filters)
        {
            var row = new DockPanel { LastChildFill = true };
            var frame = new Border { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(9, 4, 4, 4), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5), Child = row, Cursor = Cursors.Hand };
            frame.SetResourceReference(Border.BackgroundProperty, filter == _filter ? "AccentSoftBrush" : "GlassDarkBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, filter == _filter ? "AccentFillColorDefaultBrush" : "GlassEdgeBrush");
            frame.MouseLeftButtonDown += (_, _) => SelectFilter(filter);

            var on = new ToggleSwitch { IsChecked = filter.Enabled, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Filter an oder aus" };
            System.Windows.Automation.AutomationProperties.SetName(on, filter.Name);
            on.Click += (_, _) =>
            {
                filter.Enabled = on.IsChecked == true;
                OwnRecorder.Save();
                RefreshStrip(source);
            };
            var remove = Small(SymbolRegular.Dismiss24, "Filter entfernen", () =>
            {
                source.Filters.Remove(filter);
                FiltersChanged(source.Filters.FirstOrDefault());
            });
            var up = Small(SymbolRegular.ChevronUp24, "Weiter nach oben", () =>
            {
                var at = source.Filters.IndexOf(filter);
                source.Filters.RemoveAt(at);
                source.Filters.Insert(at - 1, filter);
                FiltersChanged(filter);
            });
            up.IsEnabled = source.Filters[0] != filter;
            var name = new TextBlock { Text = filter.Name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = filter.Name };
            name.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
            DockPanel.SetDock(on, Dock.Left);
            DockPanel.SetDock(remove, Dock.Right);
            DockPanel.SetDock(up, Dock.Right);
            foreach (var child in new UIElement[] { on, remove, up, name })
            {
                row.Children.Add(child);
            }

            FilterPanel.Children.Add(frame);
        }

        if (source.Filters.Count == 0)
        {
            FilterPanel.Children.Add(Dim("Noch kein Filter."));
        }

        AddFilterButton.IsEnabled = _catalog is not null;
        FilterDetail.Visibility = _filter is null ? Visibility.Collapsed : Visibility.Visible;
        FilterName.Text = _filter?.Name ?? "";
        VstHint.Visibility = _filter?.Id == "vst_filter" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectFilter(RecordingFilter filter)
    {
        if (_filter != filter)
        {
            _filter = filter;
            ShowFilters();
            _ = ShowFormsAsync();
        }
    }

    private void FiltersChanged(RecordingFilter? selected)
    {
        _filter = selected;
        OwnRecorder.Save();
        ShowFilters();
        RefreshStrip(_source!);
        _ = ShowFormsAsync();
    }

    /// <summary>Streifen einer Quelle neu bauen (Name, Zahl der Filter).</summary>
    private void RefreshStrip(RecordingSource source)
    {
        var at = Config.Sources.IndexOf(source);
        if (at >= 0 && at < MixerPanel.Children.Count - 1)
        {
            MixerPanel.Children.RemoveAt(at);
            MixerPanel.Children.Insert(at, NewStrip(source));
            FitStrips();
            MarkSelected();
        }
    }

    private void AddFilter_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddFilterButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var type in (_catalog?["filters"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            var (id, name) = (ObsValue.Text(type["id"]) ?? "", ObsValue.Text(type["name"]) ?? "");
            Item(menu, name, () =>
            {
                var free = name;
                for (var i = 2; _source!.Filters.Exists(f => f.Name == free); i++)
                {
                    free = $"{name} {i}";
                }

                var filter = new RecordingFilter { Name = free, Id = id };
                _source.Filters.Add(filter);
                FiltersChanged(filter);
            });
        }

        menu.IsOpen = true;
    }

    private RecordingSource? _rowsOf;

    private void ShowSourceRows()
    {
        var source = _source!;
        if (SourceRows.IsKeyboardFocusWithin && _rowsOf == source)
        {
            return; // Gerade hier getippt, die Felder stimmen schon
        }

        _rowsOf = source;
        SourceRows.Children.Clear();
        var name = new Wpf.Ui.Controls.TextBox { Text = source.Name, MaxLength = 40, ClearButtonEnabled = false };
        name.LostKeyboardFocus += (_, _) => Rename(source, name);
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Rename(source, name);
            }
        };
        SourceRows.Children.Add(ObsForm.Row("Name", name));
        if (source.ObsId == RecordingSourceKind.Game)
        {
            SourceRows.Children.Add(Dim("Das ist der Ton von dem Spiel, das gerade aufgenommen wird. Welches das ist, findet Clippy selbst heraus."));
        }

        SourceRows.Children.Add(ObsForm.Row("Lautstärke", Number(-60, 26, 1, "dB", Math.Max(-60, source.Decibel), v =>
        {
            source.Decibel = v <= -60 ? double.NegativeInfinity : v;
            var strip = _strips[source.Key];
            strip.Fader.Value = source.Decibel;
            strip.Text.Text = Decibel(source.Decibel);
            SendVolume(source);
        })));
        SourceRows.Children.Add(ObsForm.Row("Verzögerung", Number(-950, 20000, 0, "ms", source.Sync, v =>
        {
            source.Sync = (int)v;
            OwnRecorder.Save();
        })));

        var balance = new Slider { Minimum = 0, Maximum = 100, Value = source.Balance * 100, TickFrequency = 50, IsSnapToTickEnabled = false, ToolTip = "Links und rechts, Doppelklick = Mitte" };
        System.Windows.Automation.AutomationProperties.SetName(balance, "Balance");
        balance.ValueChanged += (_, e) =>
        {
            source.Balance = Math.Abs(e.NewValue - 50) < 3 ? 0.5 : e.NewValue / 100;
            OwnRecorder.Save();
        };
        balance.MouseDoubleClick += (_, _) => balance.Value = 50;
        SourceRows.Children.Add(ObsForm.Row("Balance", balance));

        var mono = new ToggleSwitch { IsChecked = source.Mono, Content = "Auf Mono mischen", Margin = new Thickness(0, 6, 0, 6) };
        mono.Click += (_, _) =>
        {
            source.Mono = mono.IsChecked == true;
            OwnRecorder.Save();
        };
        SourceRows.Children.Add(mono);
    }

    private void Rename(RecordingSource source, System.Windows.Controls.TextBox box)
    {
        var wanted = box.Text.Trim();
        if (wanted.Length == 0 || wanted == source.Name)
        {
            box.Text = source.Name;
            return;
        }

        source.Name = "";
        source.Name = box.Text = Config.FreeName(wanted);
        FilterTitle.Text = $"Filter auf „{source.Name}“";
        OwnRecorder.Save();
        RefreshStrip(source);
    }

    private async Task ShowSourceFormsAsync()
    {
        if (_source is null)
        {
            return;
        }

        AddFilterButton.IsEnabled = _catalog is not null;
        if (_source.ObsId == RecordingSourceKind.Game)
        {
            SourceForm.Clear();
        }
        else
        {
            await SourceForm.ShowAsync("input", _source.ObsId, _source.Settings);
        }

        if (_filter is null)
        {
            FilterForm.Clear();
        }
        else
        {
            await FilterForm.ShowAsync("filter", _filter.Id, _filter.Settings);
        }
    }

    // ---------- Tonquelle dazu oder weg ----------

    private async Task AddSourceMenuAsync(Button button)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        if (Config.Sources.All(s => s.ObsId != RecordingSourceKind.Game))
        {
            Item(menu, "Das Spiel", () => AddSource("Spiel", RecordingSourceKind.Game, []));
        }

        Item(menu, "Mikro oder Eingang", () => AddSource("Mikro", RecordingSourceKind.Microphone, new JsonObject { ["device_id"] = "default" }));
        Item(menu, "PC-Ton (Boxen oder Kopfhörer)", () => AddSource("PC-Ton", RecordingSourceKind.Speakers, new JsonObject { ["device_id"] = "default" }));
        menu.Items.Add(new Separator());
        var programs = await ProgramsAsync();
        menu.Items.Add(new System.Windows.Controls.MenuItem { Header = programs.Count > 0 ? "Ein Programm, das gerade läuft:" : "Programme erscheinen hier, sobald die Aufnahme läuft", IsEnabled = false });
        foreach (var program in programs)
        {
            Item(menu, $"{program.Name} ({program.Exe})", () => AddSource(program.Name, RecordingSourceKind.Program, RecordingPresets.Program(new(program.Name, program.Exe, program.Class))));
        }

        menu.IsOpen = true;
    }

    private sealed record Program(string Name, string Exe, string Class);

    /// <summary>Programme mit Fenster, jedes einmal. Kommt von derselben Liste, die auch OBS zeigt.</summary>
    private async Task<List<Program>> ProgramsAsync()
    {
        var answer = OwnRecorder.Link is { } link
            ? await link.AskAsync("page", new JsonObject { ["kind"] = "input", ["id"] = RecordingSourceKind.Program, ["settings"] = new JsonObject() }) : null;
        var windows = (answer?["data"]?["properties"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(p => ObsValue.Text(p["name"]) == "window");
        return ((windows?["items"] as JsonArray)?.OfType<JsonObject>() ?? [])
            .Select(i => ObsWindow.Parse(ObsValue.Text(i["value"])))
            .Where(w => w.Exe.Length > 0 && !w.Exe.StartsWith("ClipManager", StringComparison.OrdinalIgnoreCase) && !w.Exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(w => w.Exe.ToUpperInvariant()).Select(w => new Program(NiceName(w.Exe), w.Exe, w.Class)).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string NiceName(string exe)
    {
        var known = Core.Obs.ObsSetupPlan.KnownBrowsers.FirstOrDefault(b => b.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
        var name = known?.Name ?? System.IO.Path.GetFileNameWithoutExtension(exe);
        return name.Length > 0 ? char.ToUpper(name[0]) + name[1..] : exe;
    }

    private void AddSource(string name, string obsId, JsonObject settings)
    {
        var source = new RecordingSource { Key = Config.NewKey(), Name = Config.FreeName(name), ObsId = obsId, Settings = settings, Mixers = 1 };
        Config.Sources.Add(source);
        OwnRecorder.Save();
        (_source, _filter) = (source, null);
        ShowMixer();
        _ = ShowFormsAsync();
    }

    private async void RemoveSource_Click(object sender, RoutedEventArgs e)
    {
        if (_source is not { } source || !await Dialogs.ConfirmAsync("Quelle entfernen?", $"„{source.Name}“ ist dann in neuen Clips nicht mehr zu hören. Auch ihre Filter sind weg.", "Entfernen"))
        {
            return;
        }

        Config.Sources.Remove(source);
        OwnRecorder.Save();
        (_source, _filter) = (null, null);
        ShowMixer();
        _ = ShowFormsAsync();
    }

    // ---------- Spuren ----------

    private static readonly int[] Bitrates = [96, 128, 160, 192, 256, 320];

    private void ShowTracks()
    {
        TrackPanel.Children.Clear();
        foreach (var (index, track) in Config.Audio.Tracks.Index())
        {
            var name = new Wpf.Ui.Controls.TextBox { Text = track.Name, MaxLength = 40, ClearButtonEnabled = false };
            name.TextChanged += (_, _) =>
            {
                track.Name = name.Text.Trim();
                OwnRecorder.Save();
            };
            name.LostKeyboardFocus += (_, _) =>
            {
                OwnRecorder.PassTrackNamesOn();
                App.SaveSettings();
                ShowMixer();
            };
            var bitrate = Combo(Bitrates.Append(track.Bitrate).Distinct().Order().Select(b => ($"{b} kbit/s", b)), track.Bitrate, b => track.Bitrate = b);
            bitrate.ToolTip = "Ton-Qualität dieser Spur. 160 reicht für fast alles.";
            bitrate.Margin = new Thickness(0, 6, 0, 0);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            if (Config.Audio.Tracks.Count > 1)
            {
                var remove = Small(SymbolRegular.Dismiss24, $"Spur {index + 1} entfernen", () =>
                {
                    Config.RemoveTrack(index);
                    TracksChanged();
                });
                DockPanel.SetDock(remove, Dock.Right);
                head.Children.Add(remove);
            }

            var label = Dim($"Spur {index + 1}");
            label.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(label);
            var panel = new StackPanel { Width = 176, Margin = new Thickness(0, 0, 14, 12) };
            panel.Children.Add(head);
            panel.Children.Add(name);
            panel.Children.Add(bitrate);
            TrackPanel.Children.Add(panel);
        }

        if (Config.Audio.Tracks.Count < RecordingConfig.MaxTracks)
        {
            var add = new Button { Content = "+ Spur", VerticalAlignment = VerticalAlignment.Center };
            add.Click += (_, _) =>
            {
                Config.Audio.Tracks.Add(new RecordingTrack { Name = $"Spur {Config.Audio.Tracks.Count + 1}" });
                TracksChanged();
            };
            TrackPanel.Children.Add(add);
        }
    }

    private void TracksChanged()
    {
        OwnRecorder.Save();
        OwnRecorder.PassTrackNamesOn();
        App.SaveSettings();
        ShowTracks();
        ShowMixer();
    }

    // ---------- Bausteine ----------

    private static Button Small(SymbolRegular symbol, string text, Action click)
    {
        var button = new Button
        {
            Icon = new SymbolIcon(symbol) { FontSize = 14 }, Width = 30, Height = 30, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0), ToolTip = text,
            Appearance = ControlAppearance.Transparent, VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    private static TextBlock Dim(string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 2, 0, 6) };
        block.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        return block;
    }

    private static void Item(ContextMenu menu, string text, Action click)
    {
        var item = new System.Windows.Controls.MenuItem { Header = new TextBlock { Text = text } }; // als TextBlock, sonst wird aus „_“ eine Tastenhilfe
        item.Click += (_, _) => click();
        menu.Items.Add(item);
    }

    private static NumberBox Number(double min, double max, int digits, string unit, double value, Action<double> edited)
    {
        var box = new NumberBox(min, max, digits, unit) { Value = value, Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        box.Edited += edited;
        return box;
    }

    private sealed record Choice<T>(string Text, T Value)
    {
        public override string ToString() => Text;
    }

    /// <summary>Auswahl, die sich selbst speichert.</summary>
    private static ComboBox Combo<T>(IEnumerable<(string Text, T Value)> choices, T current, Action<T> changed)
    {
        var combo = new ComboBox { MaxDropDownHeight = 420 };
        foreach (var (text, value) in choices)
        {
            var item = new Choice<T>(text, value);
            combo.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(value, current))
            {
                combo.SelectedItem = item;
            }
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is Choice<T> choice)
            {
                changed(choice.Value);
                OwnRecorder.Save();
            }
        };
        return combo;
    }
}
