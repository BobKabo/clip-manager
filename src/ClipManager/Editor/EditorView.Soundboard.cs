using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ClipManager.Core;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;
using ClipManager.Core.Media;
using ClipManager.Views;
using Wpf.Ui.Controls;

namespace ClipManager.Editor;

/// <summary>
/// Sound fürs Discord-Soundboard (eyt, 28.12.2026): Bereich in einer Tonspur oder im Filmstreifen aufziehen oder Rechtsklick
/// auf einen eingefügten Sound öffnet die Karte (<see cref="SoundboardCard"/>). Der Bereich liegt wie beim GIF im Filmstreifen
/// (<see cref="TimelineControl.GifRange"/>, hier grün), deshalb ist immer nur eine der beiden Karten offen. Das Hochladen
/// macht man selbst in Discord: Webhooks können keine Soundboard-Sounds anlegen, das kann nur ein Bot.
/// </summary>
public partial class EditorView
{
    /// <summary>So weit springen − und + auf der Karte.</summary>
    private static readonly TimeSpan SoundboardNudge = TimeSpan.FromSeconds(0.1);

    private bool _soundboardOpen;
    private TimeRange _soundboardRange;

    /// <summary>Über dieser Stelle steht die Karte (wandert mit − und + nicht mit, wie beim GIF).</summary>
    private TimeSpan _soundboardAnchor;

    private bool _soundboardPositionQueued;
    private CancellationTokenSource? _soundboardCts;
    private Task _soundboardTask = Task.CompletedTask;
    private string? _soundboardFile;
    private MediaPlayer? _soundboardPlayer;

    private void InitSoundboard()
    {
        SoundboardPanel.CloseRequested += (_, _) => CloseSoundboard();
        SoundboardPanel.RangeStepRequested += (_, step) => NudgeSoundboard(step.Edge, step.Direction);
        SoundboardPanel.StartRequested += (_, _) => StartSoundboard();
        SoundboardPanel.PlayRequested += (_, _) => ToggleSoundboardPlayback();
        SoundboardPanel.SaveAsRequested += (_, _) => _ = SaveSoundboardAsync();
        SoundboardPanel.ExplorerRequested += (_, _) => ShowSoundboardInExplorer();
        SoundboardPanel.AgainRequested += (_, _) => AdjustSoundboard();
        SoundboardPanel.DragRequested += (_, _) =>
        {
            if (FinishedSoundboard() is { } file)
            {
                DragOut(SoundboardPanel, file);
            }
        };
        SoundboardPanel.PreviewMouseDown += (_, _) => Panel.SetZIndex(SoundboardPanel, 0); // wieder nach vorne (siehe YieldSoundboard)
        SoundboardPanel.SizeChanged += (_, _) => PositionSoundboard();
        ZoomCardLayer.SizeChanged += (_, _) => QueuePositionSoundboard();
        TimelineView.Rendered += (_, _) => QueuePositionSoundboard();

        // Neben das Namensfeld geklickt: die Tastenkürzel gehören wieder dem Editor.
        PreviewMouseDown += (_, _) =>
        {
            if (SoundboardPanel.IsKeyboardFocusWithin && !SoundboardPanel.IsMouseOver)
            {
                Focus();
            }
        };
    }

    // ---------- Karte auf und zu ----------

