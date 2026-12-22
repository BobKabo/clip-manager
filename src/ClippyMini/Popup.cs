using ClipManager.Core.Toast;
using static ClippyMini.Win32;

namespace ClippyMini;

/// <summary>
/// Das Fenster einer Einblendung auf einem Monitor. Durchklickbar und nie das aktive Fenster: Das Spiel behält Maus
/// und Tastatur, und OBS („Beliebige Vollbildanwendung“ nimmt das aktive Fenster) bleibt beim Spiel.
/// </summary>
internal sealed unsafe class Popup : IDisposable
{
    public const string ClassName = "ClippyMiniEinblendung";
    private const uint ExStyle = 0x80000 | 0x20 | 0x8000000 | 0x8 | 0x80; // LAYERED, TRANSPARENT, NOACTIVATE, TOPMOST, TOOLWINDOW

    private readonly ToastRenderer _renderer;
    private readonly IntPtr _hwnd, _dc, _bitmap, _oldBitmap;
    private bool _shown, _freed;

    public Popup(ToastConfig config, ToastRect monitor, ToastScene scene)
    {
        var layout = ToastLayout.Compute(config, ToastDesigns.Find(config.Design), monitor);
        var info = new BitmapInfoHeader
        {
            Size = 40,
            Width = (int)layout.Window.W,
            Height = -(int)layout.Window.H,
            Planes = 1,
            BitCount = 32,
        };
        void* bits;
        _dc = CreateCompatibleDC(IntPtr.Zero);
        _bitmap = CreateDIBSection(_dc, &info, 0, &bits, IntPtr.Zero, 0);
        if (_bitmap == IntPtr.Zero)
        {
            DeleteDC(_dc);
            throw new OutOfMemoryException();
        }

        _oldBitmap = SelectObject(_dc, _bitmap);
        try
        {
            _renderer = new ToastRenderer(config, layout, scene, (IntPtr)bits);
        }
        catch
        {
            SelectObject(_dc, _oldBitmap);
            DeleteObject(_bitmap);
            DeleteDC(_dc);
            throw;
        }

        _hwnd = CreateWindowExW(ExStyle, ClassName, null, 0x80000000, (int)layout.Window.X, (int)layout.Window.Y,
            (int)layout.Window.W, (int)layout.Window.H, IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        if (config.HideFromCapture)
        {
            SetWindowDisplayAffinity(_hwnd, 0x11);
        }
    }

    public ToastRenderer Renderer => _renderer;

    public void Draw(double seconds)
    {
        if (!_renderer.Draw(seconds))
        {
            return;
        }

        var w = _renderer.Layout.Window;
        var pos = new Point { X = (int)w.X, Y = (int)w.Y };
        var size = new Size { W = (int)w.W, H = (int)w.H };
        var zero = default(Point);
        var blend = new BlendFunction { Alpha = 255, Format = 1 };
        UpdateLayeredWindow(_hwnd, IntPtr.Zero, &pos, &size, _dc, &zero, 0, &blend, 2);
        if (!_shown)
        {
            _shown = true;
            ShowWindow(_hwnd, 8);
            BringToTop();
        }
    }

    /// <summary>Über andere „immer oben“-Fenster, ohne aktiv zu werden.</summary>
    public void BringToTop() => SetWindowPos(_hwnd, -1, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);

    /// <summary>Fürs stehende Symbol: Windows hat sein eigenes Bild vom Fenster, alles zum Zeichnen kann weg.</summary>
    public void FreeDrawing()
    {
        if (_freed)
        {
            return;
        }

        _freed = true;
        _renderer.Dispose();
        SelectObject(_dc, _oldBitmap);
        DeleteObject(_bitmap);
        DeleteDC(_dc);
    }

    public void Dispose()
    {
        DestroyWindow(_hwnd);
        FreeDrawing();
    }
}
