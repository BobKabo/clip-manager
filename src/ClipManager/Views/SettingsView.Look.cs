using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ClipManager.Core;
using ClipManager.Core.Settings;
using ClipManager.Theme;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClipManager.Views;

/// <summary>Einstellungen → Design: fertige Designs, Hintergrund, Schrift, Ecken, Icons und Logo.</summary>
public partial class SettingsView
{
    /// <summary>Mehr Treffer zeigt die Icon-Auswahl nicht, sonst wird das Tippen zäh.</summary>
    private const int MaxIconHits = 200;

    private const string NoFont = "Nozzle";

    private static readonly string[] GroundColors = { "#0B1020", "#17181B", "#000000", "#F4EFE6", "#FFFFFF" };
    private static readonly string[] TextColors = { "#FFFFFF", "#F6E4EE", "#C9F7D3", "#1F1B16" };

    private readonly Dictionary<string, Button> _iconTiles = new();
    private System.Windows.Threading.DispatcherTimer? _lookTimer;

    private static LookSettings Look => App.Settings.Look;

    // ---------- Anzeigen ----------

    private void ShowLook()
    {
        var before = _loading;
        _loading = true;
        try
        {
            ShowPresets();
            ShowColorRow(GroundColorList, GroundColors, SiteColors.DefaultInk, Look.Background, App.Colors.Ink, hex => Look.Background = hex);
            ShowColorRow(TextColorList, TextColors, null, Look.Text, App.Colors.Bone, hex => Look.Text = hex);
            if (GridCombo.Items.Count == 0)
            {
                GridCombo.Items.Add(new ComboBoxItem { Content = L.T("Bewegt sich"), Tag = GridMode.Moving });
                GridCombo.Items.Add(new ComboBoxItem { Content = L.T("Steht still"), Tag = GridMode.Still });
                GridCombo.Items.Add(new ComboBoxItem { Content = L.T("Aus"), Tag = GridMode.Off });
            }

            GridCombo.SelectedItem = GridCombo.Items.Cast<ComboBoxItem>().First(i => (GridMode)i.Tag == Look.ValidGrid());
            LightsSwitch.IsChecked = Look.Lights;
            ShowFonts();
            CornerSlider.Value = Look.ValidCorners();
            ShowCornerText();
            FilledIconsSwitch.IsChecked = Look.FilledIcons;
            ShowIcons();
        }
        finally
        {
            _loading = before;
        }
    }

