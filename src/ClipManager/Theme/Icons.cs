using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipManager.Core;
using ClipManager.Core.Settings;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClipManager.Theme;

/// <summary>Was ein Icon zeigt: ein Zeichen der Symbolschrift oder ein eigenes Bild.</summary>
internal sealed record IconFace(string Glyph, IconImage? Image);

/// <summary>Eigenes Bild. <paramref name="OneColor"/> = einfarbig mit Durchsicht, nimmt wie ein Symbol die Schriftfarbe an.</summary>
internal sealed record IconImage(ImageSource Source, bool OneColor);

/// <summary>Alle getauschten Icons eines Designs, fertig geladen.</summary>
internal sealed class IconSet
{
    private static readonly Dictionary<string, List<string>> Sizes = Enum.GetNames<SymbolRegular>()
        .Where(n => n != nameof(SymbolRegular.Empty))
        .GroupBy(LookSettings.BaseName)
        .ToDictionary(g => g.Key, g => g.ToList());

    // Die Namen in WPF-UI sind neuer als die Schrift: ein Teil der Symbole wäre nur ein leeres Kästchen
    private static readonly HashSet<int> RegularGlyphs = GlyphsOf("Regular");
    private static readonly HashSet<int> FilledGlyphs = GlyphsOf("Filled");

    private readonly Dictionary<string, string> _symbols = new();
    private readonly Dictionary<string, IconImage> _images = new();

    public IconSet(LookSettings look, DesignImages images)
    {
        Filled = look.FilledIcons;
        foreach (var (name, value) in look.ValidIcons())
        {
            if (!DesignImages.IsName(value))
            {
                _symbols[name] = value;
            }
            else if (images.Find(value) is { } path && LoadOwn(path) is { } image)
            {
                _images[name] = image;
            }
        }
    }

    public bool Filled { get; }

    /// <summary>Alle Symbole der Schrift (Name ohne Größe), die es umrandet und gefüllt gibt.</summary>
    public static IReadOnlyList<string> Names { get; } = Sizes.Keys
        .Where(n => SymbolOf(n, "24") is var symbol && Enum.TryParse<SymbolFilled>(symbol.ToString(), out var filled)
            && RegularGlyphs.Contains((int)symbol) && FilledGlyphs.Contains((int)filled))
        .OrderBy(n => n, StringComparer.Ordinal)
        .ToList();

    public IconFace Face(SymbolRegular symbol, bool filled)
    {
        var full = symbol.ToString();
        var name = LookSettings.BaseName(full);
        if (_images.TryGetValue(name, out var image))
        {
            return new IconFace("", image);
        }

        return new IconFace(Glyph(_symbols.TryGetValue(name, out var other) ? SymbolOf(other, full[name.Length..], symbol) : symbol, filled || Filled), null);
    }

    /// <summary>Symbol in der gewünschten Größe, sonst in der nächstbesten.</summary>
    public static SymbolRegular SymbolOf(string name, string size, SymbolRegular fallback = SymbolRegular.Empty)
    {
        if (!Sizes.TryGetValue(name, out var all))
        {
            return fallback;
        }

        var found = LookSettings.Sizes.Prepend(size).Select(s => name + s).FirstOrDefault(all.Contains) ?? all[0];
        return Enum.Parse<SymbolRegular>(found);
    }

    public static string Glyph(SymbolRegular symbol, bool filled)
    {
        var code = filled && Enum.TryParse<SymbolFilled>(symbol.ToString(), out var solid) ? (int)solid : (int)symbol;
        return code == 0 ? "" : char.ConvertFromUtf32(code);
    }

    /// <summary>Symbolschrift von WPF-UI, umrandet („Regular“) oder gefüllt („Filled“).</summary>
    public static FontFamily FontOf(string kind) =>
        new(new Uri("pack://application:,,,/Wpf.Ui;component/Resources/Fonts/"), $"./#FluentSystemIcons-{kind}");

    private static HashSet<int> GlyphsOf(string kind) =>
        FontOf(kind).GetTypefaces().Select(t => t.TryGetGlyphTypeface(out var glyphs) ? glyphs : null)
            .FirstOrDefault(g => g != null)?.CharacterToGlyphMap.Keys.ToHashSet() ?? new();

