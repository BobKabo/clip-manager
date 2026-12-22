namespace ClipManager.Core.Toast;

/// <summary>Zeichnet eine Einblendung Bild für Bild, für das Mini-Programm und für die Vorschau in den Einstellungen gleich.</summary>
public sealed class ToastRenderer : IDisposable
{
    private readonly ToastConfig _config;
    private readonly ToastImage? _wolf;
    private double _lastDrawn = double.NaN;

    public ToastRenderer(ToastConfig config, ToastLayout layout, ToastScene scene, IntPtr pixels = default)
    {
        _config = config;
        Layout = layout;
        Design = ToastDesigns.Find(config.Design);
        // Clippy-Kopf passend verkleinern (größter ist der Mini-Wolf mit 96, kurz etwas größer beim Aufploppen)
        var need = (int)Math.Ceiling(96 * 1.3 * layout.Scale);
        _wolf = scene.Wolf is { } wolf && wolf.Width > need * 1.2 ? wolf.Resized(need) : null;
        Scene = scene with { Wolf = _wolf ?? scene.Wolf, SideX = layout.SideX, SideY = layout.SideY };
        Canvas = new ToastCanvas((int)layout.Window.W, (int)layout.Window.H, pixels);
    }

    public ToastCanvas Canvas { get; }

    public ToastDesign Design { get; }

    public ToastLayout Layout { get; }

    public ToastScene Scene { get; private set; }

    /// <summary>Bild aus dem Clip nachreichen (kommt etwas später von FFmpeg).</summary>
    public void SetShot(ToastImage? shot, string length)
    {
        Scene = Scene with { Shot = shot, ClipLength = length };
        _lastDrawn = double.NaN;
    }

    /// <summary>Zeit, zu der wirklich gezeichnet wird: im stehenden Teil immer dieselbe.</summary>
    internal static double DrawTime(ToastDesign design, double t, double duration)
    {
        var end = duration - design.StillTail;
        if (t > design.StillFrom && t < end)
        {
            return design.StillFrom;
        }

        return design.FrameRate >= 60 ? t : Math.Floor(t * design.FrameRate) / design.FrameRate;
    }

    /// <summary>Bild zur Sekunde <paramref name="seconds"/>. false = es hat sich nichts geändert.</summary>
    public bool Draw(double seconds)
    {
        var duration = _config.Duration * _config.Tempo;
        var t = DrawTime(Design, seconds * _config.Tempo, duration);
        if (t == _lastDrawn)
        {
            return false;
        }

        _lastDrawn = t;
        Canvas.Clear();
        Canvas.Unit = Layout.Scale;
        Canvas.Alpha = _config.Opacity / 100;
        Canvas.Translate(Layout.Box.X - Layout.Window.X, Layout.Box.Y - Layout.Window.Y);
        Canvas.Scale(Layout.Scale, Layout.Scale);
        Design.Draw(Canvas, t, duration, Scene);
        Canvas.Flush();
        return true;
    }

    public void Dispose()
    {
        Canvas.Dispose();
        _wolf?.Dispose();
    }
}