    /// <summary>
    /// Menüeintrag für einen aufgezogenen Bereich oder eingefügten Sound. Fehlt, wenn es keinen Ton gibt, solange ein GIF
    /// oder Sound gemacht wird und wenn der Bereich ganz vor dem Anfang oder hinter dem Ende des Clips liegt.
    /// Die Karte geht erst auf, wenn das Menü zu ist: mitten im Klick geöffnet blieb das alte Bild der Zeitleiste stehen,
    /// der grüne Bereich fehlte.
    /// </summary>
    private (string, SymbolRegular, Action) SoundboardMenuItem(TimeSpan start, TimeSpan end, int? track = null, string? soundId = null) =>
        GifBusy || _soundboardCts != null || _timeline is not { } timeline || end <= timeline.In || start >= timeline.Out || SoundboardSources().Count == 0
            ? default
            : (L.F($"Als Discord-Sound … ({TimeText.Format(end - start)})"), SymbolRegular.MusicNote224,
                () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => OpenSoundboard(new TimeRange(start, end), track, soundId)));

    /// <summary>Was zur Wahl steht: alles zusammen, jede Tonspur, jeder eingefügte Sound.</summary>
    private List<SoundboardSource> SoundboardSources()
    {
        var sources = new List<SoundboardSource>();
        if (_timeline is not { } timeline)
        {
            return sources;
        }

        foreach (var track in timeline.Tracks)
        {
            var name = track.Index < _trackRows.Count ? _trackRows[track.Index].Name : L.F($"Spur {track.Index + 1}");
            sources.Add(new SoundboardSource(L.F($"Nur {name}"), Track: track.Index));
        }

        if (Features.Overlays)
        {
            sources.AddRange(timeline.Overlays.Where(o => o.IsSound).Select(o => new SoundboardSource(L.F($"Nur „{o.Label}“"), SoundId: o.Id)));
        }

        if (sources.Count > 1)
        {
            sources.Insert(0, new SoundboardSource(L.T("Alles, was man hört")));
        }

        return sources;
    }

    private void OpenSoundboard(TimeRange selection, int? track, string? soundId)
    {
        if (_timeline is not { } timeline || _closed || IsFullscreen || GifBusy || _soundboardCts != null)
        {
            return;
        }

        // Die anderen Karten sitzen an derselben Stelle, und das GIF benutzt denselben Bereich im Filmstreifen.
        SetPlaying(false);
        CloseGif();
        HideStillCard();
        SelectZoom(null);
        SelectOverlay(null);
        StopSoundboardPlayback();

        var label = soundId != null ? timeline.FindOverlay(soundId)?.Label : null;
        SoundboardPanel.SoundName = SoundboardLimits.CleanName(label != null ? Path.GetFileNameWithoutExtension(label) : ClipTitle.Text);
        SoundboardPanel.SetSources(SoundboardSources(), new SoundboardSource("", track, soundId));
        SoundboardPanel.ShowSetup();
        Panel.SetZIndex(SoundboardPanel, 0);
        var wasOpen = _soundboardOpen;
        _soundboardOpen = true;
        var range = ClipSelection.Fit(selection, timeline.In, timeline.Out, timeline.KeptRanges, timeline.Speeds);
        _soundboardAnchor = Middle(range);
        SetSoundboardRange(range);
        UpdateSoundboardVisibility();
        if (!wasOpen)
        {
            Motion.FadeIn(SoundboardPanel, fromY: 8, durationMs: 160);
        }
    }

    private void CloseSoundboard()
    {
        _soundboardCts?.Cancel();
        StopSoundboardPlayback();
        if (!_soundboardOpen)
        {
            return;
        }

        if (SoundboardPanel.IsKeyboardFocusWithin)
        {
            Focus();
        }

        _soundboardOpen = false;
        ShowStripRange();
        Motion.FadeOut(SoundboardPanel, done: UpdateSoundboardVisibility);
    }

    /// <summary>Wie <see cref="YieldGif"/>: Karte von Sound oder Zoom geht auf, ein fertiger Sound bleibt dahinter offen.</summary>
    private void YieldSoundboard()
    {
        if (!_soundboardOpen)
        {
            return;
        }

        if (SoundboardPanel.Step == SoundboardStep.Setup)
        {
            CloseSoundboard();
        }
        else
        {
            Panel.SetZIndex(SoundboardPanel, -1);
        }
    }

    private void UpdateSoundboardVisibility()
    {
        SoundboardPanel.Visibility = _soundboardOpen && !IsFullscreen ? Visibility.Visible : Visibility.Collapsed;
        ShowStripRange();
        PositionSoundboard();
    }

    /// <summary>Der Bereich im Filmstreifen gehört der Karte, die gerade offen ist (GIF blau, Discord-Sound grün).</summary>
    private void ShowStripRange()
    {
        TimelineView.GifRangeIsSound = _soundboardOpen;
        TimelineView.GifRange = _soundboardOpen ? _soundboardRange : _gifOpen ? _gifRange : null;
    }

    /// <summary>Mittig über dem grünen Bereich, aber nicht neben die Zeitleiste hinaus.</summary>
    private void PositionSoundboard()
    {
        _soundboardPositionQueued = false;
        if (SoundboardPanel.Visibility != Visibility.Visible || !TimelineView.IsVisible)
        {
            return;
        }

        SoundboardPanel.UpdateLayout();
        GeneralTransform toLayer;
        try
        {
            toLayer = TimelineView.TransformToVisual(ZoomCardLayer);
        }
        catch (InvalidOperationException)
        {
            return; // gerade umgehängt (Vollbild)
        }

        var (width, height) = (SoundboardPanel.ActualWidth, SoundboardPanel.ActualHeight);
        var strip = toLayer.TransformBounds(TimelineView.StripRect);
        var middle = toLayer.Transform(new Point(TimelineView.XOf(_soundboardAnchor), 0)).X;
        var left = Math.Clamp(middle - width / 2, strip.Left - 4, Math.Max(strip.Left - 4, strip.Right + 4 - width));
        Canvas.SetLeft(SoundboardPanel, Math.Round(Math.Clamp(left, 8, Math.Max(8, ZoomCardLayer.ActualWidth - width - 8))));
        Canvas.SetTop(SoundboardPanel, Math.Round(Math.Max(0, strip.Top - 14 - height)));
        PositionStillCard();
    }

    private void QueuePositionSoundboard()
    {
        if (_soundboardPositionQueued || SoundboardPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        _soundboardPositionQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PositionSoundboard);
    }

    // ---------- Einstellen ----------

    /// <summary>Teile der Stelle, die im Sound landen (ohne Rausgeschnittenes), und wie lang er wird.</summary>
    private (List<TimeRange> Kept, double Seconds) SoundboardContent()
    {
        var kept = ClipSelection.KeptWithin(_timeline!.KeptRanges, _soundboardRange.Start, _soundboardRange.End);
        return (kept, ClipSelection.OutputLength(kept, _timeline.Speeds).TotalSeconds);
    }

    private void SetSoundboardRange(TimeRange range)
    {
        if (SoundboardPanel.Step == SoundboardStep.Done)
        {
            AdjustSoundboard(); // grünen Bereich nach dem fertigen Sound verschoben: neuer Sound
        }

        _soundboardRange = range;
        ShowStripRange();
        RefreshSoundboard();
    }

    private void RefreshSoundboard()
    {
        if (_timeline == null || !_soundboardOpen || SoundboardPanel.Step != SoundboardStep.Setup)
        {
            return;
        }

        var seconds = SoundboardContent().Seconds;
        TimelineView.GifLabel = $"Discord · {SnapshotTexts.Length(seconds)}";
        SoundboardPanel.SetRange(_soundboardRange, seconds);
    }

    private void NudgeSoundboard(int edge, int direction)
    {
        if (_timeline is not { } timeline)
        {
            return;
        }

        SetPlaying(false);
        var by = SoundboardNudge * direction;
        var range = edge < 0
            ? ClipSelection.MoveStart(_soundboardRange, _soundboardRange.Start + by, timeline.In, timeline.KeptRanges, timeline.Speeds)
            : ClipSelection.MoveEnd(_soundboardRange, _soundboardRange.End + by, timeline.Out, timeline.KeptRanges, timeline.Speeds);
        SetSoundboardRange(range);
        Seek(edge < 0 ? range.Start : range.End);
    }

    /// <summary>Zeitleiste geändert (Schnitte, Tempo, Sounds, Rückgängig): Auswahl, Bereich und Länge nachziehen.</summary>
    private void OnSoundboardTimelineChanged()
    {
        if (_timeline is not { } timeline || !_soundboardOpen || SoundboardPanel.Step != SoundboardStep.Setup)
        {
            return;
        }

        SoundboardPanel.SetSources(SoundboardSources(), SoundboardPanel.Source);
        SetSoundboardRange(ClipSelection.Fit(_soundboardRange, timeline.In, timeline.Out, timeline.KeptRanges, timeline.Speeds));
    }

    private void AdjustSoundboard()
    {
        StopSoundboardPlayback();
        SoundboardPanel.ShowSetup();
        OnSoundboardTimelineChanged();
    }

    // ---------- Sound machen ----------

    private void StartSoundboard()
    {
        if (_timeline is not { } timeline || !_soundboardOpen || SoundboardPanel.Step != SoundboardStep.Setup)
        {
            return;
        }

        if (SoundboardContent().Seconds > SoundboardLimits.MaxSeconds + SoundboardCard.SoundboardSlack)
        {
            var range = ClipSelection.Shorten(_soundboardRange, timeline.KeptRanges, timeline.Speeds, SoundboardLimits.MaxSeconds);
            SetSoundboardRange(range);
            Seek(range.End);
            return;
        }

        _ = MakeSoundboardAsync();
    }

    private async Task MakeSoundboardAsync()
    {
        if (_timeline is not { } timeline || _soundboardCts != null || _closed || SoundboardPanel.Source is not { } source)
        {
            return;
        }

        if (App.LocateFfmpeg() is not { } ffmpeg)
        {
            await Dialogs.ErrorAsync(L.T("FFmpeg wurde nicht gefunden. Ohne FFmpeg geht kein Discord-Sound (siehe Einstellungen)."));
            return;
        }

        var (kept, _) = SoundboardContent();
        if (kept.Count == 0)
        {
            return;
        }

        var name = SoundboardLimits.CleanName(SoundboardPanel.SoundName);
        var cts = new CancellationTokenSource();
        _soundboardCts = cts;
        SetPlaying(false);
        TimelineView.GifRangeLocked = true;
        SoundboardPanel.ShowBusy();
        string? premix = null;
        string? error = null;
        try
        {
            var (tracks, sounds) = SoundboardAudio(timeline, source);
            if (UsesEffects && tracks.Count > 0)
            {
                // Mit VST-Plugins: wie beim Export erst selbst mischen.
                CaptureEffectStates();
                premix = await RenderEffectsMixAsync(_clip, timeline, kept[0].Start, kept[^1].End, null, cts.Token, source.Track)
                    ?? throw new InvalidOperationException(L.T("Die Tonspuren konnten nicht geholt werden."));
            }

            var request = new SoundboardRequest(
                ffmpeg.Ffmpeg,
                _clip.Path,
                ExportCommand.FreePath(App.ExportTempFolder, name, ".mp3"),
                kept,
                tracks,
                timeline.Speeds.ToList(),
                sounds,
                premix);
            var run = Task.Run(() => new SoundboardExporter().RunAsync(request, cts.Token));
            _soundboardTask = run;
            var result = await run;
            cts.Token.ThrowIfCancellationRequested();
            if (result.Success)
            {
                _soundboardFile = request.Output;
                SoundboardPanel.ShowDone(request.Output, $"{SnapshotTexts.Length(request.Seconds)} · {SnapshotTexts.Size(result.Bytes)} · {L.T("passt für Discord")}");
            }
            else
            {
                error = result.Error;
            }
        }
        catch (OperationCanceledException)
        {
            // Karte oder Editor zu
        }
        catch (Exception ex)
        {
            Log.Error($"Discord-Sound aus \"{_clip.Path}\" ist fehlgeschlagen", ex);
            error = ex.Message;
        }
        finally
        {
            _soundboardCts = null;
            TimelineView.GifRangeLocked = false;
            cts.Dispose();
            ExportWindow.DeleteFile(premix);
        }

        if (!_closed && _soundboardOpen && SoundboardPanel.Step == SoundboardStep.Busy)
        {
            AdjustSoundboard();
            if (error != null)
            {
                await Dialogs.ErrorAsync(L.F($"Der Sound hat nicht geklappt.\n\n{Shorten(error)}"));
            }
        }
    }

    /// <summary>
    /// Tonspuren und eingefügte Sounds für die Auswahl. Eine einzelne Spur kommt auch dann, wenn sie im Clip aus oder leise
    /// gestellt ist (die Lautstärke gleicht Clippy ohnehin an), ihre stummen und leiseren Stellen gelten weiter.
    /// </summary>
    private static (IReadOnlyList<TrackEdit> Tracks, List<SoundLayer> Sounds) SoundboardAudio(EditTimeline timeline, SoundboardSource source)
    {
        if (source.Track is { } index)
        {
            return (timeline.Tracks.Where(t => t.Index == index).Select(t => t with { Enabled = true, Volume = 1 }).ToList(), new List<SoundLayer>());
        }

        var sounds = timeline.Overlays
            .Where(o => Features.Overlays && o.IsSound && o.SoundPath != null && File.Exists(o.SoundPath))
            .Where(o => source.SoundId != null ? o.Id == source.SoundId : o.Volume > 0)
            .Select(SoundLayer.From)
            .ToList();
        if (source.SoundId != null)
        {
            return (Array.Empty<TrackEdit>(), sounds.Select(s => s with { Volume = 1 }).ToList());
        }

        var tracks = timeline.AudibleTracks.ToList();
        return (Features.Overlays ? OverlaySounds.WithClipDucking(tracks, timeline.Overlays) : tracks, sounds);
    }

    // ---------- Fertiger Sound ----------

    /// <summary>Der fertige Sound, falls er noch da ist (liegt nur 2 Tage im Zwischenspeicher).</summary>
    private string? FinishedSoundboard()
    {
        if (SoundboardPanel.Step != SoundboardStep.Done || _soundboardFile is not { } file)
        {
            return null;
        }

        if (File.Exists(file))
        {
            return file;
        }

        SoundboardPanel.ShowNote(L.T("Der Sound liegt nicht mehr im Zwischenspeicher. Mach ihn über „Nochmal anpassen“ einfach neu."), problem: true);
        return null;
    }

    private void ToggleSoundboardPlayback()
    {
        if (_soundboardPlayer != null)
        {
            StopSoundboardPlayback();
            return;
        }

        if (FinishedSoundboard() is not { } file)
        {
            return;
        }

        SetPlaying(false);
        var player = new MediaPlayer { Volume = Math.Clamp(App.Settings.PreviewVolume, 0, 1) };
        player.MediaEnded += (_, _) => StopSoundboardPlayback(player);
        player.MediaFailed += (_, e) =>
        {
            Log.Error($"Discord-Sound \"{file}\" ließ sich nicht abspielen", e.ErrorException);
            StopSoundboardPlayback(player);
            SoundboardPanel.ShowNote(L.T("Abspielen ging nicht. Speichern geht trotzdem."), problem: true);
        };
        _soundboardPlayer = player;
        SoundboardPanel.SetPlaying(true);
        player.Open(new Uri(file));
        player.Play();
    }

    /// <summary>Anhalten und die Datei loslassen. <paramref name="only"/>: nur, wenn noch dieser Player läuft.</summary>
    private void StopSoundboardPlayback(MediaPlayer? only = null)
    {
        if (_soundboardPlayer is not { } player || (only != null && !ReferenceEquals(only, player)))
        {
            return;
        }

        _soundboardPlayer = null;
        player.Close();
        SoundboardPanel.SetPlaying(false);
    }

    private async Task SaveSoundboardAsync()
    {
        if (FinishedSoundboard() is not { } file)
        {
            return;
        }

        StopSoundboardPlayback();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("Discord-Sound speichern"),
            FileName = Path.GetFileName(file),
            InitialDirectory = Directory.Exists(App.ExportFolder) ? App.ExportFolder : Path.GetDirectoryName(_clip.Path),
            Filter = "MP3|*.mp3",
            DefaultExt = ".mp3",
            AddExtension = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            await Task.Run(() => File.Copy(file, dialog.FileName, overwrite: true));
            SoundboardPanel.ShowNote(L.F($"Gespeichert in {SnapshotTexts.Folder(Path.GetDirectoryName(dialog.FileName) ?? "")}."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Discord-Sound konnte nicht nach \"{dialog.FileName}\" gespeichert werden", ex);
            SoundboardPanel.ShowNote(L.F($"Speichern ging nicht: {Shorten(ex.Message)}"), problem: true);
        }
    }

    private void ShowSoundboardInExplorer()
    {
        if (FinishedSoundboard() is not { } file)
        {
            return;
        }

        try
        {
            ShellFiles.ShowInExplorer(file);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error($"Explorer für \"{file}\" ging nicht auf", ex);
        }
    }
}
