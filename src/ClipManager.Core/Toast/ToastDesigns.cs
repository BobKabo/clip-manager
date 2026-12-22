namespace ClipManager.Core.Toast;

/// <summary>Alles, was ein Design zum Zeichnen braucht.</summary>
/// <param name="Shot">Bild aus dem neuen Clip (nur „Vorschaubild“), null = noch keins da.</param>
/// <param name="ClipLength">Länge des Clips wie „0:30“, leer = unbekannt.</param>
/// <param name="SideX">−1 links, 0 Mitte, 1 rechts.</param>
/// <param name="SideY">−1 oben, 1 unten.</param>
public sealed record ToastScene(uint A, uint B, string Text, string Sub, ToastImage? Wolf, ToastImage? Shot, string ClipLength, int SideX, int SideY);

/// <summary>
/// Eine Einblendung zur Auswahl. Maße gelten für einen 1080p-Monitor bei Größe 100 %.
/// </summary>
/// <param name="HasText">Eigener Text wird angezeigt.</param>
/// <param name="HasSub">Zweite Zeile mit Spiel und Uhrzeit.</param>
/// <param name="Edge">Klebt am Bildschirmrand (kein Randabstand zur Seite).</param>
/// <param name="SlideX">So weit rutscht sie seitlich rein (Platz im Fenster).</param>
/// <param name="StillFrom">Ab dieser Sekunde bewegt sich nichts mehr …</param>
/// <param name="StillTail">… bis so viele Sekunden vor dem Ende. Dazwischen wird nicht neu gezeichnet.</param>
/// <param name="FrameRate">Höchstens so viele Bilder pro Sekunde.</param>
public sealed record ToastDesign(
    string Id, string Name, string Hint, double Width, double Height,
    bool HasText, bool HasSub, bool Edge, double SlideX, double SlideY, double StillFrom, double StillTail, int FrameRate,
    Action<ToastCanvas, double, double, ToastScene> Draw)
{
    /// <summary>Zeigt ein Bild aus dem Clip.</summary>
    public bool HasPicture => Id == "bild";
}

/// <summary>
/// Die Designs, die Kev aus der Vorschau ausgesucht hat (22.12.2026, https://claude.ai/artifact/Vah2L2gooEVEZJo4Dyqobt).
/// Übertragen aus der <c>designs.js</c> der Vorschau, deshalb reine Funktionen der Zeit: t = Sekunde, d = Gesamtdauer.
/// </summary>
public static class ToastDesigns
{
    private const uint White = 0xFFFFFFFF;
    private const uint Glass = 0xEB0F0C13;

    public static IReadOnlyList<ToastDesign> All { get; } =
    [
        new("neon", "Neon-Glas", "Dunkles Glas mit leuchtendem Rand, wie deine Bibliothek.", 350, 82, true, true, false, 90, 50, 1.4, 0.35, 60, Neon),
        new("bild", "Vorschaubild", "Zeigt gleich ein Bild aus dem neuen Clip.", 380, 116, true, true, false, 160, 70, double.MaxValue, 0, 60, Picture),
        new("lade", "Seiten-Lasche", "Eine Lasche klebt am Rand und schiebt sich raus.", 250, 64, true, false, true, 0, 0, 0.45, 0.35, 60, Tab),
        new("klappe", "Filmklappe", "Klappt zu, und Clippy ploppt auf der Tafel auf.", 150, 156, false, false, false, 0, 0, 1.45, 0.3, 60, Clapper),
        new("blende", "Blende", "Die Kamera-Blende geht zu und wieder auf, dahinter guckt Clippy raus.", 124, 124, false, false, false, 0, 0, 1.45, 0.25, 60, Iris),
        new("glitch", "Glitch", "Logo und Text zucken digital ins Bild.", 300, 88, true, false, false, 60, 0, 0.55, 0.3, 30, Glitch),
        new("klammer", "Büroklammer", "Clippys Klammer zeichnet sich in einem Strich.", 84, 112, false, false, false, 0, 0, 1.25, 0.4, 60, Paperclip),
        new("miniwolf", "Mini-Wolf", "Der Clippy-Kopf ploppt kurz auf und nickt.", 116, 116, false, false, false, 20, 20, 1.2, 0.25, 60, MiniWolf),
    ];

    /// <summary>Unbekannt (z.B. aus einer neueren Version) = das erste.</summary>
    public static ToastDesign Find(string? id) => All.FirstOrDefault(d => d.Id == id) ?? All[0];

    // ---------- Bewegung ----------

    private const double Tau = Math.PI * 2;

    private static double Limit(double v, double min = 0, double max = 1) => Math.Max(min, Math.Min(max, v));

