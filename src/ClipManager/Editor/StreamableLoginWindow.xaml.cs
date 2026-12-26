using System.Windows;
using System.Windows.Controls;
using ClipManager.Core.Settings;
using ClipManager.Core.Streamable;
using Wpf.Ui.Controls;

namespace ClipManager.Editor;

/// <summary>E-Mail und Passwort für Streamable eingeben. Gemerkt wird erst, wenn Streamable sie angenommen hat.</summary>
public partial class StreamableLoginWindow : FluentWindow
{
    private readonly CancellationTokenSource _cts = new();
    private bool _checking;

    public StreamableLoginWindow()
    {
        InitializeComponent();
        UserBox.Text = StreamableAccount.Login?.User ?? string.Empty;
        Loaded += (_, _) => (UserBox.Text.Length > 0 ? (UIElement)SecretBox : UserBox).Focus();
        Closed += (_, _) => _cts.Cancel();
    }

    private void Website_Click(object sender, RoutedEventArgs e) => StreamableAccount.Open(new Uri("https://streamable.com/signup"));

    private void UserBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateSave();

    private void SecretBox_PasswordChanged(object sender, RoutedEventArgs e) => UpdateSave();

    private void UpdateSave() =>
        SaveButton.IsEnabled = !_checking && UserBox.Text.Trim().Length > 0 && SecretBox.Password.Length > 0;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var login = new StreamableLogin(UserBox.Text.Trim(), SecretBox.Password);
        _checking = true;
        UpdateSave();
        StatusText.Text = "Prüfe die Anmeldung …";
        StatusText.Foreground = Foreground;
        StatusText.Visibility = Visibility.Visible;
        try
        {
            await StreamableAccount.Client.CheckAsync(login, _cts.Token);
            StreamableAccount.Remember(login);
            DialogResult = true;
        }
        catch (StreamableException ex)
        {
            StatusText.Text = ex.Message;
            StatusText.Foreground = EditorColors.Brush(SiteColors.Danger);
        }
        catch (OperationCanceledException)
        {
            // Fenster zu
        }
        finally
        {
            _checking = false;
            UpdateSave();
        }
    }
}
