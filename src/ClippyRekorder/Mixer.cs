using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using ClippyRekorder.Native;

namespace ClippyRekorder;

/// <summary>
/// Die Tonquellen mit ihren Filtern, wie der Audiomixer in OBS. Änderungen kommen an, ohne dass die Aufnahme dafür neu anfängt:
/// Angefasst wird nur, was sich wirklich geändert hat.
/// </summary>
internal sealed class Mixer : IDisposable
{
    /// <summary>Kanal 0 ist das Bild.</summary>
    private const uint FirstChannel = 1;

    private readonly List<Strip> _strips = [];
    private readonly bool[] _channels = new bool[64];

    public IReadOnlyList<Strip> Strips => _strips;

    /// <summary>Alle Quellen, die ein Mikro (oder anderer Eingang) sind.</summary>
    public IEnumerable<Strip> Microphones => _strips.Where(s => s.Wanted.ObsId is "wasapi_input_capture" or "pulse_input_capture");

    /// <param name="game">Von hier kommt der Ton des Spiels (<see cref="Scene.GameSound"/>), die Quelle gehört der Szene.</param>
    public void Apply(IReadOnlyList<AudioSource> wanted, nint game)
    {
        foreach (var gone in _strips.Where(s => !wanted.Any(w => w.Key == s.Wanted.Key && w.ObsId == s.Wanted.ObsId)
            || s.Wanted.IsGame && s.Source != game).ToList())
        {
            Remove(gone);
        }

        foreach (var source in wanted)
        {
            if (_strips.Find(s => s.Wanted.Key == source.Key) is { } strip)
            {
                strip.Update(source);
            }
            else if (!source.IsGame || game != 0)
            {
                Add(source, game);
            }
        }
    }

    private void Add(AudioSource wanted, nint game)
    {
        var channel = 0u;
        var handle = game;
        if (!wanted.IsGame)
        {
            channel = (uint)Array.IndexOf(_channels, false, (int)FirstChannel);
            var data = ObsCore.Data(wanted.Settings);

            // Nicht „private“: Der Kompressor findet seine Sidechain-Quelle über den Namen
            handle = Obs.obs_source_create(wanted.ObsId, wanted.Name, data, 0);
            Obs.obs_data_release(data);
            if (handle == 0)
            {
                Log.Write($"Tonquelle „{wanted.Name}“ ({wanted.ObsId}) gibt es hier nicht");
                return;
            }
        }

        var strip = new Strip(wanted, handle, channel);
        strip.Update(wanted, first: true);
        _strips.Add(strip);
        if (channel > 0)
        {
            _channels[channel] = true;
            Obs.obs_set_output_source(channel, handle);
        }

        Log.Write($"Ton: {wanted.Name}, Spuren {TrackList(wanted.Mixers)}{(wanted.Muted ? ", stumm" : "")}"
            + (wanted.Filters.Count > 0 ? $", Filter: {string.Join(", ", wanted.Filters.Select(f => f.Name))}" : ""));
    }

    private static string TrackList(uint mixers) => mixers == 0 ? "keine"
        : string.Join("+", Enumerable.Range(0, Obs.Tracks).Where(i => (mixers >> i & 1) != 0).Select(i => i + 1));

    private void Remove(Strip strip)
    {
        _strips.Remove(strip);
        if (strip.Channel > 0)
        {
            Obs.obs_set_output_source(strip.Channel, 0);
            _channels[strip.Channel] = false;
        }

        strip.Dispose();
    }

    public void Dispose()
    {
        foreach (var strip in _strips.ToList())
        {
            Remove(strip);
        }
    }
}

/// <summary>Eine Tonquelle im Mixer.</summary>
internal sealed class Strip(AudioSource wanted, nint source, uint channel) : IDisposable
{
    private const uint ForceMono = 1 << 1;

    private readonly List<(Filter Wanted, nint Handle)> _filters = [];

