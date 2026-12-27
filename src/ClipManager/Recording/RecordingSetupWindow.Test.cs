using System.IO;
using System.Windows;
using ClipManager.Core;
using ClipManager.Core.Library;
using ClipManager.Core.Media;
using ClipManager.Core.Recording;

namespace ClipManager.Recording;

// Letzter Schritt: zeigen, dass die Aufnahme läuft, und einen Test-Clip machen
public partial class RecordingSetupWindow
{
    private const int TestSeconds = 6;

    /// <summary>Leiser als etwa −50 dB hört man nichts mehr.</summary>
    private const float Audible = 0.003f;

    private RecorderLink? _link;
    private CancellationTokenSource? _testing;
    private bool _closeAfterTest;
    private DateTime _startedAt;
    private string? _testClip;

    private void StartTest()
    {
        DoneTitle.Text = "Clippy nimmt jetzt auf";
        DoneHint.Text = (OwnRecorder.Config!.Hotkeys.Clip is { Key.Length: > 0 } key ? $"Drück im Spiel {key.Text}, dann hast du einen Clip. " : "")
            + "Dieses Fenster und Clippy selbst brauchst du dafür nicht offen zu lassen." + (Hint is null ? "" : "\n" + Hint);
        SummaryBox.Visibility = Visibility.Collapsed;
        TestPanel.Visibility = Visibility.Visible;
        TestText.Text = "Dauert ein paar Sekunden und nimmt dabei kurz deinen Desktop auf. Red währenddessen, dann siehst du gleich, ob dein Mikro drauf ist.";
        if (OwnRecorder.Link is null)
        {
            _link = new RecorderLink();
            OwnRecorder.Link = _link;
            _link.Start();
        }

        _startedAt = DateTime.UtcNow;
        _stateTimer.Start();
        ShowState();
    }

    private void ShowState()
    {
        var status = OwnRecorder.Status();
        var late = DateTime.UtcNow - _startedAt > TimeSpan.FromSeconds(25);
        (StateDot.Fill, StateText.Text) = status.State switch
        {
            "capturing" or "ending" => (Green, status.Headline),
            "idle" when !status.NoPicture => (Green, "Bereit. Sobald du ein Spiel startest, geht es von selbst los."),
            "obs" => (Yellow, "OBS läuft gerade. Solange überlässt Clippy ihm das Spiel. Mach OBS zu, dann geht es hier los."),
            "paused" => (Yellow, "Pausiert. Weiter geht es mit einem Rechtsklick auf das Symbol neben der Uhr."),
            "failed" => (Red, status.Error.Length > 0 ? status.Error : "Die Aufnahme geht gerade nicht. Clippy versucht es gleich nochmal."),
            "closed" when late => (Red, "Die Aufnahme startet nicht. Vielleicht hat ein Virenscanner sie gestoppt. Mehr dazu steht unter Einstellungen → Aufnahme."),
            _ => (Yellow, "Aufnahme startet …"),
        };
        TestButton.IsEnabled = _testing is null && status.State is "capturing" or "ending" or "idle" && OwnRecorder.Link is { IsConnected: true };
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_testing is not null || OwnRecorder.Config is not { } config)
        {
            return;
        }

