namespace ClipManager.Core.Toast;

/// <summary>Rechteck in Bildschirm-Pixeln.</summary>
public readonly record struct ToastRect(double X, double Y, double W, double H)
{
    public double Right => X + W;

    public double Bottom => Y + H;

    public ToastRect Intersect(ToastRect o)
    {
        var x = Math.Max(X, o.X);
        var y = Math.Max(Y, o.Y);
        return new ToastRect(x, y, Math.Max(0, Math.Min(Right, o.Right) - x), Math.Max(0, Math.Min(Bottom, o.Bottom) - y));
    }
}

/// <summary>
/// Wo die Einblendung auf einem Monitor sitzt. <see cref="Box"/> = die Einblendung selbst, <see cref="Window"/> = das
/// Fenster drumherum (Platz für Schatten und Reinrutschen, nie über den Monitor hinaus, sonst blitzt es auf dem Nachbarn auf).
/// <see cref="SideX"/> −1 links, 0 Mitte, 1 rechts; <see cref="SideY"/> −1 oben, 1 unten.
/// </summary>
public sealed record ToastLayout(ToastRect Box, ToastRect Window, double Scale, int SideX, int SideY)
{
    /// <summary>Platz rundherum für Schatten und Leuchten (bei Größe 100 %).</summary>
    private const double Pad = 40;

    public static ToastLayout Compute(ToastConfig config, ToastDesign design, ToastRect monitor)
    {
        var unit = Math.Min(monitor.W / 1920, monitor.H / 1080);
        var z = unit * config.Size / 100;

        // Kleiner Monitor + 250 %: höchstens so groß, dass es ganz draufpasst
        z = Math.Min(z, Math.Min(monitor.W / design.Width, monitor.H / design.Height));
        var w = design.Width * z;
        var h = design.Height * z;
        var sideX = config.X < 0.34 ? -1 : config.X > 0.66 ? 1 : 0;
        var sideY = config.Y < 0.5 ? -1 : 1;

        var marginX = Math.Min(config.Margin * unit, Math.Max(0, (monitor.W - w) / 2));
        var marginY = Math.Min(config.Margin * unit, Math.Max(0, (monitor.H - h) / 2));
        var x = monitor.X + marginX + config.X * (monitor.W - 2 * marginX - w);
        var y = monitor.Y + marginY + config.Y * (monitor.H - 2 * marginY - h);

        // Lasche: klebt immer direkt am nächsten Rand, auch wenn sie woanders hingezogen wurde
        if (design.Edge && sideX != 0)
        {
            x = sideX < 0 ? monitor.X : monitor.Right - w;
        }
        else if (design.Edge)
        {
            y = sideY < 0 ? monitor.Y : monitor.Bottom - h;
        }

        // Ganze Pixel, damit Ränder und Schrift scharf sind
        var box = new ToastRect(Math.Round(x), Math.Round(y), w, h);
        var padX = (Pad + design.SlideX) * z;
        var padY = (Pad + design.SlideY) * z;
        var left = Math.Floor(box.X - padX);
        var top = Math.Floor(box.Y - padY);
        var window = new ToastRect(left, top, Math.Ceiling(box.Right + padX) - left, Math.Ceiling(box.Bottom + padY) - top).Intersect(monitor);
        return new ToastLayout(box, window, z, sideX, sideY);
    }

    /// <summary>
    /// Umkehrung fürs Ziehen mit der Maus: linke obere Ecke → Lage 0…1. Rastet an Rändern und Mitte ein.
    /// </summary>
    public static (double X, double Y) FromPosition(ToastConfig config, ToastDesign design, ToastRect monitor, double left, double top)
    {
        var unit = Math.Min(monitor.W / 1920, monitor.H / 1080);
        var layout = Compute(config, design, monitor);
        double Part(double pos, double start, double size, double own)
        {
            var margin = Math.Min(config.Margin * unit, Math.Max(0, (size - own) / 2));
            var free = size - 2 * margin - own;
            var v = free <= 0 ? 0.5 : Math.Clamp((pos - start - margin) / free, 0, 1);
            foreach (var snap in new[] { 0, 0.5, 1 })
            {
                if (Math.Abs(v - snap) < 0.035)
                {
                    return snap;
                }
            }

            return v;
        }

        return (Part(left, monitor.X, monitor.W, layout.Box.W), Part(top, monitor.Y, monitor.H, layout.Box.H));
    }
}