    /// <summary>Mit diesen Werten läuft sie gerade.</summary>
    public AudioSource Wanted { get; private set; } = wanted;

    public nint Source { get; } = source;

    /// <summary>0 = gehört der Szene (Ton des Spiels).</summary>
    public uint Channel { get; } = channel;

    public Meter? Meter { get; private set; }

    public void Update(AudioSource wanted, bool first = false)
    {
        var old = Wanted;
        Wanted = wanted;
        if (!first && !wanted.IsGame && !JsonNode.DeepEquals(old.Settings, wanted.Settings))
        {
            var data = ObsCore.Data(wanted.Settings);
            Obs.obs_source_reset_settings(Source, data);
            Obs.obs_data_release(data);
        }

        SetVolume(wanted.Volume, wanted.Muted);
        Obs.obs_source_set_audio_mixers(Source, wanted.Mixers);
        Obs.obs_source_set_sync_offset(Source, wanted.SyncMs * 1_000_000L);
        Obs.obs_source_set_balance_value(Source, wanted.Balance);
        var flags = Obs.obs_source_get_flags(Source);
        Obs.obs_source_set_flags(Source, wanted.Mono ? flags | ForceMono : flags & ~ForceMono);
        UpdateFilters(wanted.Filters);
    }

    /// <summary>Auch direkt vom Regler, während man ihn zieht.</summary>
    public void SetVolume(float volume, bool muted)
    {
        Wanted = Wanted with { Volume = volume, Muted = muted };
        Obs.obs_source_set_volume(Source, volume);
        Obs.obs_source_set_muted(Source, muted);
    }

    private void UpdateFilters(IReadOnlyList<Filter> wanted)
    {
        // Andere Filter oder andere Reihenfolge: neu aufbauen. Sonst nur die Werte ändern, das hört man nicht
        if (wanted.Count != _filters.Count || wanted.Where((f, i) => f.Id != _filters[i].Wanted.Id).Any())
        {
            RemoveFilters();
            foreach (var filter in wanted)
            {
                var data = ObsCore.Data(filter.Settings);
                var handle = ObsCore.CanUse(filter.Id, filter.Settings) ? Obs.obs_source_create_private(filter.Id, filter.Name, data) : 0;
                Obs.obs_data_release(data);
                if (handle == 0)
                {
                    Log.Write($"Filter „{filter.Name}“ ({filter.Id}) gibt es hier nicht");
                }
                else
                {
                    // OBS hängt neue Filter immer hinten an, sie wirken in der Reihenfolge der Liste
                    Obs.obs_source_filter_add(Source, handle);
                    Obs.obs_source_set_enabled(handle, filter.Enabled);
                }

                _filters.Add((filter, handle));
            }

            return;
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var (old, handle) = _filters[i];
            if (handle == 0)
            {
                continue;
            }

            if (!JsonNode.DeepEquals(old.Settings, wanted[i].Settings))
            {
                var data = ObsCore.Data(wanted[i].Settings);
                Obs.obs_source_reset_settings(handle, data);
                Obs.obs_data_release(data);
            }

            if (old.Enabled != wanted[i].Enabled)
            {
                Obs.obs_source_set_enabled(handle, wanted[i].Enabled);
            }

            _filters[i] = (wanted[i], handle);
        }
    }

    private void RemoveFilters()
    {
        foreach (var (_, handle) in _filters)
        {
            if (handle != 0)
            {
                Obs.obs_source_filter_remove(Source, handle);
                Obs.obs_source_release(handle);
            }
        }

        _filters.Clear();
    }

    /// <summary>Pegel messen kostet ein bisschen, deshalb nur, solange jemand hinschaut oder die Mikro-Warnung ihn braucht.</summary>
    public void Measure(bool on)
    {
        if (on)
        {
            Meter ??= new Meter(Source);
        }
        else
        {
            Meter?.Dispose();
            Meter = null;
        }
    }