        _testing = new CancellationTokenSource();
        var stop = _testing.Token;
        var video = config.Video;
        var (picture, onlyWithGame) = (video.Source, config.OnlyWithGame);
        ResultPanel.Visibility = Visibility.Collapsed;
        TestButton.IsEnabled = false;
        try
        {
            if (OwnRecorder.Status().State != "capturing")
            {
                // Ohne Spiel gäbe es nichts aufzunehmen, deshalb nur für den Test den Desktop
                (video.Source, config.OnlyWithGame) = (picture == RecordingPicture.Game ? RecordingPicture.GameOrMonitor : picture, false);
                await SendConfigAsync();
            }

            await WaitAsync(60, status =>
            {
                if (status.State != "capturing" || status.Since is not { } since)
                {
                    TestText.Text = "Gleich geht es los …";
                    return false;
                }

                var left = TestSeconds - (int)(DateTimeOffset.UtcNow - since).TotalSeconds;
                TestText.Text = left > 0 ? $"Aufnahme läuft, sag mal was … {left}" : "Clip wird gespeichert …";
                return left <= 0 && status.CanSave;
            }, stop);

            var before = OwnRecorder.Status();
            if (OwnRecorder.Link is not { } link || !await link.SendAsync("clip"))
            {
                throw new IOException("Die Verbindung zur Aufnahme ist weg.");
            }

            var saved = await WaitAsync(30, s => !s.Saving && (s.LastClip, s.LastClipAt, s.LastClipError) != (before.LastClip, before.LastClipAt, before.LastClipError), stop);
            if (saved.LastClipError.Length > 0)
            {
                throw new IOException(saved.LastClipError);
            }

            TestText.Text = "Clip wird geprüft …";
            await ShowResultAsync(saved.LastClip, stop);
        }
        catch (OperationCanceledException)
        {
            TestText.Text = "Abgebrochen.";
        }
        catch (Exception ex)
        {
            Log.Error("Test-Clip", ex);
            TestText.Text = "Der Test-Clip hat nicht geklappt: " + ex.Message;
        }
        finally
        {
            if ((video.Source, config.OnlyWithGame) != (picture, onlyWithGame))
            {
                (video.Source, config.OnlyWithGame) = (picture, onlyWithGame);
                await SendConfigAsync();
            }

            _testing.Dispose();
            _testing = null;
            ShowState();
            if (_closeAfterTest)
            {
                Close();
            }
        }
    }

    /// <summary>Speichern und warten, bis der Bescheid an die Aufnahme wirklich raus ist: Danach kann das Fenster zugehen.</summary>
    private static async Task SendConfigAsync()
    {
        OwnRecorder.Save();
        OwnRecorder.Flush();
        if (OwnRecorder.Link is { } link)
        {
            await link.SendAsync("state");
        }
    }

    private static async Task<RecordingStatus> WaitAsync(int seconds, Func<RecordingStatus, bool> ready, CancellationToken stop)
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; await Task.Delay(200, stop))
        {
            var status = OwnRecorder.Status();
            if (ready(status))
            {
                return status;
            }

            if (status.State == "failed")
            {
                throw new IOException(status.Error.Length > 0 ? status.Error : "Die Aufnahme geht gerade nicht.");
            }
        }

        throw new TimeoutException("Die Aufnahme hat nicht rechtzeitig geantwortet.");
    }

    /// <summary>Was ist wirklich im Clip? Bild, Größe und ob auf jeder Spur etwas zu hören ist.</summary>
    private async Task ShowResultAsync(string path, CancellationToken stop)
    {
        var file = new FileInfo(path);
        _testClip = path;
        ResultTracks.Children.Clear();
        ResultPanel.Visibility = Visibility.Visible;
        TestText.Text = $"Klappt, der Clip ist da ({Math.Max(1, file.Length / 1_000_000)} MB).";
        if (App.LocateFfmpeg() is not { Ffprobe: { } ffprobe } ffmpeg || await new MediaInfoReader(App.ProcessRunner).ReadAsync(ffprobe, path, stop) is not { } info)
        {
            return;
        }

        var clip = new ClipFile(path, file.DirectoryName!, file.Length, file.LastWriteTimeUtc);
        var waves = await App.AudioTracks.GetOrCreateAsync(ffmpeg.Ffmpeg, clip, info.AudioTracks.Count, stop);
        if (waves is null)
        {
            return;
        }

        var loud = await Task.Run(() => waves.Select(w => Waveform.ReadPeaks(w, 1).Max() > Audible).ToList(), stop);
        var config = OwnRecorder.Config!;
        foreach (var (index, heard) in loud.Index())
        {
            var name = index < config.Audio.Tracks.Count ? config.Audio.Tracks[index].Name : $"Spur {index + 1}";
            ResultTracks.Children.Add(TrackChip.Create(index, name, heard ? "✓ Ton da" : "still"));
        }

        var microphone = config.Sources.FirstOrDefault(s => s.ObsId == RecordingSourceKind.Microphone);
        var own = microphone is null ? [] : Enumerable.Range(1, Math.Max(0, loud.Count - 1)).Where(microphone.IsOn).ToList();
        TestText.Text += own.Count > 0 && !own.Any(t => loud[t])
            ? " Auf deinem Mikro war aber nichts zu hören. Hast du geredet? Sonst schau unter Einstellungen → Aufnahme nach."
            : " „Still“ heißt nur, dass dort gerade nichts lief.";
    }

    private void ShowClip_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_testClip))
        {
            ShellFiles.OpenWithDefaultApp(_testClip);
        }
    }

    private async void DeleteClip_Click(object sender, RoutedEventArgs e)
    {
        if (_testClip is not { } path)
        {
            return;
        }

        try
        {
            await ShellFiles.MoveToRecycleBinWithRetryAsync(path);
            ResultPanel.Visibility = Visibility.Collapsed;
            TestText.Text = "Der Test-Clip liegt im Papierkorb.";
        }
        catch (Exception ex)
        {
            Log.Error("Test-Clip löschen", ex);
            TestText.Text = "Der Test-Clip ließ sich nicht löschen: " + ex.Message;
        }
    }
}