    /// <summary>Kann Windows dieses Bild öffnen? (Für Bilder aus Design-Dateien, die noch nicht auf der Platte liegen.)</summary>
    public static bool CanRead(byte[] content)
    {
        try
        {
            return PixelsOf(content) != null && Load(content, 192).PixelWidth > 0;
        }
        catch (Exception ex)
        {
            Log.Error("Bild aus einer Design-Datei ist nicht lesbar", ex);
            return false;
        }
    }

    /// <summary>Pixel eines Bilds, nur aus seinem Kopf gelesen. Null = nicht lesbar oder mehr als <see cref="DesignImages.MaxPixels"/>.</summary>
    public static long? PixelsOf(byte[] content)
    {
        try
        {
            using var stream = new MemoryStream(content);
            var frames = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames;
            var pixels = frames.Sum(f => (long)f.PixelWidth * f.PixelHeight);
            return pixels is > 0 and <= DesignImages.MaxPixels ? pixels : null;
        }
        catch (Exception ex)
        {
            Log.Error("Größe eines Design-Bilds ist nicht lesbar", ex);
            return null;
        }
    }

    private static BitmapSource Load(byte[] content, int width)
    {
        using var stream = new MemoryStream(content);
        if (DesignImages.ExtensionOf(content) == ".ico")
        {
            // Ein ICO hat mehrere Größen, BitmapImage nähme immer die erste (oft 16 × 16)
            var best = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames
                .MaxBy(f => (f.PixelWidth * f.PixelHeight, f.Format.BitsPerPixel))!;
            best.Freeze();
            return best;
        }

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = width;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    // Die Dateien in unserem Ordner heißen nach ihrem Inhalt, ändern sich also nie. Ohne Merken würden sie beim Ziehen im
    // Farbkreis alle 150 ms neu entpackt.
    private static readonly Dictionary<(string Path, int Width), IconImage> Loaded = new();

    /// <summary>Bild aus dem Ordner von Clippy, nur beim ersten Mal wirklich geladen.</summary>
    public static IconImage? LoadOwn(string path, int width = 192)
    {
        if (!Loaded.TryGetValue((path, width), out var image) && LoadImage(path, width) is { } fresh)
        {
            Loaded[(path, width)] = image = fresh;
        }

        return image;
    }

    /// <summary>Bild laden, null wenn Windows es nicht lesen kann oder es zu viele Pixel hat. Verkleinert, damit ein großes Foto keinen Speicher frisst.</summary>
    public static IconImage? LoadImage(string path, int width = 192)
    {
        try
        {
            var content = File.ReadAllBytes(path);
            if (PixelsOf(content) == null)
            {
                return null;
            }

            var bitmap = Load(content, width);
            var pixels = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            var bytes = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
            pixels.CopyPixels(bytes, pixels.PixelWidth * 4, 0);
            return new IconImage(bitmap, DesignImages.IsOneColor(bytes));
        }
        catch (Exception ex)
        {
            Log.Error($"Design-Bild konnte nicht geladen werden: {path}", ex);
            return null;
        }
    }
}

/// <summary>
/// Tauscht Icons im ganzen Programm. Ein Stil in SiteStyles.xaml hängt sich an jedes SymbolIcon, auch an die in den
/// Vorlagen von WPF-UI; Symbole im Code (<see cref="SiteTheme.Icon"/>) laufen über denselben Weg. Weil der Satz als
/// DynamicResource kommt, ändern sich beim Umstellen alle Icons sofort.
/// </summary>
public static class Icons
{
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.RegisterAttached(
        "Symbol", typeof(SymbolRegular), typeof(Icons), new PropertyMetadata(SymbolRegular.Empty, OnChanged));

    public static readonly DependencyProperty FilledProperty = DependencyProperty.RegisterAttached(
        "Filled", typeof(bool), typeof(Icons), new PropertyMetadata(false, OnChanged));

    public static readonly DependencyProperty SetProperty = DependencyProperty.RegisterAttached(
        "Set", typeof(object), typeof(Icons), new PropertyMetadata(null, OnChanged));

    /// <summary>Das Icon zeigt mit gefüllt/umrandet einen Zustand (Stern). Ein buntes eigenes Bild wird dann blass statt umrandet.</summary>
    public static readonly DependencyProperty IsSwitchProperty = DependencyProperty.RegisterAttached(
        "IsSwitch", typeof(bool), typeof(Icons), new PropertyMetadata(false, OnChanged));

