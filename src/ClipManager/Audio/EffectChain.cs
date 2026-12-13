using ClipManager.Core;
using ClipManager.Core.Editing;
using NAudio.Vst3;
using NAudio.Wave;

namespace ClipManager.Audio;

/// <summary>Ein geladenes Plugin in einer Kette. Enabled = false heißt umgehen.</summary>
public sealed class EffectSlot
{
    private float[] _in = Array.Empty<float>();
    private float[] _out = Array.Empty<float>();
    private bool _failed;

    public EffectSlot(string id, string name, Vst3Plugin plugin)
    {
        Id = id;
        Name = name;
        Plugin = plugin;
    }

    public string Id { get; }

    public string Name { get; }

    public Vst3Plugin Plugin { get; }

    public volatile bool Enabled = true;

    /// <summary>Plugin hat beim Rechnen einen Fehler gemeldet: wird ab dann umgangen.</summary>
    public bool Failed => _failed;

    /// <summary>
    /// Rechnet einen Block Stereo (verschachtelt, frames ≤ BlockSize) an Ort und Stelle.
    /// Mono-Plugins bekommen die Mitte und geben auf beide Seiten aus.
    /// </summary>
    public void Process(Span<float> stereo, int frames)
    {
        if (!Enabled || _failed || frames <= 0)
        {
            return;
        }

        var inCh = Plugin.InputChannelCount;
        var outCh = Plugin.OutputChannelCount;
        if (_in.Length < frames * inCh)
        {
            _in = new float[VstHost.BlockSize * Math.Max(2, inCh)];
        }

        if (_out.Length < frames * outCh)
        {
            _out = new float[VstHost.BlockSize * Math.Max(2, outCh)];
        }

        if (inCh == 2)
        {
            stereo[..(frames * 2)].CopyTo(_in);
        }
        else
        {
            Array.Clear(_in, 0, frames * inCh);
            for (var f = 0; f < frames; f++)
            {
                _in[f * inCh] = (stereo[f * 2] + stereo[f * 2 + 1]) * 0.5f;
            }
        }

        try
        {
            Plugin.Process(_in.AsSpan(0, frames * inCh), _out.AsSpan(0, frames * outCh), frames);
        }
        catch (Exception ex)
        {
            _failed = true;
            Log.Error($"VST-Plugin \"{Name}\" hat einen Fehler beim Rechnen, wird ab jetzt umgangen", ex);
            return;
        }

        if (outCh == 2)
        {
            _out.AsSpan(0, frames * 2).CopyTo(stereo);
        }
        else
        {
            for (var f = 0; f < frames; f++)
            {
                stereo[f * 2] = _out[f * outCh];
                stereo[f * 2 + 1] = outCh > 1 ? _out[f * outCh + 1] : _out[f * outCh];
            }
        }
    }
}

/// <summary>
/// Schickt Stereo-Ton nacheinander durch mehrere Plugins. Die Liste wird nur gewechselt, wenn gerade nicht
/// gerechnet wird (der Player tauscht sie unter seiner Sperre).
/// </summary>
public sealed class EffectChain : ISampleProvider
{
    private readonly ISampleProvider _source;
    private EffectSlot[] _slots = Array.Empty<EffectSlot>();

    public EffectChain(ISampleProvider source)
    {
        _source = source;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public IReadOnlyList<EffectSlot> Slots
    {
        get => _slots;
        set => _slots = value.ToArray();
    }

    public int Read(Span<float> buffer)
    {
        var read = _source.Read(buffer);
        var slots = _slots;
        if (read > 0 && slots.Length > 0)
        {
            ProcessAll(slots, buffer[..read]);
        }

        return read;
    }

    /// <summary>Stereo-Puffer blockweise durch alle Plugins.</summary>
    public static void ProcessAll(IReadOnlyList<EffectSlot> slots, Span<float> stereo)
    {
        var frames = stereo.Length / 2;
        for (var start = 0; start < frames; start += VstHost.BlockSize)
        {
            var n = Math.Min(VstHost.BlockSize, frames - start);
            var block = stereo.Slice(start * 2, n * 2);
            for (var s = 0; s < slots.Count; s++)
            {
                slots[s].Process(block, n);
            }
        }
    }
}

/// <summary>
/// Plugins eines Effekt-Bereichs (<see cref="EffectRange"/>). Die Plugins bekommen nur den Ton innerhalb des Bereichs
/// (mit kurzer Rampe), rechnen aber immer weiter, damit Hall/Echo nach dem Ende ausklingen. Der Ton außerhalb läuft
/// unverändert daneben her (um die Verzögerung der Plugins verschoben, damit beides zusammenpasst).
/// </summary>
public sealed class RangeChain
{
    private float[] _wet = Array.Empty<float>();
    private float[] _delay = Array.Empty<float>();
    private int _delayPos;

    public RangeChain(string rangeId)
    {
        RangeId = rangeId;
    }

    public string RangeId { get; }

    /// <summary>Plugins in Abspiel-Reihenfolge. Nur tauschen, wenn gerade nicht gerechnet wird.</summary>
    public EffectSlot[] Slots { get; set; } = Array.Empty<EffectSlot>();

