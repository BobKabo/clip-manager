using System.Windows;
using System.Windows.Media;
using ClipManager.Core.Settings;

namespace ClipManager.Theme;

/// <summary>
/// Baut aus der Signalfarbe alle Pinsel des Programms: die eigenen (Site…, Accent…, Glass…) und die von WPF-UI.
/// WPF-UI färbt seine Pinsel nach dem Laden nicht mehr um, deshalb kommt alles als fertiges Wörterbuch.
/// </summary>
internal static class SiteTheme
{
    public static FontFamily Font { get; } = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Nozzle, ./Assets/Fonts/#JetBrains Mono, Consolas");

    public static ResourceDictionary Create(SiteColors c)
    {
        var ink = SiteColors.Ink;
        var result = new ResourceDictionary();
        foreach (var (key, brush) in WpfUiBrushes(c))
        {
            result[key] = brush;
        }

        void Set(string color, double opacity, params string[] keys)
        {
            var brush = Brush(color, opacity);
            foreach (var key in keys)
            {
                result[key] = brush;
            }
        }

        // Namen wie auf der Webseite
        Set(ink, 1, "SiteInkBrush", "TextOnAccentFillColorPrimaryBrush");
        Set(SiteColors.Bone, 1, "SiteBoneBrush");
        Set(SiteColors.Muted, 1, "SiteMutedBrush");
        Set(SiteColors.Faint, 1, "SiteFaintBrush");
        Set(SiteColors.Danger, 1, "SiteDangerBrush");
        Set(SiteColors.Mix(ink, SiteColors.Danger, 0.16), 1, "SiteDangerFaceBrush");
        Set(SiteColors.Mix(ink, SiteColors.Danger, 0.45), 1, "SiteDangerSideBrush");
        Set(c.Signal, 1, "SiteSignalBrush");
        Set(c.Well, 1, "SiteWellBrush");
        Set(c.Line, 1, "SiteLineBrush");
        Set(c.Shade, 1, "SiteShadeBrush");
        Set(c.Face, 1, "SiteFaceBrush");
        Set(c.FaceHover, 1, "SiteFaceHoverBrush");
        Set(c.Side, 1, "SiteSideBrush");
        Set(c.SolidHover, 1, "SiteSolidHoverBrush");

        var lit = new LinearGradientBrush(ColorOf(c.Signal), ColorOf(c.Shade), 90);
        lit.Freeze();
        result["SiteLitBrush"] = lit;
        // Läuft unten von durchsichtig in den Hintergrund aus
        var floor = ColorOf(SiteColors.Mix(ink, c.Signal, 0.05));
        var fade = new LinearGradientBrush(Color.FromArgb(0, floor.R, floor.G, floor.B), floor, 90);
        fade.GradientStops.Insert(1, new GradientStop(Color.FromArgb(0xEE, floor.R, floor.G, floor.B), 0.5));
        fade.Freeze();
        result["SiteFadeBrush"] = fade;
        result["ContentControlThemeFontFamily"] = Font;

        // Namen aus dem alten Glas-Design, die überall in den Ansichten stehen
        Set(c.Face, 1, "GlassBrush");
        Set(ink, 0.72, "GlassDarkBrush");
        Set(ink, 0.94, "GlassDockBrush");
        Set(c.Side, 1, "GlassEdgeBrush", "AccentLineBrush");
        Set(c.FaceHover, 1, "GlassHoverBrush");
        Set(c.Signal, 0.16, "AccentSoftBrush");
        Set(c.Signal, 1, "AccentFrameBrush", "VideoNavBrush");

        // Akzent-Pinsel von WPF-UI
        Set(c.Signal, 1,
            "AccentFillColorDefaultBrush", "SystemAccentBrush", "SystemFillColorAttentionBrush", "SystemFillColorSuccessBrush",
            "AccentButtonBackground", "BadgeBackground", "CheckBoxCheckBackgroundFillChecked", "ComboBoxBorderBrushFocused",
            "ComboBoxItemPillFillBrush", "HyperlinkButtonForeground", "InfoBarInformationalSeverityIconBackground",
            "InfoBarSuccessSeverityIconBackground", "ListBoxItemSelectedBackgroundThemeBrush", "ListViewItemPillFillBrush",
            "NavigationViewSelectionIndicatorForeground", "ProgressBarForeground", "ProgressRingForegroundThemeBrush",
            "RadioButtonOuterEllipseCheckedStroke", "RatingControlSelectedForeground", "SliderThumbBackground",
            "TextControlFocusedBorderBrush", "ThumbRateForeground", "ToggleButtonBackgroundChecked", "ToggleSwitchStrokeOn",
            "ToggleSwitchFillOn", "TreeViewItemSelectionIndicatorForeground");
        Set(c.SolidHover, 1,
            "AccentFillColorSecondaryBrush", "AccentButtonBackgroundPointerOver", "CheckBoxCheckBackgroundFillCheckedPointerOver",
            "HyperlinkButtonForegroundPointerOver", "RadioButtonOuterEllipseCheckedStrokePointerOver", "SliderThumbBackgroundPointerOver",
            "ToggleSwitchStrokeOnPointerOver", "ToggleSwitchFillOnPointerOver");
        Set(c.Signal, 0.8,
            "AccentFillColorTertiaryBrush", "AccentButtonBackgroundPressed", "HyperlinkButtonForegroundPressed",
            "ToggleButtonBackgroundCheckedPressed");
        Set(ink, 1,
            "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed", "BadgeForeground",
            "CheckBoxCheckGlyphForeground", "ListBoxItemSelectedForegroundThemeBrush", "ToggleButtonForegroundChecked",
            "ToggleButtonForegroundCheckedPointerOver", "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver",
            "ToggleSwitchKnobFillOnPressed", "TextOnAccentFillColorSecondaryBrush");
        return result;
    }