    /// <summary>Fortschritt 0…1 eines Abschnitts, der bei start beginnt und length dauert.</summary>
    private static double Part(double t, double start, double length) => Limit((t - start) / Math.Max(length, 0.001));

    private static double EaseOut(double x) => 1 - Math.Pow(1 - x, 3);

    private static double EaseIn(double x) => x * x * x;

    private static double Ease(double x) => x < 0.5 ? 4 * x * x * x : 1 - Math.Pow(-2 * x + 2, 3) / 2;

    /// <summary>Schießt kurz übers Ziel hinaus und federt zurück.</summary>
    private static double Bounce(double x, double s) => 1 + (s + 1) * Math.Pow(x - 1, 3) + s * Math.Pow(x - 1, 2);

    private static double Mix(double a, double b, double k) => a + (b - a) * k;

    /// <summary>Rein, stehen, raus (0…1).</summary>
    private static double Envelope(double t, double d, double fadeIn, double fadeOut) =>
        Math.Min(EaseOut(Part(t, 0, fadeIn)), 1 - EaseIn(Part(t, d - fadeOut, fadeOut)));

    /// <summary>Zufall, der für dieselbe Zahl immer gleich ist.</summary>
    private static double Noise(double i)
    {
        var s = Math.Sin(i * 127.1 + 311.7) * 43758.5453;
        return s - Math.Floor(s);
    }

    /// <summary>Nicken, das ausklingt.</summary>
    private static double Nod(double k) => Math.Sin(k * Tau * 1.5) * (1 - k);

    private static uint Fade(uint color, double alpha) => (uint)Math.Round(Limit(alpha) * 255) << 24 | (color & 0xFFFFFF);

    private static void SlideIn(ToastCanvas c, ToastScene s, double k, double x, double y) =>
        c.Translate(s.SideX * (1 - k) * x, s.SideX != 0 ? 0 : s.SideY * (1 - k) * y);

    private static ToastPath Round(double x, double y, double w, double h, double r) => new ToastPath().Round(x, y, w, h, r);

    private static void Wolf(ToastCanvas c, ToastScene s, double x, double y, double size)
    {
        if (s.Wolf is not null)
        {
            c.Image(s.Wolf, x, y, size);
        }
    }

    // ---------- Designs ----------

    private static void Neon(ToastCanvas c, double t, double d, ToastScene s)
    {
        var e = Envelope(t, d, 0.45, 0.35);
        c.Alpha *= Limit(e * 1.6);
        SlideIn(c, s, e, 90, 50);
        using var body = Round(4, 4, 342, 74, 18);
        c.Shadow(20, Fade(s.A, 0.55), 0);
        c.Fill(body, Glass);
        c.NoShadow();
        using (var edge = Round(5, 5, 340, 72, 17))
        {
            c.Stroke(edge, Paint.Line(4, 0, 346, 0, s.B, s.A), 2);
        }

        var shine = Part(t, 0.3, 1.1);
        if (shine is > 0 and < 1)
        {
            var x = Mix(-90, 400, Ease(shine));
            c.Save();
            // Schräger Streifen, senkrecht zum Verlauf (100 breit, 30 tief)
            using (var strip = Band(x - 50, 0, x + 50, 30, 200))
            {
                c.Clip(strip);
                c.Fill(body, Paint.Line3(x - 50, 0, x + 50, 30, 0x00FFFFFF, 0x33FFFFFF, 0x00FFFFFF));
            }

            c.Restore();
        }

        c.At(44, 41, Bounce(Part(t, 0.12, 0.4), 2), 0, () => Wolf(c, s, 0, 0, 56));
        c.Text(s.Text, 82, s.Sub.Length > 0 ? 31 : 41, 20, 700, White, maxWidth: 250);
        c.Text(s.Sub, 82, 55, 15, 500, 0xB8FFFFFF, maxWidth: 250);
    }

    /// <summary>Der Streifen zwischen zwei Punkten, quer dazu so lang wie angegeben (in beide Richtungen).</summary>
    private static ToastPath Band(double x0, double y0, double x1, double y1, double length)
    {
        var l = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        var nx = -(y1 - y0) / l * length;
        var ny = (x1 - x0) / l * length;
        return new ToastPath().Move(x0 + nx, y0 + ny).Line(x0 - nx, y0 - ny).Line(x1 - nx, y1 - ny).Line(x1 + nx, y1 + ny).Close();
    }

