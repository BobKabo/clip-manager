using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ClipManager.Views;

// Kleines Geheimnis: Logo oben links 5 Sekunden gedrückt halten,
// dann rutscht ein Bild von oben rein. Pfeil-Knopf schiebt es wieder weg.
public partial class LibraryView
{
    private DispatcherTimer? _secretTimer;
    private System.Windows.Media.MediaPlayer? _secretSong;

    private void Logo_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not UIElement logo) return;
        logo.CaptureMouse();
        _secretTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _secretTimer.Tick -= SecretTimer_Tick;
        _secretTimer.Tick += SecretTimer_Tick;
        _secretTimer.Stop();
        _secretTimer.Start();
        e.Handled = true;
    }

    private void Logo_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _secretTimer?.Stop();
        (sender as UIElement)?.ReleaseMouseCapture();
    }

    private void Logo_LostMouseCapture(object sender, MouseEventArgs e) => _secretTimer?.Stop();

    private void SecretTimer_Tick(object? sender, EventArgs e)
    {
        _secretTimer?.Stop();
        Mouse.Capture(null);
        ShowSecret();
    }

    private void ShowSecret()
    {
        SecretLayer.Visibility = Visibility.Visible;
        PlaySecretSong();
        SecretLayer.UpdateLayout();
        // Von ganz oben (außerhalb des Fensters) mit kleinem Nachfedern rein
        var from = -(SecretCard.ActualHeight + SecretCard.TranslatePoint(new Point(), SecretLayer).Y + 20);
        var anim = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 },
        };
        SecretShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, anim);
    }

    private void SecretAway_Click(object sender, RoutedEventArgs e)
    {
        StopSecretSong();
        var to = -(SecretCard.ActualHeight + SecretCard.TranslatePoint(new Point(), SecretLayer).Y - SecretShift.Y + 20);
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(400))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseIn, Amplitude = 0.3 },
        };
        anim.Completed += (_, _) =>
        {
            SecretLayer.Visibility = Visibility.Collapsed;
            SecretShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            SecretShift.Y = 0;
        };
        SecretShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, anim);
    }

    // Song läuft in Schleife, solange das Bild da ist
    private void PlaySecretSong()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "snitch.mp3");
            if (!File.Exists(path)) return;
            if (_secretSong == null)
            {
                _secretSong = new System.Windows.Media.MediaPlayer { Volume = 0.5 };
                _secretSong.MediaEnded += (_, _) =>
                {
                    _secretSong.Position = TimeSpan.Zero;
                    _secretSong.Play();
                };
                _secretSong.Open(new Uri(path));
            }
            _secretSong.Position = TimeSpan.Zero;
            _secretSong.Play();
        }
        catch
        {
            // Ohne Ton ist es auch lustig
        }
    }

    private void StopSecretSong() => _secretSong?.Stop();
}