    /// <summary>
    /// Alle einfarbigen Pinsel aus dem dunklen Design von WPF-UI, umgefärbt: gleiche Grautöne haben dort immer
    /// dieselbe Aufgabe (z. B. #0FFFFFFF = Fläche eines Knopfs), deshalb reicht eine Tabelle Farbe → Farbe.
    /// </summary>
    private static IEnumerable<(object Key, Brush Brush)> WpfUiBrushes(SiteColors c)
    {
        var ink = SiteColors.Ink;
        var map = new Dictionary<string, string>
        {
            // Schrift
            ["#FFFFFFFF"] = SiteColors.Bone,
            ["#C5FFFFFF"] = SiteColors.Muted,
            ["#87FFFFFF"] = SiteColors.Faint,
            ["#5DFFFFFF"] = SiteColors.Mix(ink, SiteColors.Bone, 0.4),
            // Flächen von Knöpfen, Feldern und Karten
            ["#0FFFFFFF"] = c.Face,
            ["#0DFFFFFF"] = c.Face,
            ["#15FFFFFF"] = c.FaceHover,
            ["#08FFFFFF"] = c.Well,
            ["#09FFFFFF"] = c.Well,
            ["#0AFFFFFF"] = c.Well,
            ["#0BFFFFFF"] = c.Well,
            ["#19000000"] = c.Well,
            ["#B31E1E1E"] = c.Well,
            // Ränder
            ["#12FFFFFF"] = c.Side,
            ["#18FFFFFF"] = c.Side,
            ["#8BFFFFFF"] = c.Side,
            ["#66757575"] = c.Side,
            ["#33000000"] = c.Side,
            ["#28FFFFFF"] = c.Line,
            ["#3FFFFFFF"] = c.Line,
            // Fenster, Menüs, Dialoge
            ["#FF202020"] = ink,
            ["#FF1C1C1C"] = ink,
            ["#FF0A0A0A"] = ink,
            ["#FF282828"] = c.Well,
            ["#FF2C2C2C"] = ink,
            ["#FF2E2E2E"] = c.Well,
            ["#FF454545"] = c.FaceHover,
            ["#4C3A3A3A"] = c.Well,
            ["#4D000000"] = "#000000",
            // Fehler
            ["#FFFF99A4"] = SiteColors.Danger,
            ["#FF442726"] = SiteColors.Mix(ink, SiteColors.Danger, 0.16),
            ["#FF393D1B"] = c.Face,
        };
        var source = new ResourceDictionary { Source = new Uri("pack://application:,,,/Wpf.Ui;component/Resources/Theme/Dark.xaml") };
        foreach (var key in source.Keys.Cast<object>().ToList())
        {
            if (source[key] is SolidColorBrush brush && map.TryGetValue(brush.Color.ToString(), out var color))
            {
                yield return (key, Brush(color, key is string name && name.Contains("Smoke") ? 0.65 : 1));
            }
        }
    }

    /// <summary>
    /// Symbol für einen im Code gebauten Knopf. Anders als ein SymbolIcon übernimmt es die Schriftfarbe des Knopfs
    /// (das blieb dort schwarz), auch wenn sie sich beim Drüberfahren ändert.
    /// </summary>
    public static System.Windows.Controls.TextBlock Icon(Wpf.Ui.Controls.SymbolRegular symbol, double size)
    {
        var icon = new System.Windows.Controls.TextBlock
        {
            Text = Wpf.Ui.Extensions.SymbolExtensions.GetString(symbol),
            FontSize = size,
            FontWeight = FontWeights.Normal,
        };
        icon.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "FluentSystemIcons");
        return icon;
    }

    public static SolidColorBrush Brush(string hex, double opacity = 1)
    {
        var brush = new SolidColorBrush(ColorOf(hex)) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    public static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