    private static void Picture(ToastCanvas c, double t, double d, ToastScene s)
    {
        var e = Envelope(t, d, 0.5, 0.35);
        c.Alpha *= Limit(e * 1.5);
        SlideIn(c, s, e, 160, 70);
        using (var body = Round(4, 4, 372, 108, 16))
        using (var edge = Round(4.75, 4.75, 370.5, 106.5, 15.25))
        {
            c.Shadow(18, 0x8C000000, 4);
            c.Fill(body, 0xE60F0C13);
            c.NoShadow();
            c.Stroke(edge, 0x29FFFFFF, 1.5);
        }

        using (var frame = Round(12, 12, 164, 92, 10))
        {
            if (s.Shot is not null)
            {
                c.FillImage(frame, s.Shot, 12, 12, 164, 92);
            }
            else
            {
                c.Fill(frame, Paint.Line(12, 12, 176, 104, s.B, s.A));
                Wolf(c, s, 94, 58, 64);
            }

            var flash = 1 - EaseOut(Part(t, 0.35, 0.5));
            if (t > 0.35 && flash > 0)
            {
                c.Fill(frame, Fade(White, flash));
            }
        }

        if (s.ClipLength.Length > 0)
        {
            var w = 18 + s.ClipLength.Length * 7;
            using var badge = Round(170 - w, 80, w, 20, 6);
            c.Fill(badge, 0xBF000000);
            c.Text(s.ClipLength, 170 - w / 2.0, 90.5, 13, 650, White, centered: true);
        }

        c.Text(s.Text, 192, s.Sub.Length > 0 ? 38 : 48, 19, 700, White, maxWidth: 172);
        c.Text(s.Sub, 192, 62, 14, 500, 0xB3FFFFFF, maxWidth: 172);
        using (var line = Round(192, 88, 166, 4, 2))
        {
            c.Fill(line, 0x29FFFFFF);
        }

        var left = 166 * (1 - Part(t, 0.4, d - 0.7));
        if (left > 0.5)
        {
            using var rest = Round(192, 88, left, 4, 2);
            c.Fill(rest, s.A);
        }
    }

    private static void Tab(ToastCanvas c, double t, double d, ToastScene s)
    {
        var k = Math.Min(Bounce(Part(t, 0, 0.45), 1.1), 1 - EaseIn(Part(t, d - 0.35, 0.35)));
        var right = s.SideX >= 0;
        var middle = s.SideX == 0;
        if (middle)
        {
            c.Translate(0, s.SideY * (1 - k) * 70);
        }
        else
        {
            c.Translate((right ? 1 : -1) * (1 - k) * 260, 0);
        }

        // Am Rand etwas breiter: beim Überschwingen wäre dort sonst kurz eine Lücke
        const double more = 14;
        using (var body = middle ? Round(0, 4, 250, 56, 14)
                   : right ? new ToastPath().Round(0, 4, 250 + more, 56, 16, 0, 0, 16)
                   : new ToastPath().Round(-more, 4, 250 + more, 56, 0, 16, 16, 0))
        {
            c.Shadow(16, 0x8C000000, 4);
            c.Fill(body, 0xF00F0C13);
            c.NoShadow();
        }

        if (!middle)
        {
            using var stripe = new ToastPath().Box(right ? 244 : -more, 4, 6 + more, 56);
            c.Fill(stripe, Paint.Line(0, 4, 0, 60, s.A, s.B));
        }

        Wolf(c, s, right ? 34 : 42, 32, 40);
        c.Text(s.Text, right ? 64 : 72, 32, 18, 700, White, maxWidth: 170);
    }

