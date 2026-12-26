using System.IO;
using System.Windows;
using ClipManager.Core;
using ClipManager.Core.Streamable;

namespace ClipManager.Editor;

/// <summary>Fertigen Clip zu Streamable hochladen und den Link kopieren, für Chats, in die nur Links passen.</summary>
public partial class ExportWindow
{
    private readonly bool _link;

    // Läuft, bis das Fenster zugeht: fragt nach, ob Streamable den Clip fertig umgerechnet hat
    private readonly CancellationTokenSource _linkCts = new();

    // Extra Fassung für Streamable, wenn der fertige Clip dafür zu groß war
    private string? _linkPath;
    private Uri? _linkUri;

    private async void GetLink_Click(object sender, RoutedEventArgs e) => await GetLinkAsync();

    private async Task GetLinkAsync()
    {
        LinkErrorText.Visibility = Visibility.Collapsed;
        if ((StreamableAccount.Login ?? StreamableAccount.SignIn(this)) is not { } login)
        {
            return;
        }

        if (_outputDuration > StreamableClient.FreeMaxLength
            && !await Dialogs.ConfirmAsync(
                "Länger als 10 Minuten",
                "Mit einem Gratis-Konto nimmt Streamable höchstens 10 Minuten. Nur mit einem bezahlten Konto geht es trotzdem.",
                "Trotzdem hochladen"))
        {
            return;
        }

        var path = new[] { _outputPath, _linkPath }.FirstOrDefault(p =>
            p != null && File.Exists(p) && new FileInfo(p).Length <= StreamableClient.FreeLimitMb * 1024L * 1024);
        if (path == null)
        {
            (var fits, path) = await ExportExtraAsync(StreamableClient.FreeLimitMb);
            if (path == null || _closing)
            {
                return;
            }

            if (!fits)
            {
                ShowLinkError("Der Clip ist zu lang für Streamable (gratis höchstens 250 MB). Kürzer schneiden hilft.");
                return;
            }

            _linkPath = path;
        }

        await UploadForLinkAsync(login, path);
    }

    private async Task UploadForLinkAsync(StreamableLogin login, string path)
    {
        StopPreview();
        SetupPanel.Visibility = DonePanel.Visibility = SentPanel.Visibility = LinkPanel.Visibility = Visibility.Collapsed;
        SendErrorText.Visibility = LinkErrorText.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressBarControl.Value = 0;
        ProgressText.Text = "Lade hoch zu Streamable …";
        using var cts = new CancellationTokenSource();
        _cts = cts;
        var uploaded = false;
        var badLogin = false;
        var progress = new Progress<double>(f =>
        {
            uploaded = f >= 0.99;
            ProgressBarControl.Value = f;
            ProgressText.Text = f < 0.99 ? "Lade hoch zu Streamable …" : "Warte auf den Link …";
        });
        try
        {
            var link = await StreamableAccount.Client.UploadAsync(login, path, Path.GetFileNameWithoutExtension(_clip.Path), progress, cts.Token);
            await ShowLinkAsync(link);
        }
        catch (OperationCanceledException)
        {
            ShowLinkError(uploaded
                ? "Abgebrochen, aber der Clip war schon hochgeladen. Löschen kannst du ihn auf streamable.com."
                : "Abgebrochen.");
        }
        catch (StreamableException ex)
        {
            badLogin = ex.BadLogin;
            ShowLinkError(ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error("Hochladen zu Streamable fehlgeschlagen", ex);
            ShowLinkError("Das Hochladen hat nicht geklappt.");
        }
        finally
        {
            _cts = null;
        }

        // Passwort inzwischen geändert: gleich neu fragen und weitermachen
        if (badLogin && !_closing && StreamableAccount.SignIn(this) is { } corrected)
        {
            await UploadForLinkAsync(corrected, path);
        }
    }

    private async Task ShowLinkAsync(Uri link)
    {
        _linkUri = link;
        ProgressPanel.Visibility = Visibility.Collapsed;
        LinkBox.Text = link.AbsoluteUri;
        LinkStatus.Text = "Streamable rechnet den Clip noch um. Den Link kannst du schon verschicken.";
        LinkPanel.Visibility = Visibility.Visible; // allein, zusammen mit „Fertig!“ wäre das Fenster zu hoch

        _ = WatchLinkAsync(link);
        await CopyLinkAsync();
    }

    private async Task WatchLinkAsync(Uri link)
    {
        try
        {
            var state = await StreamableAccount.Client.WaitAsync(link, _linkCts.Token);
            if (_linkUri != link)
            {
                return; // inzwischen nochmal hochgeladen
            }

            LinkStatus.Text = state switch
            {
                StreamableState.Ready => "Der Clip ist fertig und läuft. Jeder mit dem Link kann ihn sehen. Gratis löscht Streamable ihn nach 90 Tagen.",
                StreamableState.Failed => "Streamable konnte den Clip nicht umrechnen, der Link geht nicht. Versuch es nochmal.",
                _ => "Streamable braucht ungewöhnlich lange. Schau im Browser nach, ob der Clip läuft.",
            };
            if (state == StreamableState.Failed)
            {
                LinkTitle.Text = "Hat nicht geklappt";
            }
        }
        catch (OperationCanceledException)
        {
            // Fenster zu
        }
        catch (Exception ex)
        {
            Log.Error("Stand bei Streamable nicht abzufragen", ex);
        }
    }

    private async Task CopyLinkAsync()
    {
        if (_linkUri is { } link)
        {
            LinkTitle.Text = await ClipboardFiles.SetTextAsync(link.AbsoluteUri)
                ? "✓ Link kopiert, einfach mit Strg+V einfügen"
                : "Hochgeladen. Die Zwischenablage ist gerade belegt, drück auf „Link kopieren“.";
        }
    }

    private void ShowLinkError(string text)
    {
        ProgressPanel.Visibility = SetupPanel.Visibility = Visibility.Collapsed;
        ShowDone();
        LinkErrorText.Text = text;
        LinkErrorText.Visibility = Visibility.Visible;
    }

    private async void LinkCopy_Click(object sender, RoutedEventArgs e) => await CopyLinkAsync();

    private void LinkOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_linkUri is { } link)
        {
            StreamableAccount.Open(link);
        }
    }

    private void LinkMore_Click(object sender, RoutedEventArgs e)
    {
        LinkPanel.Visibility = Visibility.Collapsed;
        ShowDone();
    }
}