    private void ShowPresets()
    {
        DesignPresetList.Children.Clear();
        foreach (var preset in DesignPreset.All)
        {
            var name = new TextBlock { Text = preset.Name, FontSize = 12, Margin = new Thickness(0, 7, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "SiteMutedBrush");
            var button = new Button
            {
                Width = 124,
                Height = 74,
                Cursor = Cursors.Hand,
                ToolTip = preset.Name,
                Content = PresetPicture(preset),
                Template = Swatches.Tile(preset.IsActive(App.Settings)),
            };
            System.Windows.Automation.AutomationProperties.SetName(button, preset.Name);
            button.Click += async (_, _) =>
            {
                if (!DesignPreset.IsOwn(App.Settings) || await ConfirmReplaceAsync(L.T(
                        "Farben, Schrift, Ecken und Hintergrund werden ersetzt. Eigene Icons und dein Logo bleiben. Mit „Als Datei speichern …“ kannst du dein Design vorher sichern.")))
                {
                    preset.ApplyTo(App.Settings);
                    LookLoaded();
                }
            };
            DesignPresetList.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 16, 14), Children = { button, name } });
        }
    }

    private static Task<bool> ConfirmReplaceAsync(string text) => Dialogs.ConfirmAsync(L.T("Dein eigenes Design ersetzen?"), text, L.T("Ersetzen"));

    /// <summary>Kleines Bild eines Designs: Grund, Schriftprobe, Linie und ein Knopf in seinen Farben und Ecken.</summary>
    private static UIElement PresetPicture(DesignPreset preset)
    {
        var look = preset.Look;
        var colors = SiteColors.From(preset.Accent == AccentColors.Auto ? null : preset.Accent, look.Background, look.Text);
        var corners = new CornerRadius(4 * look.ValidCorners());
        var sample = new TextBlock
        {
            Text = "Aa",
            FontFamily = SiteTheme.FontOf(look.ValidFont()),
            FontSize = 24,
            Foreground = ToBrush(colors.Bone),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var knob = new Border
        {
            Width = 34,
            Height = 16,
            Background = ToBrush(colors.Signal),
            CornerRadius = corners,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var line = new Border
        {
            Height = 8,
            Background = ToBrush(colors.Face),
            BorderBrush = ToBrush(colors.Side),
            BorderThickness = new Thickness(1),
            CornerRadius = corners,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        return new Border
        {
            Margin = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 9),
            Background = ToBrush(colors.Ink),
            CornerRadius = SiteTheme.Corner(3),
            Child = new Grid { Children = { new Grid { Margin = new Thickness(0, 0, 0, 10), Children = { sample, knob } }, line } },
        };
    }

    /// <summary>
    /// Farbfelder für Hintergrund oder Schrift: Standard, ein paar Vorschläge, die eigene Farbe und „+ Farbe“.
    /// </summary>
    /// <param name="standard">Farbe des Standards, null = passt sich an (dann ein Knopf „Automatisch“).</param>
    private void ShowColorRow(Panel list, string[] choices, string? standard, string? current, string shown, Action<string?> set)
    {
        void Pick(string? hex)
        {
            set(hex);
            ThemeChanged(saveNow: true);
        }

        list.Children.Clear();
        if (standard == null)
        {
            var auto = new Button
            {
                Height = 36,
                Margin = new Thickness(0, 0, 10, 10),
                Content = L.T("Automatisch"),
                ToolTip = L.T("Hell auf dunklem Hintergrund, dunkel auf hellem"),
                Style = (Style)FindResource(current == null ? "ChipButtonActive" : "ChipButton"),
            };
            auto.Click += (_, _) => Pick(null);
            list.Children.Add(auto);
        }
        else
        {
            AddSwatch(standard, L.T("Standard"), current == null, null);
        }

        foreach (var hex in choices)
        {
            AddSwatch(hex, hex, string.Equals(hex, current, StringComparison.OrdinalIgnoreCase), hex);
        }

        if (current != null && !choices.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            AddSwatch(current, current, true, current);
        }

        var custom = new Button
        {
            Height = 36,
            Margin = new Thickness(0, 0, 10, 10),
            Content = L.T("+ Farbe"),
            Style = (Style)FindResource("ChipButtonAdd"),
            ToolTip = L.T("Eigene Farbe im Farbkreis aussuchen"),
        };
        custom.Click += (_, _) => OpenColorWheel(custom, current ?? shown, hex =>
        {
            set(hex);
            QueueLook();
        }, () => ThemeChanged(saveNow: true));
        list.Children.Add(custom);

        void AddSwatch(string hex, string tip, bool selected, string? value)
        {
            var swatch = new Button
            {
                Width = 36,
                Height = 36,
                Margin = new Thickness(0, 0, 12, 10),
                Cursor = Cursors.Hand,
                ToolTip = tip,
                Template = Swatches.Template(ToBrush(hex), selected),
            };
            swatch.Click += (_, _) => Pick(value);
            list.Children.Add(swatch);
        }
    }

    private void ShowFonts()
    {
        if (FontCombo.Items.Count == 0)
        {
            // Nur sichtbare Zeilen bauen: jede zeigt ihre eigene Schrift, alle auf einmal wären ein paar hundert
            FontCombo.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            var row = new FrameworkElementFactory(typeof(TextBlock));
            row.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(FontChoice.Label)));
            row.SetBinding(TextBlock.FontFamilyProperty, new System.Windows.Data.Binding(nameof(FontChoice.Family)) { IsAsync = false });
            FontCombo.ItemTemplate = new DataTemplate { VisualTree = row };
            FontCombo.Items.Add(new FontChoice(null, L.F($"{NoFont} (Standard)")));
            FontCombo.Items.Add(new FontChoice("JetBrains Mono", "JetBrains Mono"));
            foreach (var name in Fonts.SystemFontFamilies.Select(f => f.Source)
                         .Where(n => new LookSettings { Font = n }.ValidFont() == n && n != NoFont && n != "JetBrains Mono")
                         .Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
            {
                FontCombo.Items.Add(new FontChoice(name, name));
            }
        }

        var font = Look.ValidFont();
        var choice = FontCombo.Items.Cast<FontChoice>().FirstOrDefault(c => string.Equals(c.Name, font, StringComparison.OrdinalIgnoreCase));
        if (choice == null)
        {
            // Aus einer Design-Datei, hier nicht installiert
            choice = new FontChoice(font, L.F($"{font} (nicht installiert)"));
            FontCombo.Items.Add(choice);
        }

        FontCombo.SelectedItem = choice;
    }

    private sealed record FontChoice(string? Name, string Label)
    {
        public FontFamily Family => SiteTheme.FontOf(Name);

        public override string ToString() => Label;
    }

    private void ShowCornerText() => CornerText.Text = Look.ValidCorners() switch
    {
        0 => L.T("eckig"),
        1 => L.T("Standard"),
        LookSettings.MaxCorners => L.T("sehr rund"),
        var corners => $"{corners * 100:0} %",
    };

    private void ShowIcons()
    {
        ResetLogoButton.IsEnabled = Look.ValidLogo() != null;
        var swapped = Look.ValidIcons();
        ResetIconsButton.IsEnabled = swapped.Count > 0;
        if (_iconTiles.Count == 0)
        {
            foreach (var icon in DesignIcons.All)
            {
                IconList.Children.Add(IconTile(icon));
            }
        }

        // Die Icons selbst tauschen sich von allein, hier nur die Markierung
        foreach (var (name, tile) in _iconTiles)
        {
            var isSwapped = swapped.ContainsKey(name);
            if (!Equals(tile.Tag, isSwapped))
            {
                tile.Tag = isSwapped;
                tile.Template = Swatches.Tile(isSwapped);
            }
        }
    }

    private StackPanel IconTile(DesignIcon icon)
    {
        var button = new Button
        {
            Width = 52,
            Height = 48,
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = icon.Label,
            Content = new SymbolIcon
            {
                Symbol = IconSet.SymbolOf(icon.Name, "24"),
                FontSize = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        button.SetResourceReference(ForegroundProperty, "SiteBoneBrush");
        System.Windows.Automation.AutomationProperties.SetName(button, icon.Label);
        button.Click += (_, _) => OpenIconPicker(button, icon);
        var reset = new MenuItem { Header = L.T("Standard-Icon"), Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowReset24 } };
        reset.Click += (_, _) => SwapIcon(icon.Name, null);
        button.ContextMenu = new ContextMenu { Items = { reset } };
        button.ContextMenuOpening += (_, e) => e.Handled = !Look.Icons.ContainsKey(icon.Name);
        _iconTiles[icon.Name] = button;

        var label = new TextBlock
        {
            Text = icon.Label,
            FontSize = 11,
            Height = 30,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "SiteMutedBrush");
        return new StackPanel { Width = 96, Margin = new Thickness(0, 0, 0, 10), Children = { button, label } };
    }

    // ---------- Icon aussuchen ----------

    private void OpenIconPicker(FrameworkElement anchor, DesignIcon icon)
    {
        var search = new Wpf.Ui.Controls.TextBox
        {
            PlaceholderText = L.T("Suchen (englisch, z. B. heart oder rocket)"),
            Icon = new SymbolIcon { Symbol = SymbolRegular.Search24 },
        };
        var hits = new WrapPanel { Width = 432 };
        var info = new TextBlock { FontSize = 12, Margin = new Thickness(0, 10, 0, 8) };
        info.SetResourceReference(TextBlock.ForegroundProperty, "SiteMutedBrush");
        var own = new Wpf.Ui.Controls.Button
        {
            Content = L.T("Eigenes Bild …"),
            Icon = new SymbolIcon { Symbol = SymbolRegular.ImageAdd24 },
            Margin = new Thickness(0, 0, 10, 4),
        };
        var standard = new Wpf.Ui.Controls.Button
        {
            Content = L.T("Standard-Icon"),
            Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowReset24 },
            IsEnabled = Look.Icons.ContainsKey(icon.Name),
            Margin = new Thickness(0, 0, 0, 4),
        };
        var title = new TextBlock { Text = icon.Label, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "SiteBoneBrush");
        var scroller = new ScrollViewer
        {
            Height = 264,
            Margin = new Thickness(0, 0, 0, 14),
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = hits,
        };
        var panel = new Border
        {
            Style = (Style)FindResource("SitePanel"),
            Padding = new Thickness(18),
            Child = new StackPanel
            {
                Width = 450,
                Children = { title, search, info, scroller, new WrapPanel { Children = { own, standard } } },
            },
        };
        // Ein Popup erbt nichts vom Fenster
        TextElement.SetFontFamily(panel, SiteTheme.Font);
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 8,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Child = panel,
        };

        void Choose(string? value)
        {
            popup.IsOpen = false;
            SwapIcon(icon.Name, value);
        }

        void ShowHits()
        {
            var found = FindIcons(search.Text);
            var shown = found.Take(MaxIconHits).ToList();
            info.Text = search.Text.Trim().Length == 0 ? L.F($"Vorschläge, per Suche findest du alle {IconSet.Names.Count}")
                : found.Count == 0 ? L.T("Nichts gefunden")
                : found.Count > shown.Count ? L.F($"{shown.Count} von {found.Count} Treffern")
                : found.Count == 1 ? L.T("1 Treffer") : L.F($"{found.Count} Treffer");
            var current = Look.Icons.GetValueOrDefault(icon.Name, icon.Name);
            hits.Children.Clear();
            foreach (var name in shown)
            {
                hits.Children.Add(HitTile(name, name == current, () => Choose(name == icon.Name ? null : name)));
            }

            scroller.ScrollToTop();
        }

        search.TextChanged += (_, _) => ShowHits();
        own.Click += (_, _) =>
        {
            popup.IsOpen = false;
            if (PickDesignImage(L.F($"Bild für „{icon.Label}“")) is { } image)
            {
                SwapIcon(icon.Name, image);
            }
        };
        standard.Click += (_, _) => Choose(null);
        popup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                popup.IsOpen = false;
            }
        };
        ShowHits();
        popup.Opened += (_, _) => search.Focus();
        popup.IsOpen = true;
    }

    /// <summary>Zeigt das Symbol selbst, ohne den Tausch, der sonst für alle Icons gilt.</summary>
    private static Button HitTile(string name, bool selected, Action choose)
    {
        var glyph = new TextBlock
        {
            Text = IconSet.Glyph(IconSet.SymbolOf(name, "24"), Look.FilledIcons),
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        glyph.SetResourceReference(TextBlock.FontFamilyProperty, "FluentSystemIcons");
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "SiteBoneBrush");
        var button = new Button
        {
            Width = 44,
            Height = 44,
            Margin = new Thickness(5),
            Cursor = Cursors.Hand,
            ToolTip = name,
            Content = glyph,
            Template = Swatches.Tile(selected),
        };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => choose();
        return button;
    }

    /// <summary>Alle Symbole, die jedes Suchwort enthalten; auch unsere eigenen Namen („Löschen“) zählen.</summary>
    private static List<string> FindIcons(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return DesignIcons.Suggestions.Where(IconSet.Names.Contains).ToList();
        }

        bool Fits(string name) => words.All(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
        return DesignIcons.All.Where(i => Fits(i.Label)).Select(i => i.Name)
            .Concat(IconSet.Names.Where(Fits).OrderBy(n => n.Length))
            .Distinct().ToList();
    }

    private void SwapIcon(string name, string? value)
    {
        if (value == null)
        {
            Look.Icons.Remove(name);
        }
        else
        {
            Look.Icons[name] = value;
        }

        ThemeChanged(saveNow: true);
    }

    /// <summary>Bild wählen und übernehmen; null = abgebrochen oder nicht lesbar (dann kam schon eine Meldung).</summary>
    private static string? PickDesignImage(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = L.T("Bilder|") + string.Join(';', DesignImages.Extensions.Select(x => "*" + x)),
        };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        try
        {
            if (new FileInfo(dialog.FileName).Length > DesignImages.MaxBytes)
            {
                _ = Dialogs.ErrorAsync(L.F($"Das Bild ist zu groß, höchstens {DesignImages.MaxBytes / 1024 / 1024} MB."));
                return null;
            }

            if (IconSet.LoadImage(dialog.FileName) != null && App.DesignImages.AddFile(dialog.FileName) is { } name)
            {
                return name;
            }

            _ = Dialogs.ErrorAsync(L.T("Dieses Bild kann Clippy nicht lesen. PNG, JPG, BMP und ICO gehen, bis 40 Megapixel."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Bild \"{dialog.FileName}\" konnte nicht übernommen werden", ex);
            _ = Dialogs.ErrorAsync(L.F($"Das Bild konnte nicht geladen werden: {ex.Message}"));
        }

        return null;
    }

    // ---------- Schalter und Knöpfe ----------

    private void GridCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && GridCombo.SelectedItem is ComboBoxItem { Tag: GridMode mode })
        {
            Look.Grid = mode;
            ThemeChanged(saveNow: true);
        }
    }

    private void LightsSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            Look.Lights = LightsSwitch.IsChecked == true;
            ThemeChanged(saveNow: true);
        }
    }

    private void FontCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && FontCombo.SelectedItem is FontChoice choice)
        {
            Look.Font = choice.Name;
            ThemeChanged(saveNow: true);
        }
    }

    private void CornerSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loading && IsLoaded)
        {
            Look.Corners = CornerSlider.Value;
            ThemeChanged(saveNow: false);
        }
    }

    private void FilledIconsSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            Look.FilledIcons = FilledIconsSwitch.IsChecked == true;
            ThemeChanged(saveNow: true);
        }
    }

    private void PickLogo_Click(object sender, RoutedEventArgs e)
    {
        if (PickDesignImage(L.T("Eigenes Logo")) is { } image)
        {
            Look.Logo = image;
            ThemeChanged(saveNow: true);
        }
    }

    private void ResetLogo_Click(object sender, RoutedEventArgs e)
    {
        Look.Logo = null;
        ThemeChanged(saveNow: true);
    }

    private async void ResetIcons_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(L.T("Alle Icons zurücksetzen?"), L.T("Jedes getauschte Icon wird wieder das von Clippy."), L.T("Zurücksetzen")))
        {
            Look.Icons.Clear();
            ThemeChanged(saveNow: true);
        }
    }

    private async void ResetDesign_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(
                L.T("Design zurücksetzen?"),
                L.T("Farben, Verlauf, Schrift, Ecken, Icons und Logo werden wieder wie am Anfang. Der Startbildschirm bleibt."),
                L.T("Zurücksetzen")))
        {
            new Design().ApplyTo(App.Settings);
            LookLoaded();
        }
    }

    private void SaveDesign_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = L.T("Design speichern"),
            FileName = L.T("Mein Design") + DesignFile.Extension,
            DefaultExt = DesignFile.Extension,
            Filter = L.T("Clippy-Design|") + "*" + DesignFile.Extension,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            // Erst fertig bauen: bricht es ab, bleibt eine alte Datei an der Stelle heil
            using var content = new MemoryStream();
            DesignFile.Write(content, Design.Of(App.Settings), App.DesignImages);
            File.WriteAllBytes(dialog.FileName, content.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Design konnte nicht gespeichert werden: {dialog.FileName}", ex);
            _ = Dialogs.ErrorAsync(L.F($"Das Design konnte nicht gespeichert werden: {ex.Message}"));
        }
    }

    private async void LoadDesign_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L.T("Design laden"),
            Filter = L.T("Clippy-Design|") + "*" + DesignFile.Extension,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            Design design;
            using (var file = File.OpenRead(dialog.FileName))
            {
                design = DesignFile.Read(file, App.DesignImages, IconSet.PixelsOf, IconSet.CanRead);
            }

            // Anders als ein fertiges Design ersetzt eine Datei auch Icons und Logo
            var hasOwn = DesignPreset.IsOwn(App.Settings) || Look.ValidLogo() != null || Look.ValidIcons().Count > 0;
            if (!hasOwn || await ConfirmReplaceAsync(L.T(
                    "Farben, Schrift, Ecken, Hintergrund, Icons und Logo werden ersetzt. Mit „Als Datei speichern …“ kannst du dein Design vorher sichern.")))
            {
                design.ApplyTo(App.Settings);
                LookLoaded();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error($"Design konnte nicht geladen werden: {dialog.FileName}", ex);
            _ = Dialogs.ErrorAsync(L.T("Das ist keine Design-Datei von Clippy, oder sie ist kaputt."));
        }
    }

    /// <summary>Ein ganzes Design wurde gesetzt: auch die Regler des Farbverlaufs nachziehen.</summary>
    private void LookLoaded()
    {
        _loading = true;
        ThemeSwitch.IsChecked = App.Settings.Theme.Enabled;
        ThemeAngleSlider.Value = App.Settings.Theme.Angle;
        ThemeStrengthSlider.Value = App.Settings.Theme.ValidStrength();
        _loading = false;
        ThemeChanged(saveNow: true);
    }

    /// <summary>Beim Ziehen im Farbkreis nur alle 150 ms umfärben, wie <see cref="QueueAccent"/>.</summary>
    private void QueueLook()
    {
        if (_lookTimer == null)
        {
            _lookTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _lookTimer.Tick += (_, _) =>
            {
                _lookTimer.Stop();
                (Window.GetWindow(this) as MainWindow)?.ApplyTheme();
            };
        }

        if (!_lookTimer.IsEnabled)
        {
            _lookTimer.Start();
        }
    }
}
