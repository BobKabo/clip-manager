using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;

namespace ClipManager.Editor;

/// <summary>Was die Soundboard-Karte gerade zeigt.</summary>
public enum SoundboardStep
{
    Setup,
    Busy,
    Done,
}

/// <summary>
/// Was im Sound zu hören ist: eine Tonspur (<paramref name="Track"/>), ein eingefügter Sound (<paramref name="SoundId"/>)
/// oder, wenn beides fehlt, alles, was man im Clip hört.
/// </summary>
public sealed record SoundboardSource(string Name, int? Track = null, string? SoundId = null)
{
    public override string ToString() => Name;

    public bool SameAs(SoundboardSource other) => Track == other.Track && SoundId == other.SoundId;
}

/// <summary>
/// Karte „Sound fürs Discord-Soundboard“ über der Zeitleiste: Ton, Name und Bereich wählen, danach anhören und speichern.
/// Zeigt nur an und meldet Klicks, gerechnet wird im Editor (EditorView.Soundboard.cs).
/// </summary>
public partial class SoundboardCard : UserControl
{
    private Point? _dragStart;

    public SoundboardCard()
    {
        InitializeComponent();
        NameBox.MaxLength = SoundboardLimits.MaxName;
        LimitText.Text = L.F($"Discord erlaubt höchstens {SoundboardLimits.DiscordSeconds:0.0} s. Clippy bleibt knapp darunter, damit es sicher passt.");
        SetPlaying(false);
    }

    public event EventHandler? CloseRequested;

    /// <summary>− oder + am Bereich: Edge −1 = Anfang, 1 = Ende, Direction −1 = früher, 1 = später.</summary>
    public event EventHandler<(int Edge, int Direction)>? RangeStepRequested;

    /// <summary>Großer Knopf: Sound machen, oder erst kürzen, solange die Stelle zu lang ist.</summary>
    public event EventHandler? StartRequested;

    public event EventHandler? PlayRequested;

    public event EventHandler? SaveAsRequested;

    public event EventHandler? ExplorerRequested;

    /// <summary>Der fertige Sound wird gezogen (der Editor startet das eigentliche Ziehen).</summary>
    public event EventHandler? DragRequested;

    /// <summary>„Nochmal anpassen“: zurück zum Einstellen.</summary>
    public event EventHandler? AgainRequested;

    public SoundboardStep Step { get; private set; }

    public string SoundName
    {
        get => NameBox.Text;
        set => NameBox.Text = value;
    }

    public SoundboardSource? Source => SourceCombo.SelectedItem as SoundboardSource;

    /// <summary>Auswahl „Ton“ füllen. Gewählt bleibt <paramref name="selected"/>, sonst der erste Eintrag.</summary>
    public void SetSources(IReadOnlyList<SoundboardSource> sources, SoundboardSource? selected)
    {
        if (SourceCombo.ItemsSource is not IReadOnlyList<SoundboardSource> old || !old.SequenceEqual(sources))
        {
            SourceCombo.ItemsSource = sources;
        }

        SourceCombo.SelectedItem = sources.FirstOrDefault(s => selected?.SameAs(s) == true) ?? sources.FirstOrDefault();
    }

    /// <summary>Aufgeklappte Auswahl „Ton“ zuklappen (Esc), true = sie war offen.</summary>
    public bool CloseSourceList()
    {
        var open = SourceCombo.IsDropDownOpen;
        SourceCombo.IsDropDownOpen = false;
        return open;
    }

    public void ShowSetup() => Show(SoundboardStep.Setup);

    public void ShowBusy()
    {
        Show(SoundboardStep.Busy);
        StartButton.Content = L.T("Mache Sound …");
    }

