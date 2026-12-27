namespace ClipManager.Core.Recording;

/// <summary>
/// Ausschlag vom Mikro für die Seite „Aufnahme“: springt sofort hoch und fällt langsam ab, damit man ihn ablesen kann.
/// Gemessen wird der rohe Ton, die eingestellte Lautstärke kommt erst beim Anzeigen dazu. So stimmt der Balken schon beim Ziehen am Regler.
/// </summary>
public sealed class MicLevel
{
    /// <summary>Linkes Ende des Balkens (dB), rechts ist 0 = lauter geht nicht.</summary>
    public const double MinDb = -60;

    /// <summary>Ab hier ist der Ton im Clip verzerrt.</summary>
    public const double TooLoudDb = -0.5;

    /// <summary>Leiser ist nur digitale Stille, wie im Rekorder. Echte Mikros rauschen lauter.</summary>
    private const double SilenceDb = -88;
    private const double FallPerSecond = 40;
    private static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SilenceTime = TimeSpan.FromSeconds(3);

    private readonly Lock _lock = new();
    private float _peak; // Lautester Wert seit dem letzten Update
    private double _raw = double.NegativeInfinity;
    private double _rawHold = double.NegativeInfinity;
    private TimeSpan _holdAge;
    private TimeSpan _silent;

    /// <summary>Ausschlag im Clip in dB.</summary>
    public double Db { get; private set; } = double.NegativeInfinity;

    /// <summary>Lauteste Stelle der letzten zwei Sekunden in dB.</summary>
    public double HoldDb { get; private set; } = double.NegativeInfinity;

    public bool TooLoud => HoldDb >= TooLoudDb;

    /// <summary>Seit ein paar Sekunden kommt gar nichts an, nicht einmal Rauschen.</summary>
    public bool Silent => _silent >= SilenceTime;

    /// <summary>Neuer Ton (Werte von −1 bis 1). Kommt vom Ton-Thread.</summary>
    public void Add(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, float.IsFinite(sample) ? Math.Abs(sample) : 0);
        }

        lock (_lock)
        {
            _peak = Math.Max(_peak, peak);
        }
    }

    /// <summary>Vor jedem Zeichnen.</summary>
    public void Update(double gainDb, TimeSpan elapsed)
    {
        float peak;
        lock (_lock)
        {
            peak = _peak;
            _peak = 0;
        }

        var db = 20 * Math.Log10(peak); // 0 wird zu −∞
        _raw = Math.Max(db, _raw - FallPerSecond * elapsed.TotalSeconds);
        _holdAge += elapsed;
        if (db >= _rawHold || _holdAge > HoldTime)
        {
            _rawHold = _raw;
            _holdAge = TimeSpan.Zero;
        }

        _silent = db > SilenceDb ? TimeSpan.Zero : _silent + elapsed;
        Db = _raw + gainDb;
        HoldDb = _rawHold + gainDb;
    }

    /// <summary>Füllung des Balkens, 0 bis 1.</summary>
    public static double Fraction(double db) => double.IsNaN(db) ? 0 : Math.Clamp(1 - db / MinDb, 0, 1);
}