    private static void Clapper(ToastCanvas c, double t, double d, ToastScene s)
    {
        var hit = Part(t, 0.42, 0.12);
        var shake = Part(t, 0.54, 0.3);
        c.Alpha *= Envelope(t, d, 0.22, 0.3);
        c.Translate(0, 18 + Math.Sin(shake * Tau * 2) * 4 * (1 - shake));
        using (var board = Round(20, 56, 110, 72, 8))
        {
            c.Shadow(16, 0x8C000000, 4);
            c.Fill(board, 0xFF17141C);
            c.NoShadow();
            c.Stroke(board, 0xBFFFFFFF, 2);
        }

        c.Save();
        c.Translate(20, 57);
        c.Rotate(Mix(-0.55, 0, EaseIn(hit)));
        using (var bar = Round(0, -20, 110, 20, 4))
        {
            c.Fill(bar, 0xFF17141C);
            c.Save();
            c.Clip(bar);
            for (var i = -1; i < 6; i++)
            {
                using var stripe = new ToastPath().Move(i * 24, 0).Line(i * 24 + 12, 0).Line(i * 24 + 24, -20).Line(i * 24 + 12, -20).Close();
                c.Fill(stripe, White);
            }

            c.Restore();
            c.Stroke(bar, 0xBFFFFFFF, 2);
        }

        c.Restore();
        var spark = Part(t, 0.54, 0.35);
        if (spark is > 0 and < 1)
        {
            for (var i = 0; i < 5; i++)
            {
                var g = -1.2 + i * 0.45;
                var far = 8 + 14 * EaseOut(spark);
                using var ray = new ToastPath().Move(130 + Math.Cos(g) * 6, 44 + Math.Sin(g) * 6).Line(130 + Math.Cos(g) * far, 44 + Math.Sin(g) * far);
                c.Stroke(ray, Fade(s.A, 1 - spark), 4, round: true);
            }
        }

        if (t <= 0.5)
        {
            return;
        }

        var pop = Bounce(Part(t, 0.5, 0.32), 1.5);
        using (var inner = Round(22, 58, 106, 68, 6))
        {
            c.Glow(inner, 75, 92, 56, Fade(s.A, 0.75 * Limit(pop)), Fade(s.A, 0));
        }

        c.At(75, 93, Limit(pop, 0, 1.25), Nod(Part(t, 0.85, 0.6)) * 0.12, () => Wolf(c, s, 0, 0, 64));
    }

    private static void Iris(ToastCanvas c, double t, double d, ToastScene s)
    {
        var e = Envelope(t, d, 0.2, 0.25);
        var close = Math.Min(Ease(Part(t, 0.1, 0.32)), 1 - Ease(Part(t, 0.52, 0.36)));
        var r = Mix(t > 0.5 ? 39 : 31, 2, close);
        c.Alpha *= e;
        c.At(62, 62, Mix(0.85, 1, e), 0, () =>
        {
            using (var body = new ToastPath().Circle(0, 0, 52))
            {
                c.Shadow(16, 0x8C000000, 4);
                c.Fill(body, 0xFF121016);
                c.NoShadow();
            }

            c.Save();
            using (var hole = new ToastPath().Circle(0, 0, 47.5))
            {
                // Der Rand liegt unter dem hellen Ring
                c.Clip(hole);
                if (t > 0.47)
                {
                    c.Fill(hole, s.B);
                    c.Glow(hole, 0, 0, 47.5, s.A, s.B);
                    c.At(0, 1, Mix(0.7, 1, Bounce(Part(t, 0.55, 0.4), 2)), Nod(Part(t, 0.85, 0.6)) * 0.13, () => Wolf(c, s, 0, 0, 66));
                }
                else
                {
                    c.Fill(hole, 0xFF3A3442);
                }

                for (var i = 0; i < 7; i++)
                {
                    var g = i * Tau / 7 + close * 1.1;
                    var g2 = g + Tau / 7;
                    using var blade = new ToastPath()
                        .Move(Math.Cos(g) * r, Math.Sin(g) * r)
                        .Line(Math.Cos(g2) * r, Math.Sin(g2) * r)
                        .Line(Math.Cos(g2 + 0.9) * 80, Math.Sin(g2 + 0.9) * 80)
                        .Line(Math.Cos(g + 0.9) * 80, Math.Sin(g + 0.9) * 80)
                        .Close();
                    c.Fill(blade, Metal(0.17 + 0.11 * Math.Abs(Math.Sin(g + 0.6))));
                    c.Stroke(blade, 0xA6000000, 1.3);
                }
            }

            c.Restore();
            using var ring = new ToastPath().Circle(0, 0, 49);
            c.Stroke(ring, Paint.Line(-51, -51, 51, 51, 0xD9FFFFFF, 0x40FFFFFF), 4);
        });
    }

    /// <summary>Kühles Grau mit einem Hauch Violett (hsl 265°, 9 %).</summary>
    private static uint Metal(double light)
    {
        var c = 0.09 * light;
        uint Channel(double v) => (uint)Math.Round(Limit(v) * 255);
        return 0xFF000000 | Channel(light - c * 0.17) << 16 | Channel(light - c) << 8 | Channel(light + c);
    }

