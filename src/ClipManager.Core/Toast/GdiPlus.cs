using System.Runtime.InteropServices;

namespace ClipManager.Core.Toast;

/// <summary>
/// Die wenigen GDI+-Funktionen (Teil von Windows), die die Einblendung braucht. Bewusst kein WPF, kein Direct2D und
/// kein System.Drawing: So bleibt das Mini-Programm klein, und GDI+ lässt sich nach jeder Animation wieder entladen.
/// </summary>
internal static unsafe class GdiPlus
{
    private const string Dll = "gdiplus.dll";

    public const int PixelFormat32bppPArgb = 0xE200B;
    public const int PixelFormat32bppArgb = 0x26200A;

    [StructLayout(LayoutKind.Sequential)]
    public struct StartupInput
    {
        public uint Version;
        public IntPtr DebugCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PointF
    {
        public float X, Y;

        public PointF(double x, double y)
        {
            X = (float)x;
            Y = (float)y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF
    {
        public float X, Y, W, H;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int X, Y, W, H;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapData
    {
        public uint Width, Height;
        public int Stride, Format;
        public IntPtr Scan0, Reserved;
    }

    [DllImport(Dll)] public static extern int GdiplusStartup(IntPtr* token, StartupInput* input, void* output);
    [DllImport(Dll)] public static extern void GdiplusShutdown(IntPtr token);

    [DllImport(Dll)] public static extern int GdipCreateBitmapFromScan0(int w, int h, int stride, int format, byte* scan0, IntPtr* bitmap);
    [DllImport(Dll)] public static extern int GdipCreateBitmapFromStream(IntPtr stream, IntPtr* bitmap);
    [DllImport(Dll)] public static extern int GdipGetImageWidth(IntPtr image, uint* w);
    [DllImport(Dll)] public static extern int GdipGetImageHeight(IntPtr image, uint* h);
    [DllImport(Dll)] public static extern int GdipDisposeImage(IntPtr image);
    [DllImport(Dll)] public static extern int GdipGetImageGraphicsContext(IntPtr image, IntPtr* graphics);
    [DllImport(Dll)] public static extern int GdipDeleteGraphics(IntPtr graphics);
    [DllImport(Dll)] public static extern int GdipSetSmoothingMode(IntPtr graphics, int mode);
    [DllImport(Dll)] public static extern int GdipSetPixelOffsetMode(IntPtr graphics, int mode);
    [DllImport(Dll)] public static extern int GdipSetInterpolationMode(IntPtr graphics, int mode);
    [DllImport(Dll)] public static extern int GdipSetTextRenderingHint(IntPtr graphics, int mode);
    [DllImport(Dll)] public static extern int GdipSetWorldTransform(IntPtr graphics, IntPtr matrix);
    [DllImport(Dll)] public static extern int GdipResetWorldTransform(IntPtr graphics);
    [DllImport(Dll)] public static extern int GdipSaveGraphics(IntPtr graphics, uint* state);
    [DllImport(Dll)] public static extern int GdipRestoreGraphics(IntPtr graphics, uint state);
    [DllImport(Dll)] public static extern int GdipSetClipPath(IntPtr graphics, IntPtr path, int combine);
    [DllImport(Dll)] public static extern int GdipFlush(IntPtr graphics, int intention);

    [DllImport(Dll)] public static extern int GdipCreateMatrix2(float a, float b, float c, float d, float e, float f, IntPtr* matrix);
    [DllImport(Dll)] public static extern int GdipSetMatrixElements(IntPtr matrix, float a, float b, float c, float d, float e, float f);
    [DllImport(Dll)] public static extern int GdipDeleteMatrix(IntPtr matrix);

    [DllImport(Dll)] public static extern int GdipCreatePath(int fillMode, IntPtr* path);
    [DllImport(Dll)] public static extern int GdipDeletePath(IntPtr path);
    [DllImport(Dll)] public static extern int GdipStartPathFigure(IntPtr path);
    [DllImport(Dll)] public static extern int GdipClosePathFigure(IntPtr path);
    [DllImport(Dll)] public static extern int GdipAddPathLine(IntPtr path, float x1, float y1, float x2, float y2);
    [DllImport(Dll)] public static extern int GdipAddPathString(IntPtr path, char* text, int length, IntPtr family, int style, float size, RectF* layout, IntPtr format);
    [DllImport(Dll)] public static extern int GdipAddPathArc(IntPtr path, float x, float y, float w, float h, float start, float sweep);
    [DllImport(Dll)] public static extern int GdipGetPathWorldBounds(IntPtr path, RectF* bounds, IntPtr matrix, IntPtr pen);

    [DllImport(Dll)] public static extern int GdipCreateSolidFill(uint argb, IntPtr* brush);
    [DllImport(Dll)] public static extern int GdipCreateLineBrush(PointF* a, PointF* b, uint c1, uint c2, int wrap, IntPtr* brush);
    [DllImport(Dll)] public static extern int GdipSetLinePresetBlend(IntPtr brush, uint* colors, float* positions, int count);
    [DllImport(Dll)] public static extern int GdipCreatePathGradientFromPath(IntPtr path, IntPtr* brush);
    [DllImport(Dll)] public static extern int GdipSetPathGradientCenterColor(IntPtr brush, uint argb);
    [DllImport(Dll)] public static extern int GdipSetPathGradientSurroundColorsWithCount(IntPtr brush, uint* argb, int* count);
    [DllImport(Dll)] public static extern int GdipCreateTextureIA(IntPtr image, IntPtr attributes, float x, float y, float w, float h, IntPtr* texture);
    [DllImport(Dll)] public static extern int GdipSetTextureTransform(IntPtr texture, IntPtr matrix);
    [DllImport(Dll)] public static extern int GdipDeleteBrush(IntPtr brush);
    [DllImport(Dll)] public static extern int GdipCreatePen2(IntPtr brush, float width, int unit, IntPtr* pen);
    [DllImport(Dll)] public static extern int GdipSetPenLineCap197819(IntPtr pen, int start, int end, int dash);
    [DllImport(Dll)] public static extern int GdipSetPenLineJoin(IntPtr pen, int join);
    [DllImport(Dll)] public static extern int GdipSetPenDashArray(IntPtr pen, float* lengths, int count);
    [DllImport(Dll)] public static extern int GdipDeletePen(IntPtr pen);
    [DllImport(Dll)] public static extern int GdipFillPath(IntPtr graphics, IntPtr brush, IntPtr path);
    [DllImport(Dll)] public static extern int GdipDrawPath(IntPtr graphics, IntPtr pen, IntPtr path);

    [DllImport(Dll)] public static extern int GdipCreateImageAttributes(IntPtr* attributes);
    [DllImport(Dll)] public static extern int GdipDisposeImageAttributes(IntPtr attributes);
    [DllImport(Dll)] public static extern int GdipSetImageAttributesWrapMode(IntPtr attributes, int wrap, uint argb, int clamp);
    [DllImport(Dll)] public static extern int GdipSetImageAttributesColorMatrix(IntPtr attributes, int type, int enable, float* matrix, float* gray, int flags);
    [DllImport(Dll)] public static extern int GdipDrawImagePointsRect(IntPtr graphics, IntPtr image, PointF* points, int count,
        float sx, float sy, float sw, float sh, int unit, IntPtr attributes, IntPtr callback, IntPtr data);

    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int GdipCreateFontFamilyFromName(char* name, IntPtr collection, IntPtr* family);
    [DllImport(Dll)] public static extern int GdipGetGenericFontFamilySansSerif(IntPtr* family);
    [DllImport(Dll)] public static extern int GdipDeleteFontFamily(IntPtr family);
    [DllImport(Dll)] public static extern int GdipIsStyleAvailable(IntPtr family, int style, int* available);
    [DllImport(Dll)] public static extern int GdipGetEmHeight(IntPtr family, int style, ushort* v);
    [DllImport(Dll)] public static extern int GdipGetCellAscent(IntPtr family, int style, ushort* v);
    [DllImport(Dll)] public static extern int GdipGetCellDescent(IntPtr family, int style, ushort* v);
    [DllImport(Dll)] public static extern int GdipCreateFont(IntPtr family, float size, int style, int unit, IntPtr* font);
    [DllImport(Dll)] public static extern int GdipDeleteFont(IntPtr font);
    [DllImport(Dll)] public static extern int GdipStringFormatGetGenericTypographic(IntPtr* format);
    [DllImport(Dll)] public static extern int GdipCloneStringFormat(IntPtr format, IntPtr* clone);
    [DllImport(Dll)] public static extern int GdipSetStringFormatFlags(IntPtr format, int flags);
    [DllImport(Dll)] public static extern int GdipDeleteStringFormat(IntPtr format);
    [DllImport(Dll)] public static extern int GdipDrawString(IntPtr graphics, char* text, int length, IntPtr font, RectF* layout, IntPtr format, IntPtr brush);
    [DllImport(Dll)] public static extern int GdipMeasureString(IntPtr graphics, char* text, int length, IntPtr font, RectF* layout, IntPtr format,
        RectF* bounds, int* fitted, int* lines);

    [DllImport("shlwapi.dll")] public static extern IntPtr SHCreateMemStream(byte* data, uint length);
}