    private static readonly DependencyProperty PictureProperty = DependencyProperty.RegisterAttached(
        "Picture", typeof(IconPicture), typeof(Icons), new PropertyMetadata(null));

    public static SymbolRegular GetSymbol(DependencyObject element) => (SymbolRegular)element.GetValue(SymbolProperty);

    public static void SetSymbol(DependencyObject element, SymbolRegular value) => element.SetValue(SymbolProperty, value);

    public static bool GetFilled(DependencyObject element) => (bool)element.GetValue(FilledProperty);

    public static void SetFilled(DependencyObject element, bool value) => element.SetValue(FilledProperty, value);

    public static bool GetIsSwitch(DependencyObject element) => (bool)element.GetValue(IsSwitchProperty);

    public static void SetIsSwitch(DependencyObject element, bool value) => element.SetValue(IsSwitchProperty, value);

    public static object? GetSet(DependencyObject element) => element.GetValue(SetProperty);

    public static void SetSet(DependencyObject element, object? value) => element.SetValue(SetProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (GetSet(d) is not IconSet set)
        {
            return;
        }

        if (d is SymbolIcon icon && icon.Symbol != SymbolRegular.Empty)
        {
            // WPF-UI baut das Innere erst, wenn jemand danach fragt. Passiert das mitten im Vererben der Schriftfarbe,
            // bleibt das Zeichen schwarz, bis das Design wechselt. Darum hier schon bauen lassen.
            VisualTreeHelper.GetChild(icon, 0);
            var face = set.Face(icon.Symbol, icon.Filled);
            icon.SetCurrentValue(FontIcon.GlyphProperty, face.Glyph);
            ShowPicture(icon, face.Image);
            if (icon.GetValue(PictureProperty) is IconPicture picture)
            {
                // Bunte Bilder können weder gefüllt noch umgefärbt werden, sonst sähe ein Favorit aus wie keiner
                picture.Opacity = face.Image is { OneColor: false } && GetIsSwitch(icon) && !icon.Filled ? 0.4 : 1;
            }
        }
        else if (d is TextBlock text && GetSymbol(d) != SymbolRegular.Empty)
        {
            var face = set.Face(GetSymbol(d), filled: false);
            text.Text = face.Glyph;
            if (face.Image != null)
            {
                text.Inlines.Clear();
                text.Inlines.Add(new InlineUIContainer(new IconPicture { Image = face.Image }) { BaselineAlignment = BaselineAlignment.Center });
            }
        }
    }

    /// <summary>Eigenes Bild über das (dann leere) Zeichen legen oder wieder wegnehmen.</summary>
    private static void ShowPicture(SymbolIcon icon, IconImage? image)
    {
        var picture = (IconPicture?)icon.GetValue(PictureProperty);
        if (picture == null)
        {
            if (image == null || VisualTreeHelper.GetChild(icon, 0) is not Grid root)
            {
                return;
            }

            picture = new IconPicture();
            root.Children.Add(picture);
            icon.SetValue(PictureProperty, picture);
        }

        picture.Image = image;
        picture.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
    }
}

/// <summary>Zeichnet ein eigenes Bild so groß wie ein Symbol; einfarbige in der Schriftfarbe.</summary>
internal sealed class IconPicture : FrameworkElement
{
    private static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(IconPicture),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(IconPicture),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    private IconImage? _image;

    public IconPicture()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public IconImage? Image
    {
        get => _image;
        set
        {
            _image = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = (double)GetValue(FontSizeProperty);
        return new Size(size, size);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_image is not { Source: { Width: > 0, Height: > 0 } source })
        {
            return;
        }

        var scale = Math.Min(RenderSize.Width / source.Width, RenderSize.Height / source.Height);
        var size = new Size(source.Width * scale, source.Height * scale);
        var place = new Rect(new Point((RenderSize.Width - size.Width) / 2, (RenderSize.Height - size.Height) / 2), size);
        if (!_image.OneColor)
        {
            dc.DrawImage(source, place);
            return;
        }

        dc.PushOpacityMask(new ImageBrush(source) { Viewport = place, ViewportUnits = BrushMappingMode.Absolute });
        dc.DrawRectangle((Brush)GetValue(ForegroundProperty), null, place);
        dc.Pop();
    }
}
