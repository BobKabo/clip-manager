using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using ClipManager.Core.Settings;
using UiButton = Wpf.Ui.Controls.Button;
using UiMessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace ClipManager.Editor;

/// <summary>
/// Kleines Fenster zum Einstellen (Tempo, Lautstärke) auf Tinte, mit derselben Titelleiste wie das Export-Fenster.
/// Enter = übernehmen, Esc = abbrechen.
/// </summary>
internal sealed class EditorDialog : FluentWindow
{
    private UiMessageBoxResult _result = UiMessageBoxResult.None;

    public EditorDialog(string title, UIElement content, bool canReset)
    {
        Title = title;
        FontFamily = Theme.SiteTheme.Font;
        Foreground = EditorColors.Brush(EditorColors.Bone);
        ExtendsContentIntoTitleBar = true;
        WindowBackdropType = WindowBackdropType.None;
        WindowCornerPreference = WindowCornerPreference.Round;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        // Feste Breite: mit WidthAndHeight bleibt bei eigenem Fensterrahmen rechts und unten ein schwarzer Rand
        Width = 550;
        SizeToContent = SizeToContent.Height;
        Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;

        var ok = MakeButton("Übernehmen", UiMessageBoxResult.Primary);
        ok.Appearance = ControlAppearance.Primary;
        ok.IsDefault = true;
        var cancel = MakeButton("Abbrechen", UiMessageBoxResult.None);
        cancel.IsCancel = true;
        var reset = MakeButton("Wieder normal", UiMessageBoxResult.Secondary);
        reset.IsEnabled = canReset;
        cancel.Margin = new Thickness(0);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 4) };
        buttons.Children.Add(ok);
        buttons.Children.Add(reset);
        buttons.Children.Add(cancel);

        var body = new StackPanel { Margin = new Thickness(24, 6, 24, 24) };
        body.Children.Add(content);
        body.Children.Add(buttons);

        // Eigene Fläche: WPF-UI setzt den Fenster-Hintergrund selbst auf Grau
        var root = new StackPanel { Background = EditorColors.Brush(SiteColors.Ink) };
        root.Children.Add(new DialogTitleBar { Title = title });
        root.Children.Add(body);
        Content = root;
    }

    /// <summary>Zeigt das Fenster und wartet: Primary = übernehmen, Secondary = wieder normal, sonst abgebrochen.</summary>
    public UiMessageBoxResult Ask()
    {
        ShowDialog();
        return _result;
    }

    private UiButton MakeButton(string text, UiMessageBoxResult result)
    {
        var button = new UiButton { Content = text, Margin = new Thickness(0, 0, 10, 0) };
        button.Click += (_, _) =>
        {
            _result = result;
            Close();
        };
        return button;
    }
}