    public void Dispose()
    {
        Measure(false);
        RemoveFilters();
        if (Wanted.IsGame)
        {
            Obs.obs_source_set_audio_mixers(Source, 0);
        }
        else
        {
            Obs.obs_source_release(Source);
        }
    }
}

/// <summary>
/// Pegel einer Tonquelle in dB, links und rechts, wie im Mixer von OBS: nach den Filtern und nach dem Regler.
/// OBS rechnet sie auf seinem Ton-Thread, abgeholt werden sie in Ruhe von woanders.
/// </summary>
internal sealed unsafe class Meter : IDisposable
{
    public const float Silence = -100;

    /// <summary>Leiser ist nur noch digitale Null (etwa 1 Stufe bei 16 Bit). Echte Mikros rauschen lauter, auch wenn niemand redet.</summary>
    private const float NoSound = -88;

    private readonly Lock _gate = new();
    private readonly nint _meter;
    private readonly GCHandle _self;
    private readonly float[] _peak = [Silence, Silence], _average = [Silence, Silence];
    private (float[], float[]) _taken = ([Silence, Silence], [Silence, Silence]);
    private bool _fresh;
    private long _takenAt, _heard = -1;

    public Meter(nint source)
    {
        _self = GCHandle.Alloc(this);
        _meter = Obs.obs_volmeter_create(2);
        Obs.obs_volmeter_add_callback(_meter, &OnLevels, GCHandle.ToIntPtr(_self));
        Obs.obs_volmeter_attach_source(_meter, source);
        Since = Environment.TickCount64;
    }

    /// <summary>Seit wann gemessen wird (<see cref="Environment.TickCount64"/>).</summary>
    public long Since { get; }

    /// <summary>Wann zuletzt überhaupt ein Ton kam, auch ein ganz leiser. null = noch nie.</summary>
    public long? Heard => Interlocked.Read(ref _heard) is >= 0 and var t ? t : null;

    /// <summary>
    /// Lauteste Werte seit dem letzten Aufruf. Manche Geräte liefern den Ton in größeren Happen: Kam gerade nichts Neues, gelten noch kurz
    /// die letzten Werte, sonst flackert die Anzeige.
    /// </summary>
    public (float[] Peak, float[] Average) Take()
    {
        lock (_gate)
        {
            var now = Environment.TickCount64;
            if (!_fresh && now - _takenAt < 200)
            {
                return _taken;
            }

            var result = (_peak.ToArray(), _average.ToArray());
            (_taken, _fresh, _takenAt) = (result, false, now);
            Array.Fill(_peak, Silence);
            Array.Fill(_average, Silence);
            return result;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLevels(nint self, float* average, float* peak, float* input)
    {
        if (GCHandle.FromIntPtr(self).Target is not Meter meter)
        {
            return;
        }

        lock (meter._gate)
        {
            meter._fresh = true;
            for (var i = 0; i < 2; i++)
            {
                // Kein Math.Max: Ein Filter rechnet beim Verstellen auch mal kurz Unsinn (NaN), der zählt so nicht
                meter._peak[i] = peak[i] > meter._peak[i] ? peak[i] : meter._peak[i];
                meter._average[i] = average[i] > meter._average[i] ? average[i] : meter._average[i];
            }
        }

        // Vor dem Regler gemessen, sonst gälte ein leise gestelltes Mikro als stumm
        for (var i = 0; i < Obs.AudioChannels; i++)
        {
            if (input[i] > NoSound)
            {
                Interlocked.Exchange(ref meter._heard, Environment.TickCount64);
                break;
            }
        }
    }

    public void Dispose()
    {
        // Danach ruft OBS sicher nicht mehr an, beides wartet auf den Ton-Thread
        Obs.obs_volmeter_remove_callback(_meter, &OnLevels, GCHandle.ToIntPtr(_self));
        Obs.obs_volmeter_destroy(_meter);
        _self.Free();
    }
}
