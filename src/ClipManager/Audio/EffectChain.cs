using ClipManager.Core;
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