    private static void Glitch(ToastCanvas c, double t, double d, ToastScene s)
    {
        var near = Math.Max(1 - Part(t, 0.05, 0.5), Part(t, d - 0.3, 0.3));
        var f = Math.Floor(t * 20);
        c.Alpha *= Envelope(t, d, 0.06, 0.08);
        void Body(uint color, bool wolf)
        {
            // Schatten nur unter dem Hauptbild, die farbigen Ränder liegen direkt daneben
            c.Shadow(8, wolf ? 0xE6000000 : 0, 1);
            if (wolf)
            {
                Wolf(c, s, 44, 44, 66);
            }

            c.Text(s.Text, 86, 45, 25, 800, color, maxWidth: 208);
        }

        if (near <= 0.02)
        {
            // Steht still: am Stück zeichnen
            Body(White, true);
            c.NoShadow();
            return;
        }

        for (var i = 0; i < 8; i++)
        {
            c.Save();
            using (var strip = new ToastPath().Box(-60, i * 11, 420, 11.3))
            {
                c.Clip(strip);
            }

            c.Translate(near * (Noise(f * 9 + i) - 0.5) * 70, 0);
            c.Save();
            c.Translate(-5 * near - 1, 0);
            Body(s.B, false);
            c.Translate(10 * near + 2, 0);
            Body(s.A, false);
            c.Restore();
            Body(White, true);
            c.Restore();
        }

        c.NoShadow();
        for (var i = 0; i < 5 * near; i++)
        {
            using var bit = new ToastPath().Box(Noise(f + i * 3) * 250, Noise(f * 5 + i) * 84, Math.Max(1, 60 * Noise(f + i)), 4);
            c.Fill(bit, i % 2 == 1 ? s.A : s.B);
        }
    }

    private static void Paperclip(ToastCanvas c, double t, double d, ToastScene s)
    {
        var drawn = Ease(Part(t, 0, 0.75));
        var gone = EaseIn(Part(t, d - 0.4, 0.4));
        var swing = Part(t, 0.75, 0.5);
        c.At(42, 56, 1, -0.22 + 0.1 * Math.Sin(swing * Tau) * (1 - swing), () =>
        {
            using var clip = ClipLine(gone, drawn);
            if (clip is null)
            {
                return;
            }

            c.Stroke(clip, 0xBF0A080E, 12, round: true);
            c.Shadow(14, s.A, 0);
            c.Stroke(clip, Paint.Line(0, -46, 0, 46, White, s.A), 6, round: true);
            c.NoShadow();
        });
    }

    /// <summary>Die Büroklammer als ein Strich, nur der Teil zwischen from und to (0…1).</summary>
    private static ToastPath? ClipLine(double from, double to)
    {
        if (to - from < 0.004)
        {
            return null;
        }

        var length = ClipShape[^1].At;
        var path = new ToastPath();
        var started = false;
        void Add(double x, double y)
        {
            if (started)
            {
                path.Line(x, y);
            }
            else
            {
                path.Move(x, y);
                started = true;
            }
        }

        for (var i = 1; i < ClipShape.Count; i++)
        {
            var (x0, y0, a) = ClipShape[i - 1];
            var (x1, y1, b) = ClipShape[i];
            var start = Math.Max(a, from * length);
            var end = Math.Min(b, to * length);
            if (end <= start)
            {
                continue;
            }

            if (!started)
            {
                Add(Mix(x0, x1, (start - a) / (b - a)), Mix(y0, y1, (start - a) / (b - a)));
            }

            Add(Mix(x0, x1, (end - a) / (b - a)), Mix(y0, y1, (end - a) / (b - a)));
        }

        return path;
    }

    private static readonly IReadOnlyList<(double X, double Y, double At)> ClipShape = BuildClip();

    private static List<(double X, double Y, double At)> BuildClip()
    {
        var points = new List<(double X, double Y, double At)>();
        void Add(double x, double y)
        {
            var at = points.Count == 0 ? 0 : points[^1].At + Math.Sqrt(Math.Pow(x - points[^1].X, 2) + Math.Pow(y - points[^1].Y, 2));
            points.Add((x, y, at));
        }

        void Arc(double x, double y, double r, double start, double end)
        {
            for (var i = 1; i <= 24; i++)
            {
                var g = Mix(start, end, i / 24.0);
                Add(x + Math.Cos(g) * r, y + Math.Sin(g) * r);
            }
        }

        Add(17, -20);
        Add(17, 22);
        Arc(0, 22, 17, 0, Math.PI);
        Add(-17, -26);
        Arc(-3, -26, 14, Math.PI, Tau);
        Add(11, 18);
        Arc(1, 18, 10, 0, Math.PI);
        Add(-9, -16);
        return points;
    }

    private static void MiniWolf(ToastCanvas c, double t, double d, ToastScene s)
    {
        var pop = Bounce(Part(t, 0, 0.4), 2.4) * (1 - EaseIn(Part(t, d - 0.25, 0.25)));
        c.Shadow(14, 0x8C000000, 4);
        c.At(58, 60, Limit(pop, 0, 1.3), Nod(Part(t, 0.5, 0.7)) * 0.16, () => Wolf(c, s, 0, 0, 96));
        c.NoShadow();
    }
}
