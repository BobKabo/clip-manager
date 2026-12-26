namespace ClipManager.Core.Theme;

/// <summary>
/// Rechnet das Zeichen-Raster vom Hintergrund (Nachbau von eyt.to): ein langsam wanderndes Rauschen bestimmt für jedes Feld,
/// welches Zeichen dort steht, vom Punkt über Kreis und Sechseck bis zu den Buchstaben E, Y, T an den dichtesten Stellen.
/// </summary>
public sealed class GlyphField
{
    public const double StartTime = 40;

    /// <summary>Felder pro Berg im Rauschen (auf der Webseite 300 px bei 24 px großen Feldern).</summary>
    private const double NoiseCells = 300.0 / 24;
    private const double CalmRadius = 3.2;
    private const double HeatRadius = 3.4;
    private const double HeatStrength = 0.42;

    /// <summary>Zeichen in einem Quadrat von 16 × 16, Linienbreite 0 = gefüllt. Erst die Stufen, dann die Buchstaben.</summary>
    public static readonly IReadOnlyList<(string Path, double Line)> Glyphs = new (string, double)[]
    {
        ("M7 7h2v2H7z", 0),
        ("M7 4h2v2H7zM7 10h2v2H7z", 0),
        ("M5 11L11 5", 1.5),
        ("M8 4v8M4 8h8", 1.5),
        ("M3.5 5.5L8 10.5L12.5 5.5", 1.9),
        ("M8 3.2a4.8 4.8 0 1 1 0 9.6a4.8 4.8 0 1 1 0-9.6z", 1.7),
        ("M8 2.8a5.2 5.2 0 1 1 0 10.4a5.2 5.2 0 1 1 0-10.4zM8 8V4.4", 2),
        ("M8 2.4L12.9 5.2V10.8L8 13.6L3.1 10.8V5.2zM8 6.9v2.2", 2.2),
        ("M2.8 6V2.8H6M10 2.8h3.2V6M13.2 10v3.2H10M6 13.2H2.8V10M7 7h2v2H7z", 2.2),
        ("M2 2h12v3H6L2 7zM2 8.500l2-1.500h8v2.500H2zM2 11h12v3H2z", 0),
        ("M2 2h3.500v3.500L8 7.500l2.500-2V2H14v4.500L9.800 10v4H6.200v-4L2 6.500z", 0),
        ("M2 2h12v3.300H9.800V14H6.200V5.300H2z", 0),
    };

    /// <summary>So viele Stufen gibt es vor den Buchstaben.</summary>
    public const int Levels = 9;

    private readonly int _columns;
    private readonly int _rows;
    private readonly int[] _shown;
    private readonly double[] _heat;
    private readonly double[] _calm;
    private readonly List<(int Column, int Row, int Glyph)> _changes = new();

    public GlyphField(int columns, int rows, double time = StartTime)
    {
        _columns = columns;
        _rows = rows;
        Time = time;
        _shown = new int[columns * rows];
        _heat = new double[columns * rows];
        _calm = new double[columns * rows];
    }

    public double Time { get; private set; }

    /// <summary>Felder, die sich beim letzten <see cref="Step"/> geändert haben. Zeichen 0 = leer, sonst Nummer in <see cref="Glyphs"/> + 1.</summary>
    public IReadOnlyList<(int Column, int Row, int Glyph)> Changes => _changes;

    public void ClearCalm() => Array.Clear(_calm);

    /// <summary>Rund um dieses Rechteck (in Feldern) das Raster ausdünnen, damit Schrift lesbar bleibt.</summary>
    public void Calm(double left, double top, double right, double bottom)
    {
        for (var row = Math.Max(0, (int)Math.Floor(top - CalmRadius)); row < Math.Min(_rows, bottom + CalmRadius); row++)
        {
            for (var column = Math.Max(0, (int)Math.Floor(left - CalmRadius)); column < Math.Min(_columns, right + CalmRadius); column++)
            {
                var dx = Math.Max(0, Math.Max(left - column - 1, column - right));
                var dy = Math.Max(0, Math.Max(top - row - 1, row - bottom));
                var i = (row * _columns) + column;
                _calm[i] = Math.Max(_calm[i], 1 - (Math.Sqrt((dx * dx) + (dy * dy)) / CalmRadius));
            }
        }
    }

