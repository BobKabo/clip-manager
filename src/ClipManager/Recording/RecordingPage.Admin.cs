using System.Windows;

namespace ClipManager.Recording;

/// <summary>„Mit Adminrechten aufnehmen“, für Spiele, die selbst als Administrator laufen.</summary>
public partial class RecordingPage
{
    private bool _settingAdmin;

    private void ShowAdmin()
    {
        var on = ToastMini.Load().RecordingAdmin;
        AdminSwitch.IsChecked = on;
        AdminSwitch.IsEnabled = !_settingAdmin && (AdminSetup.IsPossible || on);
        AdminAgainButton.Visibility = on && !_settingAdmin && (!AdminSetup.IsReady || OwnRecorder.Status() is { IsRunning: true, IsAdmin: false }) ? Visibility.Visible : Visibility.Collapsed;
        AdminHint.Text = _settingAdmin ? L.T("Einen Moment …")
            : !AdminSetup.IsPossible && !on ? L.T("Geht auf diesem Windows-Konto nicht: Es hat keine Adminrechte, oder Programme haben sowieso schon alle Rechte.")
            : AdminAgainButton.Visibility == Visibility.Visible ? L.T("Gerade nimmt Clippy ohne Adminrechte auf, meistens weil ein Update die Aufnahme erneuert hat. Bestätige es einmal, dann geht es wieder mit.")
            : L.T("Nur nötig, wenn ein Spiel selbst als Administrator läuft, sonst bleibt sein Bild schwarz. Windows fragt beim Einschalten einmal nach. ")
                + L.T("Solange das an ist, lässt die Aufnahme VST-Plugins an deinen Quellen (z.B. am Mikro) weg, sonst hätten die auch Adminrechte. Limiter und Co. gehen weiter.");
    }

    private void Admin_Click(object sender, RoutedEventArgs e) => _ = SetAdminAsync(AdminSwitch.IsChecked == true, again: false);

    private void AdminAgain_Click(object sender, RoutedEventArgs e) => _ = SetAdminAsync(true, again: true);

    private async Task SetAdminAsync(bool on, bool again)
    {
        if (_settingAdmin)
        {
            return;
        }

        _settingAdmin = true;
        ShowAdmin();
        _pressed = DateTime.UtcNow;
        string? problem;
        try
        {
            OwnRecorder.Flush();
            problem = await AdminSetup.SetAsync(on, again);
        }
        finally
        {
            _settingAdmin = false;
        }

        _pressed = DateTime.UtcNow;
        ShowAdmin();
        if (problem is not null)
        {
            await Dialogs.InfoAsync(L.T("Mit Adminrechten aufnehmen"), problem);
        }
    }
}
