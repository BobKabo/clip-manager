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
    private const string DefaultFonts = "./Assets/Fonts/#Nozzle, ./Assets/Fonts/#JetBrains Mono, Consolas";

    /// <summary>Rundungen, die es in den Ansichten gibt (Standard). Jede hat einen Schlüssel "SiteCorner8".</summary>
    private static readonly int[] CornerSizes = { 2, 3, 4, 5, 6, 8, 10, 12 };

    private static double _corners = 1;

    public static FontFamily DefaultFont { get; } = FontOf(null);

    /// <summary>Schrift des Programms: Nozzle oder die selbst gewählte.</summary>
    public static FontFamily Font { get; private set; } = DefaultFont;

    /// <summary>Ecke im Code: Standardwert mal der gewählten Rundung.</summary>
    public static CornerRadius Corner(double radius) => new(radius * _corners);

    /// <summary>Gewählte Schrift; was ihr fehlt, kommt aus der normalen.</summary>
    public static FontFamily FontOf(string? name) =>
        new(new Uri("pack://application:,,,/"), name == null ? DefaultFonts : $"{name}, {DefaultFonts}");

    public static ResourceDictionary Create(SiteColors c, LookSettings look, DesignImages images)
    {
        _corners = look.ValidCorners();
        Font = look.ValidFont() is { } font ? FontOf(font) : DefaultFont;
        var ink = c.Ink;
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
        Set(c.Bone, 1, "SiteBoneBrush");
        Set(c.Muted, 1, "SiteMutedBrush");
        Set(c.Faint, 1, "SiteFaintBrush");
        Set(SiteColors.DefaultMuted, 1, "SiteOnVideoBrush"); // Text auf dem schwarzen Videobereich, auch in hellen Designs hell
        Set(c.Danger, 1, "SiteDangerBrush");
        Set(SiteColors.Mix(ink, c.Danger, 0.16), 1, "SiteDangerFaceBrush");
        Set(SiteColors.Mix(ink, c.Danger, 0.45), 1, "SiteDangerSideBrush");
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

        foreach (var size in CornerSizes)
        {
            result[$"SiteCorner{size}"] = Corner(size);
        }

        result["SiteCorner8Bottom"] = new CornerRadius(0, 0, 8 * _corners, 8 * _corners);
        result["ControlCornerRadius"] = result["OverlayCornerRadius"] = result["PopupCornerRadius"] = Corner(8);

        // Icons: gefüllt heißt andere Schrift und andere Zeichen, beides muss zusammen wechseln
        result["SiteIconSet"] = new IconSet(look, images);
        result["FluentSystemIcons"] = IconSet.FontOf(look.FilledIcons ? "Filled" : "Regular");

        // Logo: das eigene Bild oder das von eyt in der Signalfarbe
        var logo = images.Find(look.ValidLogo()) is { } path ? IconSet.LoadOwn(path, 512)?.Source : null;
        result["SiteLogoImage"] = logo;
        result["SiteLogoFill"] = logo == null ? Brush(c.Signal) : Brushes.Transparent;
        result["SiteWindowIcon"] = logo ?? DefaultWindowIcon;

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
        var ink = c.Ink;
        var map = new Dictionary<string, string>
        {
            // Schrift
            ["#FFFFFFFF"] = c.Bone,
            ["#C5FFFFFF"] = c.Muted,
            ["#87FFFFFF"] = c.Faint,
            ["#5DFFFFFF"] = SiteColors.Mix(ink, c.Bone, 0.4),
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
            ["#FFFF99A4"] = c.Danger,
            ["#FF442726"] = SiteColors.Mix(ink, c.Danger, 0.16),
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
        var icon = new System.Windows.Controls.TextBlock { FontSize = size, FontWeight = FontWeights.Normal };
        Icons.SetSymbol(icon, symbol);
        icon.SetResourceReference(Icons.SetProperty, "SiteIconSet");
        icon.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "FluentSystemIcons");
        return icon;
    }

    private static ImageSource? _defaultWindowIcon;

    // Erst beim Bauen des Designs laden: Der Startbildschirm nutzt SiteTheme zuerst, aus seinem eigenen Thread,
    // und mit einem dort geladenen Icon geht das Hauptfenster nicht auf
    private static ImageSource DefaultWindowIcon => _defaultWindowIcon ??=
        System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/eyt.ico"));

    public static SolidColorBrush Brush(string hex, double opacity = 1)
    {
        var brush = new SolidColorBrush(ColorOf(hex)) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    public static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