    /// <param name="seconds">Länge im fertigen Sound (ohne Rausgeschnittenes, mit Zeitlupe).</param>
    public void SetRange(TimeRange range, double seconds)
    {
        var (start, end) = (TimeText.Format(range.Start), TimeText.Format(range.End));
        StartText.Text = start;
        EndText.Text = end;
        RangeInfo.Text = $"{start} – {end}";
        LengthText.Text = SnapshotTexts.Length(seconds);
        LengthBar.Value = seconds / SoundboardLimits.MaxSeconds;

        var tooLong = seconds > SoundboardLimits.MaxSeconds + SoundboardSlack;
        var nothing = seconds <= 0;
        FitText.Text = nothing ? L.T("Hier ist alles rausgeschnitten")
            : tooLong ? L.F($"{SnapshotTexts.Length(seconds - SoundboardLimits.MaxSeconds)} zu lang")
            : L.T("Passt fürs Soundboard");
        FitText.Foreground = EditorColors.Brush(nothing || tooLong ? App.Colors.Danger : EditorColors.Signal);
        LengthBar.Fill = FitText.Foreground;
        StartButton.Content = tooLong ? L.F($"Auf {SnapshotTexts.Length(SoundboardLimits.MaxSeconds)} kürzen") : L.T("Sound machen");
        StartButton.IsEnabled = !nothing;
    }

    /// <summary>So viel darf es wegen gerundeter Zeiten drüber sein, der Export schneidet genau ab.</summary>
    public const double SoundboardSlack = 0.05;

    public void ShowDone(string file, string info)
    {
        FileText.Text = Path.GetFileName(file);
        FileText.ToolTip = FileText.Text;
        DoneInfo.Text = info;
        ShowNote(null);
        SetPlaying(false);
        Show(SoundboardStep.Done);
    }

    public void SetPlaying(bool playing) => PlayButton.Content = playing ? L.T("Stopp") : L.T("Anhören");

    /// <summary>Kurze Meldung unter dem Knopf (im Signal, bei <paramref name="problem"/> rot).</summary>
    public void ShowNote(string? text, bool problem = false)
    {
        NoteText.Text = text ?? "";
        NoteText.Foreground = EditorColors.Brush(problem ? App.Colors.Danger : EditorColors.Signal);
        NoteBox.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Show(SoundboardStep step)
    {
        Step = step;
        SetupPanel.IsEnabled = step != SoundboardStep.Busy;
        SetupPanel.Visibility = step == SoundboardStep.Done ? Visibility.Collapsed : Visibility.Visible;
        DonePanel.Visibility = step == SoundboardStep.Done ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Klicks ----------

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void StartEarlier_Click(object sender, RoutedEventArgs e) => RangeStepRequested?.Invoke(this, (-1, -1));

    private void StartLater_Click(object sender, RoutedEventArgs e) => RangeStepRequested?.Invoke(this, (-1, 1));

    private void EndEarlier_Click(object sender, RoutedEventArgs e) => RangeStepRequested?.Invoke(this, (1, -1));

    private void EndLater_Click(object sender, RoutedEventArgs e) => RangeStepRequested?.Invoke(this, (1, 1));

    private void Start_Click(object sender, RoutedEventArgs e) => StartRequested?.Invoke(this, EventArgs.Empty);

    private void Play_Click(object sender, RoutedEventArgs e) => PlayRequested?.Invoke(this, EventArgs.Empty);

    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveAsRequested?.Invoke(this, EventArgs.Empty);

    private void Explorer_Click(object sender, RoutedEventArgs e) => ExplorerRequested?.Invoke(this, EventArgs.Empty);

    private void Again_Click(object sender, MouseButtonEventArgs e) => AgainRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Solange man im Namen tippt, bekommt der Editor keine Tasten.</summary>
    private void Name_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Key == Key.Enter && StartButton.IsEnabled)
        {
            e.Handled = true;
            StartRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Drag_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _dragStart = e.GetPosition(this);

    private void Drag_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not { } start)
        {
            _dragStart = null;
            return;
        }

        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance)
        {
            _dragStart = null;
            DragRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
