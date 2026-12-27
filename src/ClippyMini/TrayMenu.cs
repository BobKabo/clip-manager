using ClipManager.Core.Toast;
using static ClippyMini.Win32;

namespace ClippyMini;

/// <summary>Eine Zeile im Menü am Symbol neben der Uhr.</summary>
/// <param name="Command">0 = Trennlinie.</param>
/// <param name="On">Schalter an/aus, null = normaler Eintrag. Bei Schaltern bleibt das Menü offen.</param>
internal sealed record TrayItem(int Command, TrayIconKind Icon = TrayIconKind.None, string Text = "", bool? On = null, bool Enabled = true, bool Main = false);

internal enum TrayIconKind
{
    None, Open, Clip, Pause, Resume, Test, Toast, Power, Quit,
}

/// <summary>
/// Das Menü am Symbol neben der Uhr, im Aussehen von Clippy statt dem grauen von Windows. Gezeichnet wie die Einblendungen, geladen nur,
/// solange es offen ist. Geht zu, sobald man woanders hinklickt. Tasten: Pfeile, Eingabe, Leertaste, Esc.
/// </summary>
internal sealed unsafe class TrayMenu : IDisposable
{
    public const string ClassName = "ClippyMiniMenue";

    private const double MenuWidth = 268, Shadow = 18, HeadHeight = 58, RowHeight = 36, MainHeight = 40, LineHeight = 11, Edge = 7;
    private const uint White = 0xFFF4F2F6, Grey = 0xFFA9A4B0;
    private const nuint TimerFade = 1, TimerOutside = 2;
    private const int FadeSteps = 7;

    private readonly Action<int> _run;
    private readonly Func<(IReadOnlyList<TrayItem> Items, string Status, uint Dot)> _content;
    private readonly uint _accent;
    private readonly double _scale;
    private readonly Point _at;
    private readonly Rect _work;
    private ToastGraphics? _graphics;
    private ToastImage? _wolf;
    private ToastCanvas? _canvas;
    private IntPtr _hwnd, _dc, _bitmap, _oldBitmap;
    private IReadOnlyList<TrayItem> _items = [];
    private string _status = "";
    private uint _dot;
    private int _hover = -1, _fade;
    private bool _tracking, _front;
    private long _opened;
    private Point _place, _mouse;

    /// <summary>Gerade offen, sonst null.</summary>
    public static TrayMenu? Current { get; private set; }

