using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Effects;
using ClipManager.Editor;
using UiButton = Wpf.Ui.Controls.Button;
using UiAppearance = Wpf.Ui.Controls.ControlAppearance;

namespace ClipManager.Theme;

internal enum DialogAnswer
{
    /// <summary>Abgebrochen oder geschlossen.</summary>
    None,
    Primary,
    Secondary,
}

/// <summary>
/// Fenster für Meldungen, Nachfragen und kleine Einstellungen. Enter = Hauptknopf, Esc = abbrechen.
/// Bewusst ganz ohne Windows-Rahmen und nicht das MessageBox-Fenster von WPF-UI: Dort rechnet Windows seinen unsichtbaren
/// Rahmen in die Größe ein, und rechts und unten blieb ein leerer Streifen (eyt, 26.12.2026).
/// </summary>
internal sealed class SiteDialog : Window
{
    /// <summary>Platz rund um die Karte für den Schatten.</summary>
    private const double ShadowSpace = 24;

    private DialogAnswer _answer = DialogAnswer.None;

    /// <param name="primary">Text des Hauptknopfs, null = keiner.</param>
    /// <param name="secondary">Text des zweiten Knopfs, null = keiner.</param>
    /// <param name="close">Text des Knopfs zum Schließen.</param>
    public SiteDialog(string title, UIElement content, string? primary, string close, string? secondary = null, bool secondaryEnabled = true)
    {
        Title = title;
        FontFamily = SiteTheme.Font;
        FontSize = 14;
        Foreground = EditorColors.Brush(EditorColors.Bone);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = null;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        // Lange Meldungen (z.B. von FFmpeg) dürfen die Knöpfe nicht aus dem Bildschirm schieben
        MaxHeight = SystemParameters.WorkArea.Height;

        // Nur ein Fenster, das schon zu sehen ist, darf Besitzer sein (beim Start gibt es noch keins)
        var windows = Application.Current.Windows.OfType<Window>().Where(w => w != this && w.IsVisible).ToList();
        Owner = windows.FirstOrDefault(w => w.IsActive) ?? windows.FirstOrDefault(w => w == Application.Current.MainWindow);
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        // Ohne Besitzer läge die Meldung sonst hinter dem Startbildschirm
        Topmost = Owner is null;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(24, 22, 24, 26),
        };
        if (primary is not null)
        {
            var button = AddButton(buttons, primary, DialogAnswer.Primary);
            button.Appearance = UiAppearance.Primary;
            button.IsDefault = true;
        }

        if (secondary is not null)
        {
            AddButton(buttons, secondary, DialogAnswer.Secondary).IsEnabled = secondaryEnabled;
        }

        var cancel = AddButton(buttons, close, DialogAnswer.None);
        cancel.IsCancel = true;
        cancel.IsDefault = primary is null;

        var scroll = new ScrollViewer
        {
            Content = content,
            Padding = new Thickness(24, 0, 24, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        };
        var bar = new DialogTitleBar { Title = title };

        var body = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(bar);
        body.Children.Add(buttons);
        body.Children.Add(scroll);

        // Schatten liegt auf einer eigenen Fläche dahinter, sonst würde die Schrift unscharf
        var shadow = Card();
        shadow.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.6 };
        var card = Card();
        card.Child = body;

        var root = new Grid { Margin = new Thickness(ShadowSpace), MinWidth = 360, MaxWidth = 620 };
        root.Children.Add(shadow);
        root.Children.Add(card);
        Content = root;
    }

    /// <summary>Zeigt das Fenster und wartet auf die Antwort.</summary>
    public DialogAnswer Ask()
    {
        ShowDialog();
        return _answer;
    }

    private static Border Card()
    {
        var card = new Border { BorderThickness = new Thickness(1), CornerRadius = Theme.SiteTheme.Corner(8) };
        card.SetResourceReference(Border.BackgroundProperty, "SiteInkBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "SiteSideBrush");
        return card;
    }

    private UiButton AddButton(Panel panel, string text, DialogAnswer answer)
    {
        var button = new UiButton { Content = text, Margin = new Thickness(panel.Children.Count == 0 ? 0 : 10, 0, 0, 0) };
        button.Click += (_, _) =>
        {
            _answer = answer;
            Close();
        };
        panel.Children.Add(button);
        return button;
    }
}