    /// <summary>Die Maus war hier: rundherum werden die Zeichen kurz dichter.</summary>
    public void Heat(double x, double y)
    {
        x -= 0.5;
        y -= 0.5;
        for (var row = Math.Max(0, (int)Math.Ceiling(y - HeatRadius)); row <= Math.Min(_rows - 1, y + HeatRadius); row++)
        {
            for (var column = Math.Max(0, (int)Math.Ceiling(x - HeatRadius)); column <= Math.Min(_columns - 1, x + HeatRadius); column++)
            {
                var near = 1 - ((((column - x) * (column - x)) + ((row - y) * (row - y))) / (HeatRadius * HeatRadius));
                var i = (row * _columns) + column;
                _heat[i] = Math.Max(_heat[i], near * HeatStrength);
            }
        }
    }

    public void Step(double seconds)
    {
        Time += seconds;
        _changes.Clear();
        var cool = Math.Exp(-seconds * 1.5);
        for (int row = 0, i = 0; row < _rows; row++)
        {
            for (var column = 0; column < _columns; column++, i++)
            {
                _heat[i] *= cool;
                var x = (column / NoiseCells) + (Time * 0.05);
                var y = row / NoiseCells;
                var value = Noise(x, y, Time * 0.1) + (0.38 * Noise((x * 2.3) + 9, y * 2.3, Time * 0.16)) + _heat[i] - _calm[i];
                var glyph = value > 0.6
                    ? Levels + 1 + (column % (Glyphs.Count - Levels))
                    : Math.Clamp((int)Math.Ceiling((value - 0.04) / 0.052), 0, Levels);
                if (glyph != _shown[i])
                {
                    _shown[i] = glyph;
                    _changes.Add((column, row, glyph));
                }
            }
        }
    }

    // Perlin-Rauschen mit derselben Streuung wie auf der Webseite
    private static readonly (int X, int Y, int Z)[] Directions =
    {
        (1, 1, 0), (-1, 1, 0), (1, -1, 0), (-1, -1, 0), (1, 0, 1), (-1, 0, 1),
        (1, 0, -1), (-1, 0, -1), (0, 1, 1), (0, -1, 1), (0, 1, -1), (0, -1, -1),
    };

    private static double Noise(double x, double y, double z)
    {
        var (cx, cy, cz) = ((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Floor(z));
        x -= cx;
        y -= cy;
        z -= cz;
        var (u, v) = (Fade(x), Fade(y));
        double Plane(int s) => Lerp(
            Lerp(Corner(cx, cy, cz + s, x, y, z - s), Corner(cx + 1, cy, cz + s, x - 1, y, z - s), u),
            Lerp(Corner(cx, cy + 1, cz + s, x, y - 1, z - s), Corner(cx + 1, cy + 1, cz + s, x - 1, y - 1, z - s), u),
            v);
        return Lerp(Plane(0), Plane(1), Fade(z));
    }

    private static double Corner(int cx, int cy, int cz, double x, double y, double z)
    {
        unchecked
        {
            var hash = (cx * 374761393) + (cy * 668265263) + (cz * 0x7fffffff);
            hash = (hash ^ (hash >> 13)) * 0x4bf19f61;
            var (dx, dy, dz) = Directions[(uint)(hash ^ (hash >> 16)) % 12];
            return (dx * x) + (dy * y) + (dz * z);
        }
    }

    private static double Fade(double t) => t * t * t * ((t * ((t * 6) - 15)) + 10);

    private static double Lerp(double a, double b, double k) => a + ((b - a) * k);
}