    /// <summary>Verzögerung der eingeschalteten Plugins in Bildern (Samples je Kanal).</summary>
    public long Latency
    {
        get
        {
            long sum = 0;
            foreach (var slot in Slots)
            {
                if (slot.Enabled && !slot.Failed)
                {
                    sum += slot.Plugin.LatencySamples;
                }
            }

            return sum;
        }
    }

    /// <summary>Einen Stereo-Block (frames ≤ BlockSize) ab Zeit t0 (s) an Ort und Stelle rechnen.</summary>
    public void Process(Span<float> stereo, int frames, double t0, EffectRange? range, double rate)
    {
        var slots = Slots;
        if (range == null || slots.Length == 0 || !slots.Any(s => s.Enabled && !s.Failed))
        {
            return;
        }

        if (_wet.Length < frames * 2)
        {
            _wet = new float[VstHost.BlockSize * 2];
        }

        var latency = (int)Math.Min(Latency, rate * 2);
        if (_delay.Length != latency * 2)
        {
            _delay = new float[latency * 2];
            _delayPos = 0;
        }

        var wet = _wet.AsSpan(0, frames * 2);
        for (var f = 0; f < frames; f++)
        {
            var g = (float)range.GainAt(t0 + f / rate);
            var l = stereo[f * 2];
            var r = stereo[f * 2 + 1];
            wet[f * 2] = l * g;
            wet[f * 2 + 1] = r * g;
            // Was übrig bleibt (außerhalb des Bereichs) läuft ohne Plugins weiter.
            stereo[f * 2] = l * (1 - g);
            stereo[f * 2 + 1] = r * (1 - g);
        }

        foreach (var slot in slots)
        {
            slot.Process(wet, frames);
        }

        if (_delay.Length > 0)
        {
            for (var i = 0; i < frames * 2; i++)
            {
                var old = _delay[_delayPos];
                _delay[_delayPos] = stereo[i];
                stereo[i] = old;
                _delayPos = (_delayPos + 1) % _delay.Length;
            }
        }

        for (var i = 0; i < frames * 2; i++)
        {
            stereo[i] += wet[i];
        }
    }
}

/// <summary>Was eine Spur an Plugins hat: Effekt-Bereiche (mit ihren Plugins) und die Kette der ganzen Spur.</summary>
public sealed record TrackFx(IReadOnlyList<EffectSlot> Whole, IReadOnlyList<(RangeChain Chain, EffectSlot[] Slots)> Ranges)
{
    public static readonly TrackFx None = new(Array.Empty<EffectSlot>(), Array.Empty<(RangeChain, EffectSlot[])>());
}

/// <summary>
/// Plugins einer Spur mit Zeitbezug: erst die Effekt-Bereiche, dann die Kette der ganzen Spur. Kommt hinter die
/// stummen/leiseren Stellen (damit z.B. Hall nach dem Stummschalten ausklingt) und vor Lautstärke/An-Aus der Spur.
/// </summary>
public sealed class TrackEffects : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly EditTimeline _timeline;
    private EffectSlot[] _slots = Array.Empty<EffectSlot>();
    private RangeChain[] _ranges = Array.Empty<RangeChain>();
    private double _start;
    private long _frames;

    public TrackEffects(ISampleProvider source, EditTimeline timeline)
    {
        _source = source;
        _timeline = timeline;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>Zeit im Original, ab der jetzt gelesen wird.</summary>
    public TimeSpan Position
    {
        set
        {
            _start = value.TotalSeconds;
            _frames = 0;
        }
    }

    /// <summary>Gesamte Verzögerung der Plugins (für den Export).</summary>
    public long Latency => _ranges.Sum(r => r.Latency) + _slots.Where(s => s.Enabled && !s.Failed).Sum(s => (long)s.Plugin.LatencySamples);

    /// <summary>Plugins setzen. Nur aufrufen, wenn gerade nicht gerechnet wird (Player-Sperre).</summary>
    public void Set(TrackFx fx)
    {
        foreach (var (chain, slots) in fx.Ranges)
        {
            chain.Slots = slots;
        }

        _ranges = fx.Ranges.Select(r => r.Chain).ToArray();
        _slots = fx.Whole.ToArray();
    }

    public int Read(Span<float> buffer)
    {
        var read = _source.Read(buffer);
        var slots = _slots;
        var ranges = _ranges;
        var frames = Math.Max(0, read) / 2;
        if (frames > 0 && (slots.Length > 0 || ranges.Length > 0))
        {
            var rate = (double)WaveFormat.SampleRate;
            for (var start = 0; start < frames; start += VstHost.BlockSize)
            {
                var n = Math.Min(VstHost.BlockSize, frames - start);
                var block = buffer.Slice(start * 2, n * 2);
                var t0 = _start + (_frames + start) / rate;
                foreach (var range in ranges)
                {
                    range.Process(block, n, t0, _timeline.FindEffectRange(range.RangeId), rate);
                }

                foreach (var slot in slots)
                {
                    slot.Process(block, n);
                }
            }
        }

        _frames += frames;
        return read;
    }
}
