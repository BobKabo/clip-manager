using System.Windows;
using System.Windows.Controls;
using ClipManager.Core;
using ClipManager.Core.Discord;
using ClipManager.Core.Editing;
using ClipManager.Core.Links;
using ClipManager.Core.Media;
using ClipManager.Editor;

namespace ClipManager.Views;

/// <summary>Rechtsklick auf einen Clip → „In Discord senden“, ohne ihn erst im Editor zu öffnen.</summary>
public partial class LibraryView
{
    private void MenuDiscord_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender) || sender is not MenuItem parent || TileOf(sender) is not { } tile)
        {
            return;
        }

        parent.Items.Clear();
        foreach (var channel in DiscordChannels.All)
        {
            var item = new MenuItem
            {
                // Als TextBlock, sonst verschluckt das Menü Unterstriche im Namen
                Header = new TextBlock { Text = channel.Server.Length > 0 ? $"{channel.Label} ({channel.Server})" : channel.Label },
            };
            item.Click += async (_, _) => await SendToDiscordAsync(tile, channel);
            parent.Items.Add(item);
        }

        if (parent.Items.Count > 0)
        {
            parent.Items.Add(new Separator());
        }

        var add = new MenuItem { Header = L.T("Channel hinzufügen …"), Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.Add24 } };
        add.Click += async (_, _) =>
        {
            if (DiscordChannels.Add(Window.GetWindow(this)) is { } added)
            {
                DiscordChannels.Remember(added);
                await SendToDiscordAsync(tile, null);
            }
        };
        parent.Items.Add(add);
    }

    /// <summary>Clip mit seinen gespeicherten Schnitten senden. Ohne Channel öffnet sich nur das Fenster zum Auswählen.</summary>
    private Task SendToDiscordAsync(ClipTileViewModel tile, DiscordChannel? channel) => SendAsync(tile, channel, link: false);

    /// <summary>Untermenü: Klick auf die Dauer lädt gleich hoch.</summary>
    private void MenuLink_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender) || sender is not MenuItem parent || TileOf(sender) is not { } tile)
        {
            return;
        }

        parent.Items.Clear();
        foreach (var hours in LinkDuration.Choices)
        {
            var item = new MenuItem { Header = LinkDuration.Label(hours) };
            item.Click += async (_, _) =>
            {
                App.Settings.LinkHours = hours;
                DiscordChannels.Save();
                await SendAsync(tile, null, link: true);
            };
            parent.Items.Add(item);
        }
    }

    /// <param name="link">Statt an Discord hochladen und den Link kopieren.</param>
    private async Task SendAsync(ClipTileViewModel tile, DiscordChannel? channel, bool link)
    {
        try
        {
            var clip = tile.Clip;
            var info = tile.Info;
            if (info == null && App.LocateFfmpeg()?.Ffprobe is { } ffprobe)
            {
                info = await new MediaInfoReader(App.ProcessRunner).ReadAsync(ffprobe, clip.Path);
            }

            if (info == null || info.Duration <= TimeSpan.Zero)
            {
                await Dialogs.ErrorAsync(L.T("Die Länge des Clips konnte nicht ermittelt werden."));
                return;
            }

            var timeline = new EditTimeline(info.Duration);
            timeline.InitTracks(info.AudioTracks.Count, App.Settings.EnabledTracksFor(info.AudioTracks));
            if (App.Db.GetEdit(clip.Path) is { } saved)
            {
                timeline.Load(saved);
            }

            StopPreviews();
            new ExportWindow(clip, info, timeline, saveMode: false, editor: null, discord: !link, sendTo: channel, link: link) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        catch (Exception ex)
        {
            Log.Error($"\"{tile.Clip.Path}\" konnte nicht gesendet werden", ex);
            await Dialogs.ErrorAsync(L.F($"Der Clip konnte nicht gesendet werden: {ex.Message}"));
        }
    }
}
