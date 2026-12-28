using System.Diagnostics;
using System.IO;
using System.Windows;
using ClipManager.Core;
using ClipManager.Core.Discord;
using ClipManager.Core.Links;

namespace ClipManager.Editor;

/// <summary>Fertigen Clip ohne Konto zu Catbox hochladen und den Link kopieren, für Chats, in die nur Links passen.</summary>
public partial class ExportWindow
{
    private static readonly Lazy<CatboxClient> Catbox = new(() => new CatboxClient(DiscordSender.CreateClient()));

    private readonly bool _link;

    // Extra Fassung zum Hochladen, wenn der fertige Clip dafür zu groß war
    private string? _linkPath;
    private Uri? _linkUri;

    private void FillLinkDurations()
    {
        LinkDurationCombo.ItemsSource = LinkDuration.Choices.Select(LinkDuration.Label).ToList();
        LinkDurationCombo.SelectedIndex = LinkDuration.Choices.ToList().IndexOf(LinkDuration.Normalize(App.Settings.LinkHours));
        LinkDurationCombo.SelectionChanged += (_, _) =>
        {
            App.Settings.LinkHours = LinkDuration.Choices[LinkDurationCombo.SelectedIndex];
            DiscordChannels.Save();
        };
    }

    private async void GetLink_Click(object sender, RoutedEventArgs e) => await GetLinkAsync();

    private async Task GetLinkAsync()
    {
        LinkErrorText.Visibility = Visibility.Collapsed;
        if (!await ConfirmFirstLinkAsync())
        {
            return;
        }

        var path = new[] { _outputPath, _linkPath }.FirstOrDefault(p =>
            p != null && File.Exists(p) && new FileInfo(p).Length <= CatboxClient.LimitMb * 1024L * 1024);
        if (path == null)
        {
            (var fits, path) = await ExportExtraAsync(CatboxClient.LimitMb);
            if (path == null || _closing)
            {
                return;
            }

            if (!fits)
            {
                ShowLinkError(L.T("Der Clip ist zum Hochladen zu lang (höchstens 200 MB). Kürzer schneiden hilft."));
                return;
            }

            _linkPath = path;
        }

        await UploadForLinkAsync(path);
    }

    /// <summary>Beim ersten Mal sagen, wohin der Clip geht: Zurückholen lässt er sich nicht.</summary>
    private static async Task<bool> ConfirmFirstLinkAsync()
    {
        // „Bleibt online“ lässt sich gar nicht zurücknehmen, deshalb dafür einmal extra fragen.
        var forever = LinkDuration.Normalize(App.Settings.LinkHours) == LinkDuration.Forever;
        if (forever ? App.Settings.LinkForeverExplained : App.Settings.LinkExplained)
        {
            return true;
        }

        if (!await Dialogs.ConfirmAsync(
                L.T("Clip ins Internet hochladen?"),
                L.T("Clippy lädt den Clip zu catbox.moe hoch, ohne Konto. Jeder mit dem Link kann ihn sehen, sofort zurückholen geht nicht.")
                + " " + LinkDuration.Explain(LinkDuration.Normalize(App.Settings.LinkHours)),
                L.T("Hochladen")))
        {
            return false;
        }

        App.Settings.LinkExplained = true;
        App.Settings.LinkForeverExplained |= forever;
        DiscordChannels.Save();
        return true;
    }

    private async Task UploadForLinkAsync(string path)
    {
        StopPreview();
        SetupPanel.Visibility = DonePanel.Visibility = SentPanel.Visibility = LinkPanel.Visibility = Visibility.Collapsed;
        SendErrorText.Visibility = LinkErrorText.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressBarControl.Value = 0;
        ProgressText.Text = L.T("Lade hoch …");
        using var cts = new CancellationTokenSource();
        _cts = cts;
        var uploaded = false;
        var progress = new Progress<double>(f =>
        {
            uploaded = f >= 0.99;
            ProgressBarControl.Value = f;
            ProgressText.Text = f < 0.99 ? L.T("Lade hoch …") : L.T("Warte auf den Link …");
        });
        try
        {
            var hours = LinkDuration.Normalize(App.Settings.LinkHours);
            _linkUri = await Catbox.Value.UploadAsync(path, hours, progress, cts.Token);
            ProgressPanel.Visibility = Visibility.Collapsed;
            LinkBox.Text = _linkUri.AbsoluteUri;
            LinkStatus.Text = L.T("Jeder mit dem Link kann den Clip sehen.") + " " + LinkDuration.Explain(hours);
            LinkPanel.Visibility = Visibility.Visible; // allein, zusammen mit „Fertig!“ wäre das Fenster zu hoch
            await CopyLinkAsync();
        }
        catch (OperationCanceledException)
        {
            ShowLinkError(uploaded
                ? L.T("Abgebrochen. Der Clip kann schon hochgeladen sein, aber den Link kennt niemand.")
                : L.T("Abgebrochen."));
        }
        catch (LinkUploadException ex)
        {
            ShowLinkError(ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error("Hochladen fehlgeschlagen", ex);
            ShowLinkError(L.T("Das Hochladen hat nicht geklappt."));
        }
        finally
        {
            _cts = null;
        }
    }

    private async Task CopyLinkAsync()
    {
        if (_linkUri is { } link)
        {
            LinkTitle.Text = await ClipboardFiles.SetTextAsync(link.AbsoluteUri)
                ? L.T("✓ Link kopiert, einfach mit Strg+V einfügen")
                : L.T("Hochgeladen. Die Zwischenablage ist gerade belegt, drück auf „Link kopieren“.");
        }
    }

    private void ShowLinkError(string text)
    {
        ProgressPanel.Visibility = SetupPanel.Visibility = Visibility.Collapsed;
        ShowDone();
        ShowSentAgain();
        LinkErrorText.Text = text;
        LinkErrorText.Visibility = Visibility.Visible;
    }

    private async void LinkCopy_Click(object sender, RoutedEventArgs e) => await CopyLinkAsync();

    private void LinkOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_linkUri is not { } link)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Browser ließ sich nicht öffnen", ex);
        }
    }

    private void LinkMore_Click(object sender, RoutedEventArgs e)
    {
        LinkPanel.Visibility = Visibility.Collapsed;
        ShowDone();
        ShowSentAgain();
    }

    /// <summary>Wurde der Clip vorher an Discord gesendet, bleiben „In Discord öffnen“ und „Wieder löschen“ erreichbar.</summary>
    private void ShowSentAgain()
    {
        if (_sent != null)
        {
            SentMoreButton.Visibility = Visibility.Collapsed; // „Fertig!“ steht schon darunter
            SentPanel.Visibility = Visibility.Visible;
        }
    }
}
