using System.Windows;
using System.Windows.Controls;
using ClipManager.Core;
using ClipManager.Core.Media;
using ClipManager.Core.Obs;
using ClipManager.Core.Recording;
using ClipManager.ObsSetup;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClipManager.Recording;

/// <summary>Profil und Szenensammlung aus OBS aussuchen und vorher sehen, was davon mitkommt.</summary>
public partial class RecordingImportWindow : FluentWindow
{
    private readonly string _root = ObsConfigWriter.DefaultConfigRoot;
    private ObsImportResult? _read;

    public RecordingImportWindow()
    {
        InitializeComponent();
        var profiles = ObsConfigReader.ListProfiles(_root);
        var scenes = ObsConfigReader.ListSceneCollections(_root);
        var (profile, collection) = ObsConfigReader.CurrentSelection(_root);
        ProfileCombo.ItemsSource = profiles;
        ScenesCombo.ItemsSource = scenes;
        ProfileCombo.SelectedItem = Find(profiles, profile);
        ScenesCombo.SelectedItem = Find(scenes, collection);

        Show(scenes.Count > 0);
        Loaded += async (_, _) => await FindNvidiaAsync();
    }

    private bool _nvidia;

    /// <summary>Den Kodierer schreibt OBS im einfachen Modus nur auf, wenn man ihn umgestellt hat. Sonst hängt er von der Grafikkarte ab.</summary>
    private async Task FindNvidiaAsync()
    {
        try
        {
            _nvidia = (await App.GetFfmpegStatusAsync()).Nvidia == GpuEncoderState.Available;
        }
        catch (Exception ex)
        {
            Log.Error("Grafikkarte erkennen", ex);
        }

        if (_nvidia && IsVisible)
        {
            Show(ScenesCombo.Items.Count > 0);
        }
    }

    /// <summary>Das Übernommene, null = abgebrochen.</summary>
    public ObsImportResult? Import { get; private set; }

    private static ObsConfigReader.Entry? Find(IReadOnlyList<ObsConfigReader.Entry> list, string? current) =>
        list.FirstOrDefault(e => string.Equals(e.Id, current, StringComparison.OrdinalIgnoreCase))
        ?? list.FirstOrDefault(e => string.Equals(e.Name, current, StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => Show(IsLoaded);

    private void Show(bool ready)
    {
        if (!ready || ProfileCombo.SelectedItem is not ObsConfigReader.Entry profile || ScenesCombo.SelectedItem is not ObsConfigReader.Entry scenes)
        {
            return;
        }

        try
        {
            _read = ObsImport.Read(_root, profile.Id, scenes.Id, _nvidia);
        }
        catch (Exception ex)
        {
            Log.Error("OBS lesen", ex);
            _read = null;
        }

        TakeButton.IsEnabled = _read is not null;
        ErrorText.Text = L.T("Das Profil ließ sich nicht lesen. Starte OBS einmal und mach es wieder zu, dann nochmal versuchen.");
        ErrorText.Visibility = _read is null ? Visibility.Visible : Visibility.Collapsed;
        TakenGrid.Children.Clear();
        TakenGrid.RowDefinitions.Clear();
        NotesList.Children.Clear();
        if (_read is null)
        {
            NotesPanel.Visibility = Visibility.Collapsed;
            return;
        }

        FillNames(_read);
        foreach (var (label, value) in RecordingSummary.Of(_read, ObsInstall.Monitors().Select(m => (m.Id, m.Name)).ToList()))
        {
            var row = TakenGrid.RowDefinitions.Count;
            TakenGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell("✓", 0, row, "SiteSignalBrush");
            Cell(label, 1, row, "SiteMutedBrush");
            Cell(value, 2, row, "SiteBoneBrush");
        }

        var notes = _read.Notes.ToList();
        if (ObsInstall.IsRunning() && OwnRecorder.Config?.PauseWhenObsRuns != false)
        {
            notes.Add(L.T("OBS läuft gerade. Clippy nimmt erst auf, wenn du OBS zumachst."));
        }

        NotesPanel.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var note in notes)
        {
            var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var mark = new TextBlock { Text = "!", Width = 22, FontWeight = FontWeights.Bold };
            mark.SetResourceReference(ForegroundProperty, "SiteDangerBrush");
            line.Children.Add(mark);
            line.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap });
            NotesList.Children.Add(line);
        }
    }

    /// <summary>Hat eine Spur in OBS keinen Namen, aber in Clippy, gilt der aus Clippy.</summary>
    private static void FillNames(ObsImportResult import)
    {
        foreach (var index in import.UnnamedTracks)
        {
            if (App.Settings.TrackNames.TryGetValue(index, out var name) && name.Length > 0)
            {
                import.Config.Audio.Tracks[index].Name = name;
            }
        }
    }

    private void Cell(string text, int column, int row, string brush)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 12, 3) };
        block.SetResourceReference(ForegroundProperty, brush);
        Grid.SetColumn(block, column);
        Grid.SetRow(block, row);
        TakenGrid.Children.Add(block);
    }

    private void Take_Click(object sender, RoutedEventArgs e)
    {
        Import = _read;
        DialogResult = true;
    }
}