    /// <param name="content">Wird nach jedem Schalter neu gefragt.</param>
    /// <param name="run">Bekommt den gewählten Befehl. Das Menü ist dann schon zu (außer bei Schaltern).</param>
    public TrayMenu(uint accent, Func<ToastImage> wolf, Func<(IReadOnlyList<TrayItem> Items, string Status, uint Dot)> content, Action<int> run)
    {
        Current?.Dispose();
        (_accent, _content, _run) = (accent, content, run);
        Point at;
        GetCursorPos(&at);
        (_at, _mouse) = (at, at);
        var monitor = MonitorFromPoint(at, 2);
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        GetMonitorInfoW(monitor, &info);
        _work = info.Work;
        uint dpi, dpiY;
        _scale = GetDpiForMonitor(monitor, 0, &dpi, &dpiY) == 0 && dpi > 0 ? dpi / 96.0 : 1;
        try
        {
            _graphics = new ToastGraphics();
            _wolf = wolf();
            Current = this;
            Refresh();
            ShowWindow(_hwnd, 8);

            // Nur das vorderste Fenster erfährt, dass man woanders hinklickt. Lässt Windows uns nicht nach vorne, sehen wir selbst nach,
            // sonst ginge das Menü gleich wieder zu oder nie mehr
            _opened = Environment.TickCount64;
            SetForegroundWindow(_hwnd);
            _front = GetForegroundWindow() == _hwnd;
            SetTimer(_hwnd, TimerFade, 15, IntPtr.Zero);
            if (!_front)
            {
                SetTimer(_hwnd, TimerOutside, 50, IntPtr.Zero);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Stand der Aufnahme oder ein Schalter hat sich geändert.</summary>
    public void Refresh()
    {
        (_items, _status, _dot) = _content();
        var height = HeadHeight + _items.Sum(HeightOf) + Edge;
        var (w, h) = ((int)Math.Ceiling((MenuWidth + 2 * Shadow) * _scale), (int)Math.Ceiling((height + 2 * Shadow) * _scale));
        if (_canvas is null || _canvas.Width != w || _canvas.Height != h)
        {
            FreeCanvas();
            CreateCanvas(w, h);
        }

        // Wie bei Windows: Das Menü geht von der Maus aus nach links oben auf, wenn da Platz ist
        var edge = (int)(Shadow * _scale);
        _place.X = Math.Clamp(_at.X - w + edge, _work.Left - edge, Math.Max(_work.Left - edge, _work.Right - w + edge));
        _place.Y = Math.Clamp(_at.Y - h + edge, _work.Top - edge, Math.Max(_work.Top - edge, _work.Bottom - h + edge));
        if (_hwnd == IntPtr.Zero)
        {
            // LAYERED, TOPMOST, TOOLWINDOW
            _hwnd = CreateWindowExW(0x80000 | 0x8 | 0x80, ClassName, "Clippy", 0x80000000, _place.X, _place.Y, w, h, IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        }

        Draw();
    }

    private void CreateCanvas(int w, int h)
    {
        var info = new BitmapInfoHeader { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
        void* bits;
        _dc = CreateCompatibleDC(IntPtr.Zero);
        _bitmap = CreateDIBSection(_dc, &info, 0, &bits, IntPtr.Zero, 0);
        if (_bitmap == IntPtr.Zero)
        {
            throw new OutOfMemoryException();
        }

        _oldBitmap = SelectObject(_dc, _bitmap);
        _canvas = new ToastCanvas(w, h, (IntPtr)bits) { Unit = _scale };
    }

    private void FreeCanvas()
    {
        _canvas?.Dispose();
        _canvas = null;
        if (_dc != IntPtr.Zero)
        {
            if (_bitmap != IntPtr.Zero)
            {
                SelectObject(_dc, _oldBitmap);
                DeleteObject(_bitmap);
            }

            DeleteDC(_dc);
            (_dc, _bitmap) = (IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static double HeightOf(TrayItem item) => item.Command == 0 ? LineHeight : item.Main ? MainHeight + 4 : RowHeight;

    // ---------- Zeichnen ----------

    private void Draw()
    {
        if (_canvas is not { } c || _hwnd == IntPtr.Zero)
        {
            return;
        }

        c.Clear();
        c.Scale(_scale, _scale);
        c.Translate(Shadow, Shadow);
        var height = HeadHeight + _items.Sum(HeightOf) + Edge;
        using (var frame = new ToastPath().Round(0, 0, MenuWidth, height, 13))
        {
            c.Shadow(16, 0x90000000, 4);
            c.Fill(frame, Paint.Line(0, 0, 0, height, 0xFF2A2430, 0xFF1B171F));
            c.NoShadow();
            c.Stroke(frame, 0x30FFFFFF, 1);
        }

        c.Image(_wolf!, 30, 30, 30);
        c.Text("Clippy", 54, 21, 14.5, 650, White);
        using (var dot = new ToastPath().Circle(58, 40, 3.6))
        {
            c.Fill(dot, _dot);
        }

        c.Text(_status, 68, 39.5, 12, 400, Grey, maxWidth: MenuWidth - 80);

        var y = HeadHeight;
        for (var i = 0; i < _items.Count; i++)
        {
            DrawItem(c, _items[i], y, i == _hover);
            y += HeightOf(_items[i]);
        }

        c.Flush();
        Show();
    }

    private void DrawItem(ToastCanvas c, TrayItem item, double y, bool hover)
    {
        if (item.Command == 0)
        {
            using var line = new ToastPath().Box(16, y + LineHeight / 2, MenuWidth - 32, 1);
            c.Fill(line, 0x24FFFFFF);
            return;
        }

        var h = item.Main ? MainHeight : RowHeight;
        var ink = item.Enabled ? White : 0xFF77727D;
        using (var back = new ToastPath().Round(Edge, y + 1, MenuWidth - 2 * Edge, h - 2, 8))
        {
            if (item is { Main: true, Enabled: true })
            {
                c.Fill(back, hover ? Mix(_accent, 0xFFFFFFFF, 0.14) : _accent);
                ink = IsLight(_accent) ? 0xFF17131A : 0xFFFFFFFF;
            }
            else if (item.Main || (hover && item.Enabled))
            {
                c.Fill(back, hover && item.Enabled ? 0x26FFFFFFu : 0x12FFFFFFu);
            }
        }

        var middle = y + h / 2;
        c.Save();
        c.Translate(20, middle - 9);
        DrawIcon(c, item.Icon, item.Icon == TrayIconKind.Quit && hover ? 0xFFFF6B70 : ink);
        c.Restore();
        c.Text(item.Text, 50, middle, 13.5, item.Main ? 650 : 400, ink, maxWidth: MenuWidth - 50 - (item.On is null ? 16 : 58));
        if (item.On is { } on)
        {
            var x = MenuWidth - 16 - 34;
            using var track = new ToastPath().Round(x, middle - 9, 34, 18, 9);
            using var knob = new ToastPath().Circle(on ? x + 25 : x + 9, middle, 6);
            if (on)
            {
                c.Fill(track, _accent);
            }
            else
            {
                c.Stroke(track, 0x80FFFFFF, 1.3);
            }

            c.Fill(knob, on ? (IsLight(_accent) ? 0xFF17131A : 0xFFFFFFFF) : 0xB0FFFFFF);
        }
    }

    /// <summary>Die Symbole sind gezeichnet (18 × 18), so sehen sie auf jedem Windows gleich aus.</summary>
    private static void DrawIcon(ToastCanvas c, TrayIconKind icon, uint ink)
    {
        const double Pen = 1.6;
        using var path = new ToastPath();
        switch (icon)
        {
            case TrayIconKind.Open: // Fenster
                path.Round(1.5, 2.5, 15, 13, 3).Move(1.5, 6.5).Line(16.5, 6.5);
                break;
            case TrayIconKind.Clip: // In die Ablage speichern
                path.Move(9, 1.5).Line(9, 11).Move(5, 7.2).Line(9, 11.2).Line(13, 7.2).Move(1.8, 11.5).Line(1.8, 15).Line(3.2, 16.4).Line(14.8, 16.4).Line(16.2, 15).Line(16.2, 11.5);
                break;
            case TrayIconKind.Pause:
                path.Round(3.5, 2.5, 3.6, 13, 1.6).Round(10.9, 2.5, 3.6, 13, 1.6);
                break;
            case TrayIconKind.Resume:
                path.Move(4.5, 2.6).Line(15, 9).Line(4.5, 15.4).Close();
                break;
            case TrayIconKind.Test: // Funkeln
                Star(path, 7.2, 10, 6.6);
                Star(path, 14.6, 3.8, 3);
                break;
            case TrayIconKind.Toast: // Monitor mit Meldung in der Ecke
                path.Round(1.5, 2.5, 15, 10.5, 2.5).Move(6, 16).Line(12, 16).Move(10, 6).Line(13.4, 6);
                break;
            case TrayIconKind.Power:
                path.Move(9, 1.6).Line(9, 8);
                for (var i = 0; i <= 24; i++)
                {
                    var angle = (-52 + i * 284 / 24.0) * Math.PI / 180;
                    var (x, y) = (9 + 6.8 * Math.Cos(angle), 9.4 + 6.8 * Math.Sin(angle));
                    _ = i == 0 ? path.Move(x, y) : path.Line(x, y);
                }

                break;
            case TrayIconKind.Quit:
                path.Move(4, 4).Line(14, 14).Move(14, 4).Line(4, 14);
                break;
        }

        c.Stroke(path, ink, Pen, round: true);
    }

    private static void Star(ToastPath path, double x, double y, double r)
    {
        for (var i = 0; i < 8; i++)
        {
            var angle = i * Math.PI / 4 - Math.PI / 2;
            var length = i % 2 == 0 ? r : r * 0.36;
            var (px, py) = (x + length * Math.Cos(angle), y + length * Math.Sin(angle));
            _ = i == 0 ? path.Move(px, py) : path.Line(px, py);
        }

        path.Close();
    }

    private static uint Mix(uint a, uint b, double t)
    {
        uint Channel(int shift) => (uint)Math.Round((a >> shift & 255) * (1 - t) + (b >> shift & 255) * t) << shift;
        return 0xFF000000 | Channel(16) | Channel(8) | Channel(0);
    }

    private static bool IsLight(uint c) => 0.299 * (c >> 16 & 255) + 0.587 * (c >> 8 & 255) + 0.114 * (c & 255) > 160;

    private void Show()
    {
        // Rutscht beim Aufgehen ein kleines Stück nach oben und blendet ein
        var t = Math.Min(1, (_fade + 1) / (double)FadeSteps);
        var pos = new Point { X = _place.X, Y = _place.Y + (int)Math.Round((1 - t) * (1 - t) * 10 * _scale) };
        var size = new Size { W = _canvas!.Width, H = _canvas.Height };
        var zero = default(Point);
        var blend = new BlendFunction { Alpha = (byte)Math.Round(255 * t), Format = 1 };
        UpdateLayeredWindow(_hwnd, IntPtr.Zero, &pos, &size, _dc, &zero, 0, &blend, 2);
    }

    // ---------- Bedienung ----------

    private int ItemAt(IntPtr l)
    {
        var x = (short)((long)l & 0xFFFF) / _scale - Shadow;
        var y = (short)((long)l >> 16 & 0xFFFF) / _scale - Shadow - HeadHeight;
        if (x < Edge || x > MenuWidth - Edge)
        {
            return -1;
        }

        for (var i = 0; i < _items.Count; i++)
        {
            if (y >= 0 && y < HeightOf(_items[i]))
            {
                return _items[i] is { Command: not 0, Enabled: true } ? i : -1;
            }

            y -= HeightOf(_items[i]);
        }

        return -1;
    }

    private void Hover(int index)
    {
        if (index != _hover)
        {
            _hover = index;
            Draw();
        }
    }

    private void Step(int by)
    {
        for (var (i, tries) = (_hover < 0 && by < 0 ? 0 : _hover, 0); tries < _items.Count; tries++)
        {
            i = (i + by + _items.Count) % _items.Count;
            if (_items[i] is { Command: not 0, Enabled: true })
            {
                Hover(i);
                return;
            }
        }
    }

    private void Choose(int index)
    {
        if (index < 0 || index >= _items.Count)
        {
            return;
        }

        var item = _items[index];
        if (item.On is null)
        {
            Dispose();
            _run(item.Command);
            return;
        }

        _run(item.Command);
        if (Current == this)
        {
            Refresh();
        }
    }

    /// <summary>Nur solange das Menü nicht das vorderste Fenster ist: Wurde woanders hingeklickt?</summary>
    private void CheckOutside()
    {
        if (GetForegroundWindow() == _hwnd)
        {
            _front = true;
            KillTimer(_hwnd, TimerOutside);
            return;
        }

        if (GetAsyncKeyState(1) >= 0 && GetAsyncKeyState(2) >= 0)
        {
            return;
        }

        Point at;
        GetCursorPos(&at);
        var edge = Shadow * _scale;
        if (at.X < _place.X + edge || at.X >= _place.X + _canvas!.Width - edge || at.Y < _place.Y + edge || at.Y >= _place.Y + _canvas.Height - edge)
        {
            Dispose();
        }
    }

    /// <returns>true = erledigt.</returns>
    public bool Handle(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        if (hwnd != _hwnd)
        {
            return false;
        }

        switch (msg)
        {
            case WmTimer when (nuint)w == TimerOutside:
                CheckOutside();
                return true;
            case WmTimer:
                if (++_fade >= FadeSteps)
                {
                    KillTimer(_hwnd, TimerFade);
                }

                Show();
                return true;
            case WmMouseMove:
                if (!_tracking)
                {
                    var track = new TrackMouse { Size = (uint)sizeof(TrackMouse), Flags = 2, Hwnd = _hwnd };
                    _tracking = TrackMouseEvent(&track) != 0;
                }

                // Windows meldet das auch, wenn sich nur das Fenster ändert. Dann zählt weiter die Taste
                Point mouse;
                GetCursorPos(&mouse);
                if (mouse.X != _mouse.X || mouse.Y != _mouse.Y)
                {
                    _mouse = mouse;
                    Hover(ItemAt(l));
                }

                return true;
            case WmMouseLeave:
                _tracking = false;
                Hover(-1);
                return true;
            case WmLButtonUp:
                Choose(ItemAt(l));
                return true;
            case WmKeyDown:
                switch ((int)w)
                {
                    case 0x1B:
                        Dispose();
                        break;
                    case 0x26:
                        Step(-1);
                        break;
                    case 0x28 or 0x09:
                        Step(1);
                        break;
                    case 0x0D or 0x20:
                        Choose(_hover);
                        break;
                }

                return true;
            case WmActivate when ((long)w & 0xFFFF) == 0 && _front:
                if (Environment.TickCount64 - _opened > 400)
                {
                    Dispose();
                    return true;
                }

                // So schnell klickt niemand weg: Da hat sich beim Aufgehen ein anderes Programm vorgedrängelt
                _front = false;
                SetTimer(_hwnd, TimerOutside, 50, IntPtr.Zero);
                return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (Current == this)
        {
            Current = null;
        }

        var hwnd = _hwnd;
        _hwnd = IntPtr.Zero;
        if (hwnd != IntPtr.Zero)
        {
            DestroyWindow(hwnd);
        }

        FreeCanvas();
        _wolf?.Dispose();
        _wolf = null;
        _graphics?.Dispose();
        _graphics = null;
    }
}
