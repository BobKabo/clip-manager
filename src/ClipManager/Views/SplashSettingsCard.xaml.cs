using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClipManager.Core;
using ClipManager.Core.Settings;
using ClipManager.Core.Splash;
using ClipManager.Splash;
using ClipManager.Theme;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClipManager.Views;

/// <summary>Einstellungen → Design → Startbildschirm: Auswahl mit Vorschau, Farben je Design (ändern, dazu, weg, sortieren).</summary>
public partial class SplashSettingsCard : UserControl
{
    private readonly SplashStage _preview = new() { Demo = true, Version = AppUpdater.CurrentVersionText, Margin = new Thickness(0, 6, 0, 6) };
    private readonly Dictionary<string, (ToggleButton Tile, SplashStage Picture)> _tiles = new();

    /// <summary>Dieses Design steht in der Vorschau (bei „Zufällig“ das zuletzt angesehene).</summary>
    private SplashDesign _shown = SplashDesigns.Find(null);

    private Button? _pressed;
    private Point _pressedAt;
    private bool _dragging;
    private SplashHost? _onScreen;

    public SplashSettingsCard()
    {
        InitializeComponent();
        PreviewHost.Content = _preview;
        foreach (var design in SplashDesigns.All)
        {
            var picture = new SplashStage { Still = true, Height = 84, Width = 134 };
            _tiles[design.Id] = (AddTile(design.Id, design.Name, design.Hint, picture), picture);
        }

        var dice = SiteTheme.Icon(SymbolRegular.ArrowShuffle24, 34);
        dice.HorizontalAlignment = HorizontalAlignment.Center;
        dice.Height = 60;
        dice.Margin = new Thickness(0, 24, 0, 0);
        AddTile(SplashDesigns.Random, L.T("Zufällig"), L.T("Bei jedem Start ein anderer."), dice);
        foreach (var preset in SplashDesigns.Presets)
        {
            PresetList.Children.Add(PresetButton(preset));
        }

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Refresh();
            }
        };
    }

    /// <summary>Öffnet den Farbkreis: Anker, Startfarbe, bei Änderung, beim Schließen, Entfernen (oder null).</summary>
    public Action<FrameworkElement, string, Action<string>, Action, Action?>? OpenColorWheel { get; set; }

    private static SplashSettings Settings => App.Settings.Splash;

    public void Refresh()
    {
        if (!Settings.IsRandom)
        {
            _shown = SplashDesigns.Find(Settings.Design);
        }

        foreach (var design in SplashDesigns.All)
        {
            _tiles[design.Id].Picture.Show(design.Id, App.SplashColors(design));
        }

        ShowChoice();
        ShowColors();
    }

    private ToggleButton AddTile(string id, string name, string hint, UIElement picture)
    {
        var text = new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        var tile = new ToggleButton
        {
            Tag = id,
            Width = 152,
            Margin = new Thickness(0, 0, 12, 12),
            Cursor = Cursors.Hand,
            ToolTip = hint,
            Template = TileTemplate(),
            Content = new StackPanel { Children = { picture, text } },
        };
        System.Windows.Automation.AutomationProperties.SetName(tile, name);
        tile.Click += (_, _) => Choose(id);
        TileList.Children.Add(tile);
        return tile;
    }

    /// <summary>Eckige Kachel, gewählt = Rand und Schrift im Signal.</summary>
    private static ControlTemplate TileTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border), "Frame");
        border.SetResourceReference(Border.CornerRadiusProperty, "SiteCorner6");
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        border.SetValue(Border.PaddingProperty, new Thickness(7, 6, 7, 8));
        border.SetResourceReference(Border.BackgroundProperty, "SiteWellBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "SiteLineBrush");
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = border };
        var over = new Trigger { Property = IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SiteFaceHoverBrush"), "Frame"));
        var chosen = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        chosen.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("SiteSignalBrush"), "Frame"));
        chosen.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("SiteSignalBrush")));
        template.Triggers.Add(over);
        template.Triggers.Add(chosen);
        return template;
    }

    private void Choose(string id)
    {
        Settings.Design = id;
        App.SaveSettings();
        if (id != SplashDesigns.Random)
        {
            _shown = SplashDesigns.Find(id);
            ShowColors();
            _preview.Restart();
        }

        ShowChoice();
    }

    private void ShowChoice()
    {
        var id = Settings.IsRandom ? SplashDesigns.Random : SplashDesigns.Find(Settings.Design).Id;
        foreach (var tile in TileList.Children.OfType<ToggleButton>())
        {
            tile.IsChecked = (string)tile.Tag == id;
        }

        ColorPanel.Visibility = Settings.IsRandom ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = Settings.IsRandom
            ? L.T("Bei jedem Start kommt ein anderer. Jeder behält seine eigenen Farben: Zum Ändern kurz den gewünschten anklicken, danach wieder „Zufällig“.")
            : _shown.Hint;
    }

    // ---------- Farben ----------
    private void ShowColors()
    {
        var colors = App.SplashColors(_shown);
        ColorTitle.Text = L.F($"Farben von „{_shown.Name}“");
        ColorList.Children.Clear();
        for (var i = 0; i < colors.Count; i++)
        {
            ColorList.Children.Add(Swatch(colors[i], colors.Count));
        }

        if (colors.Count < SplashSettings.MaxColors)
        {
            var add = new Button { Height = 40, Margin = new Thickness(0, 0, 10, 12), Content = L.T("+ Farbe"), Style = (Style)FindResource("ChipButtonAdd"), ToolTip = L.T("Weitere Farbe unten anhängen") };
            add.Click += (_, _) =>
            {
                var current = App.SplashColors(_shown);
                Apply(current.Append(current[^1]));
                ShowColors();
                // Neue Farbe gleich im Farbkreis aussuchen lassen
                Dispatcher.BeginInvoke(() => EditColor(current.Count), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            ColorList.Children.Add(add);
        }

        if (Settings.HasOwnColors(_shown))
        {
            var reset = new Button { Height = 40, Margin = new Thickness(0, 0, 10, 12), Content = L.T("Standardfarben"), Style = (Style)FindResource("ChipButton"), ToolTip = L.T("Eigene Farben für diesen Startbildschirm verwerfen") };
            reset.Click += (_, _) =>
            {
                Settings.ResetColors(_shown);
                App.SaveSettings();
                Paint();
                ShowColors();
            };
            ColorList.Children.Add(reset);
        }

        Paint();
    }

    private Button Swatch(string hex, int count)
    {
        var swatch = new Button
        {
            Tag = hex,
            Width = 40,
            Height = 40,
            Margin = new Thickness(0, 0, 10, 12),
            Cursor = Cursors.Hand,
            ToolTip = L.F($"{hex}\nKlicken: ändern · Ziehen: verschieben"),
            Template = Swatches.Template(SplashPainter.Solid(hex)),
        };
        swatch.Click += (_, _) => EditColor(ColorList.Children.IndexOf(swatch));
        var menu = new ContextMenu();
        void Item(string text, SymbolRegular icon, bool enabled, Action action)
        {
            var item = new MenuItem { Header = text, Icon = new SymbolIcon { Symbol = icon }, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            var index = ColorList.Children.IndexOf(swatch);
            Item(L.T("Nach links"), SymbolRegular.ArrowLeft24, index > 0, () => MoveColor(index, index - 1));
            Item(L.T("Nach rechts"), SymbolRegular.ArrowRight24, index < count - 1, () => MoveColor(index, index + 1));
            Item(L.T("Farbe entfernen"), SymbolRegular.Delete24, count > SplashSettings.MinColors, () => RemoveColor(index));
        };
        // Ein leeres Menü öffnet WPF nicht
        Item(L.T("Farbe entfernen"), SymbolRegular.Delete24, true, () => { });
        swatch.ContextMenu = menu;
        return swatch;
    }

    private Button PresetButton(SplashPreset preset)
    {
        var button = new Button
        {
            Margin = new Thickness(0, 0, 12, 10),
            Cursor = Cursors.Hand,
            Template = Swatches.Named(Blend(preset.Colors), preset.Name, 90, 24),
        };
        button.Click += (_, _) =>
        {
            Apply(preset.Colors);
            ShowColors();
        };
        return button;
    }

    private static Brush Blend(IReadOnlyList<string> colors)
    {
        var stops = new GradientStopCollection(colors.Select((c, i) => new GradientStop(SplashPainter.Rgb(c), colors.Count == 1 ? 0 : (double)i / (colors.Count - 1))));
        return SplashPainter.Frozen(new LinearGradientBrush(stops, new Point(0, 0.5), new Point(1, 0.5)));
    }

    private void Apply(IEnumerable<string> colors, bool save = true)
    {
        Settings.SetColors(_shown, colors.ToList());
        if (save)
        {
            App.SaveSettings();
        }

        Paint();
    }

    /// <summary>Vorschau und Kachel in den aktuellen Farben.</summary>
    private void Paint()
    {
        var colors = App.SplashColors(_shown);
        _preview.Show(_shown.Id, colors);
        _tiles[_shown.Id].Picture.Show(_shown.Id, colors);
    }

    private void EditColor(int index)
    {
        var colors = App.SplashColors(_shown).ToList();
        if (index < 0 || index >= colors.Count || ColorList.Children[index] is not Button swatch)
        {
            return;
        }

        var design = _shown;
        OpenColorWheel?.Invoke(
            swatch,
            colors[index],
            hex =>
            {
                if (design != _shown)
                {
                    return;
                }

                colors[index] = hex;
                swatch.Template = Swatches.Template(SplashPainter.Solid(hex));
                Apply(colors, save: false);
            },
            () =>
            {
                App.SaveSettings();
                ShowColors();
            },
            colors.Count > SplashSettings.MinColors
                ? () =>
                {
                    colors.RemoveAt(index);
                    Settings.SetColors(design, colors);
                }
                : null);
    }

    private void MoveColor(int from, int to)
    {
        Apply(SplashSettings.Move(App.SplashColors(_shown), from, to));
        ShowColors();
    }

    private void RemoveColor(int index)
    {
        var colors = App.SplashColors(_shown).ToList();
        if (index >= 0 && index < colors.Count && colors.Count > SplashSettings.MinColors)
        {
            colors.RemoveAt(index);
            Apply(colors);
            ShowColors();
        }
    }

    // Ziehen: Die Leiste hält die Maus fest, dadurch zählt es nicht als Klick auf die Farbe.
    private void ColorList_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = ColorList.Children.OfType<Button>().FirstOrDefault(b => b.Tag is string && b.IsMouseOver);
        _pressedAt = e.GetPosition(ColorList);
        _dragging = false;
    }

    private void ColorList_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var at = e.GetPosition(ColorList);
        if (!_dragging)
        {
            if ((at - _pressedAt).Length < 6)
            {
                return;
            }

            var pressed = _pressed;
            if (!ColorList.CaptureMouse())
            {
                return;
            }

            _pressed = pressed;
            _dragging = true;
            _pressed.Opacity = 0.65;
            Mouse.OverrideCursor = Cursors.SizeAll;
        }

        // Platz mit der nächsten Mitte
        var swatches = ColorList.Children.OfType<Button>().Where(b => b.Tag is string).ToList();
        var from = swatches.IndexOf(_pressed);
        var to = swatches
            .Select((b, i) => (Index: i, Distance: (b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), ColorList) - at).Length))
            .MinBy(x => x.Distance).Index;
        if (from >= 0 && to != from)
        {
            ColorList.Children.RemoveAt(from);
            ColorList.Children.Insert(to, _pressed);
            ColorList.UpdateLayout();
            Apply(SplashSettings.Move(App.SplashColors(_shown), from, to), save: false);
        }

        e.Handled = true;
    }

    private void ColorList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            e.Handled = true;
            ColorList.ReleaseMouseCapture();
        }

        _pressed = null;
    }

    private void ColorList_LostMouseCapture(object sender, MouseEventArgs e)
    {
        // Kommt auch von den Farbknöpfen hoch; nur das Ende des Ziehens zählt.
        if (!_dragging || e.OriginalSource != ColorList)
        {
            return;
        }

        _dragging = false;
        _pressed = null;
        Mouse.OverrideCursor = null;
        App.SaveSettings();
        ShowColors();
    }

    // ---------- Echt anschauen ----------
    private async void ShowOnScreen_Click(object sender, RoutedEventArgs e)
    {
        if (_onScreen != null)
        {
            return;
        }

        try
        {
            var design = Settings.IsRandom ? SplashDesigns.Pick(Settings, Random.Shared) : _shown;
            _onScreen = SplashHost.Start(design.Id, App.SplashColors(design).ToList(), AppUpdater.CurrentVersionText);
            foreach (var (text, percent) in new[] { (L.T("Einstellungen laden …"), 12), (L.T("FFmpeg suchen …"), 40), (L.T("Grafikkarte prüfen …"), 55), (L.T("Clips einlesen …"), 75), (L.T("Fertig"), 100) })
            {
                _onScreen.SetStep(text, percent);
                await Task.Delay(420);
            }

            await _onScreen.WaitUntilFinishedAsync();
            await Task.Delay(500);
            _onScreen.BeginExit();
        }
        catch (Exception ex)
        {
            Log.Error("Startbildschirm zeigen", ex);
            _onScreen?.Close();
        }
        finally
        {
            _onScreen = null;
        }
    }
}
