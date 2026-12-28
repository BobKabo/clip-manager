using System.IO;
using System.Windows;
using ClipManager.Core;
using ClipManager.Core.Discord;

namespace ClipManager.Editor;

/// <summary>Fertigen Clip direkt in einen Discord-Channel senden (Fenster „In Discord senden“ und „Direkt senden an“ nach dem Export).</summary>
public partial class ExportWindow
{
    private readonly bool _discord;
    private bool _prepared;
    private bool _closing;

    // Extra verkleinerte Fassung fürs Senden, wenn der fertige Clip für den Channel zu groß war
    private string? _smallerPath;
    private (DiscordChannel Channel, DiscordWebhook Webhook, DiscordMessage Message)? _sent;

    private static string SendLabel(DiscordChannel? channel) =>
        channel == null ? L.T("Erst einen Channel hinzufügen") : L.F($"An {channel.Label} senden");

    private void UpdateSendButton()
    {
        SendButton.IsEnabled = DoneSend.Selected != null;
        SendButton.Content = SendLabel(DoneSend.Selected);
        SendErrorText.Visibility = Visibility.Collapsed;
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (DoneSend.Selected is not { } channel)
        {
            return;
        }

        // Zu groß für diesen Server (z.B. in voller Qualität exportiert): erst passend machen.
        var ready = new[] { _outputPath, _smallerPath }.FirstOrDefault(path =>
            path != null && File.Exists(path) && new FileInfo(path).Length <= channel.ExportLimitMb * 1024L * 1024);
        if (ready != null)
        {
            await SendAsync(channel, DoneSend.Text, ready);
        }
        else
        {
            await ExportAndSendAsync(DoneSend);
        }
    }

    private async Task ExportAndSendAsync(DiscordPanel panel)
    {
        if (panel.Selected is not { } channel)
        {
            return;
        }

        // Gleich übernehmen: Klappt etwas nicht, stehen Channel und Nachricht unter „Fertig!“ noch da.
        var text = panel.Text;
        DoneSend.Text = text;
        DoneSend.Select(channel);

        var (fits, path) = await ExportExtraAsync(channel.ExportLimitMb);
        if (path != null)
        {
            _smallerPath = path;
            if (!fits && !_closing)
            {
                ShowSendError(L.F($"Der Clip ist zu lang für {channel.Label} (max. {channel.ExportLimitMb} MB). Kürzer schneiden hilft."));
            }
        }

        if (fits && !_closing)
        {
            await SendAsync(channel, text, path!);
        }
    }

    /// <summary>
    /// Export mit eigenem Limit fürs Senden. Gab es schon einen fertigen Clip, bleibt der der zum Speichern und Ersetzen,
    /// die neue Fassung ist nur zum Senden da. Pfad null = abgebrochen oder fehlgeschlagen.
    /// </summary>
    private async Task<(bool Fits, string? Path)> ExportExtraAsync(double limitMb)
    {
        var done = (Path: _outputPath, Title: DoneTitle.Text, Text: DoneText.Text, Name: FileNameText.Text);
        var existed = File.Exists(done.Path);
        var fits = await RunExportAsync(limitMb);
        var path = _outputPath;

        // War die fertige Datei verschwunden, bekommt die neue denselben Namen: das ist kein Abbruch.
        if (path == done.Path && (existed || !File.Exists(path)))
        {
            return (false, null);
        }

        if (done.Path != null && path != done.Path)
        {
            (_outputPath, DoneTitle.Text, DoneText.Text, FileNameText.Text) = done;
        }

        return (fits, path);
    }

    private async Task SendAsync(DiscordChannel channel, string text, string path)
    {
        if (DiscordChannels.WebhookOf(channel) is not { } webhook)
        {
            ShowSendError(L.F($"Der Link zu {channel.Label} lässt sich nicht mehr lesen. Rechtsklick auf den Channel, „Bearbeiten“ und den Link neu eintragen."));
            return;
        }

        StopPreview();
        SetupPanel.Visibility = DonePanel.Visibility = SentPanel.Visibility = LinkPanel.Visibility = Visibility.Collapsed;
        SendErrorText.Visibility = LinkErrorText.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressBarControl.Value = 0;
        ProgressText.Text = L.F($"Lade hoch in {channel.Label} …");
        using var cts = new CancellationTokenSource();
        _cts = cts;
        var uploaded = false;
        var progress = new Progress<double>(f =>
        {
            uploaded = f >= 0.99;
            ProgressBarControl.Value = f;
            ProgressText.Text = f < 0.99 ? L.F($"Lade hoch in {channel.Label} …") : L.T("Discord verarbeitet den Clip …");
        });
        try
        {
            var title = Path.GetFileNameWithoutExtension(_clip.Path);
            var post = new DiscordPost(path, text, title, channel.Forum, DiscordChannels.SenderName, DiscordChannels.SenderPicture);
            var result = await DiscordChannels.Sender.SendAsync(webhook, post, progress, cts.Token);
            channel.Forum = result.Forum;
            DiscordChannels.Remember(channel);
            _sent = (channel, webhook, result.Message);
            ShowSent(channel);
        }
        catch (OperationCanceledException)
        {
            ShowSendError(uploaded
                ? L.T("Abgebrochen, aber der Clip war schon hochgeladen. Schau kurz im Channel nach, ob er angekommen ist.")
                : L.T("Abgebrochen."));
        }
        catch (DiscordException ex)
        {
            ShowSendError(ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error("Senden an Discord fehlgeschlagen", ex);
            ShowSendError(L.T("Das Senden hat nicht geklappt."));
        }
        finally
        {
            _cts = null;
        }
    }

    private void ShowSent(DiscordChannel channel)
    {
        ProgressPanel.Visibility = Visibility.Collapsed;
        DoneSend.Text = string.Empty;
        SentTitle.Text = L.F($"✓ Ist in {channel.Label}");
        SentOpenButton.Visibility = _sent?.Message.Link(channel.GuildId) != null ? Visibility.Visible : Visibility.Collapsed;
        SentDeleteButton.Visibility = Visibility.Visible;
        SentDeleteButton.IsEnabled = true;
        SentPanel.Visibility = Visibility.Visible;
        if (_discord)
        {
            SentMoreButton.Visibility = Visibility.Visible;
        }
        else
        {
            ShowDone();
        }
    }

    private void ShowSendError(string text)
    {
        ProgressPanel.Visibility = SetupPanel.Visibility = Visibility.Collapsed;
        ShowDone();
        SendErrorText.Text = text;
        SendErrorText.Visibility = Visibility.Visible;
    }

    private void SentClose_Click(object sender, RoutedEventArgs e) => Close();

    private void SentMore_Click(object sender, RoutedEventArgs e)
    {
        SentMoreButton.Visibility = Visibility.Collapsed;
        ShowDone();
    }

    private void SentOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_sent is { } sent && sent.Message.Link(sent.Channel.GuildId) is { } link)
        {
            DiscordChannels.Open(link);
        }
    }

    private async void SentDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_sent is not { } sent)
        {
            return;
        }

        SentDeleteButton.IsEnabled = false;
        try
        {
            await DiscordChannels.Sender.DeleteAsync(sent.Webhook, sent.Message);
            _sent = null;
            SentTitle.Text = L.F($"Aus {sent.Channel.Label} gelöscht");
            SentDeleteButton.Visibility = SentOpenButton.Visibility = Visibility.Collapsed;
        }
        catch (DiscordException ex)
        {
            SentDeleteButton.IsEnabled = true;
            await Dialogs.ErrorAsync(ex.Message);
        }
    }
}
