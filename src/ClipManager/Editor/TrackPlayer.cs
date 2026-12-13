using System.IO;
using ClipManager.Core.Editing;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ClipManager.Editor;

/// <summary>
/// Spielt die Tonspuren eines Clips einzeln gemischt ab (NAudio), genau so wie sie exportiert werden:
/// nur eingeschaltete Spuren, mit Lautstärke und stummen Stellen. Das Video läuft stumm daneben,
/// der Editor hält beides synchron.
/// </summary>
public sealed class TrackPlayer : IDisposable
{
    // Gesprungen wird im Mixer, die Ausgabe wird nie gestoppt und neu gestartet: dabei liefen bei
    // NAudio kurz zwei Abspiel-Threads gleichzeitig (Ton doppelt und versetzt). Bei Pause wird die
    // Ausgabe nur angehalten (waveOutPause); nur Stille zu liefern ließ bei manchen Soundkarten den
    // letzten Ton in Schleife laufen.
    private readonly object _lock = new();
    private readonly List<WaveFileReader> _readers = new();
    private readonly List<TrackSampleProvider> _tracks = new();
    private readonly VolumeSampleProvider _master;
    private readonly WaveOutEvent _output;
    private readonly GateProvider _gate;
    private readonly Core.Media.TempoStream _tempo;
    private readonly SoundObjectsProvider _sounds;
    private TimeSpan _startTime;
    private long _seekMarkBytes;
    private bool _playing;

    private TrackPlayer(IReadOnlyList<string> wavFiles, EditTimeline timeline)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(Core.Media.AudioTrackCache.SampleRate, 2);
        var mixer = new MixingSampleProvider(format) { ReadFully = true };
        for (var i = 0; i < wavFiles.Count; i++)
        {
            var reader = new WaveFileReader(wavFiles[i]);
            _readers.Add(reader);
            var track = new TrackSampleProvider(reader.ToSampleProvider(), timeline, i);
            _tracks.Add(track);
            mixer.AddMixerInput(track);
        }

        // Eigene Sounds (Objekte) laufen wie eine weitere Spur mit.
        _sounds = new SoundObjectsProvider(timeline, format);
        mixer.AddMixerInput(_sounds);

        _master = new VolumeSampleProvider(mixer);

        // Zeitlupe/Zeitraffer: Tempo ändern ohne Tonhöhe (wie atempo im Export). Bei Tempo 1 unverändert.
        _tempo = new Core.Media.TempoStream(
            _master.Read,
            t => ApplyTempo ? timeline.SpeedAt(TimeSpan.FromSeconds(t)) : 1,
            format.SampleRate,
            format.Channels);
        _tempo.Reset(0);
        _gate = new GateProvider(this, _tempo, format);
        _output = new WaveOutEvent { DesiredLatency = 100, NumberOfBuffers = 3 };
        _output.Init(_gate);
    }

    /// <summary>Legt den Player an. Gibt null zurück, wenn es nicht klappt (z.B. kein Audiogerät).</summary>
    public static TrackPlayer? TryCreate(IReadOnlyList<string> wavFiles, EditTimeline timeline)
    {
        try
        {
            return new TrackPlayer(wavFiles, timeline);
        }
        catch (Exception ex)
        {
            Core.Log.Error("Tonspuren-Vorschau konnte nicht gestartet werden", ex);
            return null;
        }
    }

    public float Volume
    {
        get => _master.Volume;
        set => _master.Volume = value;
    }

    public bool IsPlaying => _playing;

    /// <summary>Tempo-Stellen (Zeitlupe/Zeitraffer) mit abspielen. Aus = alles normal schnell.</summary>
    public volatile bool ApplyTempo = true;

    /// <summary>Was gerade aus dem Lautsprecher kommt (Zeit im Original).</summary>
    public TimeSpan Position
    {
        get
        {
            // Außerhalb der Sperre abfragen (NAudio hat eine eigene).
            var position = _output.GetPosition();
            lock (_lock)
            {
                if (!_playing)
                {
                    return _startTime;
                }

                // Erst wenn die alten Puffer abgespielt sind, ist der neue Ton zu hören.
                return PositionAt(position);
            }
        }
    }

    /// <summary>Startet (oder springt) ab Zeitpunkt t.</summary>
    public void Play(TimeSpan t)
    {
        lock (_lock)
        {
            foreach (var reader in _readers)
            {
                reader.CurrentTime = t < reader.TotalTime ? t : reader.TotalTime;
            }

            foreach (var track in _tracks)
            {
                track.Position = t;
            }

            _sounds.Position = t;

            _tempo.Reset(t.TotalSeconds);
            _startTime = t;
            _seekMarkBytes = _gate.WrittenBytes;
            _playing = true;
        }

        if (_output.PlaybackState != PlaybackState.Playing)
        {
            _output.Play();
        }
    }

    public void Stop()
    {
        var position = _output.GetPosition();
        lock (_lock)
        {
            if (!_playing)
            {
                return;
            }

            _startTime = PositionAt(position);
            _playing = false;
        }

        _output.Pause();
    }

    /// <summary>Stelle im Original zu "so viele Bytes sind schon aus dem Lautsprecher" (mit Tempo-Stellen).</summary>
    private TimeSpan PositionAt(long outputBytes)
    {
        var played = Math.Max(0, outputBytes - _seekMarkBytes);
        var frames = played / _output.OutputWaveFormat.BlockAlign;
        return TimeSpan.FromSeconds(_tempo.SourceAt(frames));
    }

    public void Dispose()
    {
        _output.Stop();
        _output.Dispose();
        lock (_lock)
        {
            foreach (var reader in _readers)
            {
                reader.Dispose();
            }

            _sounds.Dispose();
        }
    }

    /// <summary>
    /// Ganz oben in der Kette: bei Pause Stille, sonst die gemischten Spuren. Zählt, wie viel schon
    /// an die Soundkarte gegangen ist (damit die Position nach einem Sprung stimmt).
    /// </summary>
    private sealed class GateProvider : ISampleProvider
    {
        private readonly TrackPlayer _owner;
        private readonly Core.Media.TempoStream _source;

        public GateProvider(TrackPlayer owner, Core.Media.TempoStream source, WaveFormat format)
        {
            _owner = owner;
            _source = source;
            WaveFormat = format;
        }

        public long WrittenBytes { get; private set; }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            lock (_owner._lock)
            {
                if (_owner._playing)
                {
                    var read = _source.Read(buffer, offset, count);
                    if (read < count)
                    {
                        Array.Clear(buffer, offset + read, count - read);
                    }
                }
                else
                {
                    Array.Clear(buffer, offset, count);
                }

                // Immer volle Puffer liefern, sonst hört die Ausgabe auf.
                WrittenBytes += count * 4L;
                return count;
            }
        }
    }

    /// <summary>Eine Spur: an/aus, Lautstärke und stumme Stellen, Sample für Sample.</summary>
    private sealed class TrackSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly EditTimeline _timeline;
        private readonly int _index;
        private long _frames;
        private TimeSpan _start;

        public TrackSampleProvider(ISampleProvider source, EditTimeline timeline, int index)
        {
            _source = source;
            _timeline = timeline;
            _index = index;
        }

        public WaveFormat WaveFormat => _source.WaveFormat;

        public TimeSpan Position
        {
            set
            {
                _start = value;
                _frames = 0;
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            var read = _source.Read(buffer, offset, count);
            var tracks = _timeline.Tracks;
            var track = _index < tracks.Count ? tracks[_index] : null;
            var channels = WaveFormat.Channels;
            var rate = (double)WaveFormat.SampleRate;

            var soundDucks = SoundDucks(_timeline);
            if (track == null || !track.Enabled || track.Volume <= 0)
            {
                Array.Clear(buffer, offset, read);
            }
            else if (track.Muted.Count == 0 && track.Ducked.Count == 0 && soundDucks.Count == 0)
            {
                if (Math.Abs(track.Volume - 1) > 0.001)
                {
                    var v = (float)track.Volume;
                    for (var i = 0; i < read; i++)
                    {
                        buffer[offset + i] *= v;
                    }
                }
            }
            else
            {
                var v = (float)track.Volume;
                var startSec = _start.TotalSeconds + _frames / rate;
                var muted = track.Muted;
                for (var i = 0; i < read; i += channels)
                {
                    var t = startSec + (i / channels) / rate;
                    var gain = v;
                    for (var r = 0; r < muted.Count; r++)
                    {
                        if (t >= muted[r].Start.TotalSeconds && t < muted[r].End.TotalSeconds)
                        {
                            gain = 0f;
                            break;
                        }
                    }

                    // Leiser gemachte Stellen mit sanftem Übergang (gleiche Kurve wie im Export).
                    if (gain > 0 && track.Ducked.Count > 0)
                    {
                        gain *= (float)track.DuckGainAt(t);
                    }

                    // Clip-Ton leiser, solange ein Sound mit „Clip-Ton leiser“ läuft (wie im Export).
                    for (var d = 0; gain > 0 && d < soundDucks.Count; d++)
                    {
                        gain *= (float)soundDucks[d].GainAt(t);
                    }

                    for (var c = 0; c < channels && i + c < read; c++)
                    {
                        buffer[offset + i + c] *= gain;
                    }
                }
            }

            _frames += read / channels;
            return read;
        }
    }

    /// <summary>Stellen, an denen Sounds den Clip-Ton leiser machen (leer, wenn es keine gibt).</summary>
    private static List<DuckRange> SoundDucks(EditTimeline timeline)
    {
        if (!Features.Overlays)
        {
            return EmptyDucks;
        }

        try
        {
            List<DuckRange>? list = null;
            var overlays = timeline.Overlays;
            for (var i = 0; i < overlays.Count; i++)
            {
                var o = overlays[i];
                if (o.IsSound && o.DuckClip)
                {
                    (list ??= new()).Add(DuckRange.Create(o.Range, OverlayItem.ClipDuckDb));
                }
            }

            return list ?? EmptyDucks;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException)
        {
            return EmptyDucks; // Liste wurde gerade geändert, beim nächsten Puffer wieder
        }
    }

    private static readonly List<DuckRange> EmptyDucks = new();

    /// <summary>
    /// Spielt die eigenen Sounds (Objekte) an ihrer Stelle ab: liest pro Puffer aus der WAV-Kopie genau das Stück,
    /// das gerade dran ist, mit Lautstärke und Ein-/Ausblenden (gleiche Kurve wie im Export).
    /// </summary>
    private sealed class SoundObjectsProvider : ISampleProvider, IDisposable
    {
        private readonly EditTimeline _timeline;
        private readonly Dictionary<string, WaveFileReader?> _readers = new(StringComparer.OrdinalIgnoreCase);
        private float[] _temp = Array.Empty<float>();
        private long _frames;
        private TimeSpan _start;

        public SoundObjectsProvider(EditTimeline timeline, WaveFormat format)
        {
            _timeline = timeline;
            WaveFormat = format;
        }

        public WaveFormat WaveFormat { get; }

        public TimeSpan Position
        {
            set
            {
                _start = value;
                _frames = 0;
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            var channels = WaveFormat.Channels;
            var rate = (double)WaveFormat.SampleRate;
            var frames = count / channels;
            var t0 = _start.TotalSeconds + _frames / rate;
            var t1 = t0 + frames / rate;
            _frames += frames;
            if (!Features.Overlays)
            {
                return count;
            }

            try
            {
                var overlays = _timeline.Overlays;
                for (var i = 0; i < overlays.Count; i++)
                {
                    var item = overlays[i];
                    if (item.IsSound && item.End > t0 && item.Start < t1 && item.Volume > 0)
                    {
                        Mix(item, buffer, offset, frames, t0, rate, channels);
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or IOException)
            {
                // Liste wurde gerade geändert oder Datei weg: diesen Puffer ohne Sound
            }

            return count;
        }

        private void Mix(OverlayItem item, float[] buffer, int offset, int frames, double t0, double rate, int channels)
        {
            if (Reader(item.SoundPath) is not { } reader)
            {
                return;
            }

            var block = reader.WaveFormat.BlockAlign;
            var fileFrames = reader.Length / block;
            var first = (int)Math.Max(0, Math.Ceiling((item.Start - t0) * rate));
            var last = (int)Math.Min(frames, Math.Ceiling((item.End - t0) * rate));
            var i = first;
            while (i < last)
            {
                var t = t0 + i / rate;
                if (item.SoundTimeAt(t) is not { } at)
                {
                    i++;
                    continue;
                }

                var pos = (long)Math.Round(at * reader.WaveFormat.SampleRate);
                if (pos >= fileFrames)
                {
                    if (!item.Loop)
                    {
                        return;
                    }

                    pos = 0;
                }

                // Am Stück bis zum Pufferende oder Dateiende (bei Wiederholen geht es danach von vorne weiter)
                var run = (int)Math.Min(last - i, fileFrames - pos);
                if (run <= 0)
                {
                    return;
                }

                if (_temp.Length < run * channels)
                {
                    _temp = new float[run * channels];
                }

                reader.Position = pos * block;
                var got = reader.ToSampleProvider().Read(_temp, 0, run * channels) / channels;
                for (var f = 0; f < got; f++)
                {
                    var gain = (float)item.SoundGainAt(t0 + (i + f) / rate);
                    var o = offset + (i + f) * channels;
                    for (var c = 0; c < channels; c++)
                    {
                        buffer[o + c] += _temp[f * channels + c] * gain;
                    }
                }

                if (got <= 0)
                {
                    return;
                }

                i += got;
            }
        }

        private WaveFileReader? Reader(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            if (!_readers.TryGetValue(path, out var reader))
            {
                try
                {
                    reader = File.Exists(path) ? new WaveFileReader(path) : null;
                    if (reader != null && (reader.WaveFormat.SampleRate != WaveFormat.SampleRate || reader.WaveFormat.Channels != WaveFormat.Channels))
                    {
                        reader.Dispose();
                        reader = null;
                    }
                }
                catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
                {
                    Core.Log.Error($"Sound \"{path}\" konnte nicht geöffnet werden", ex);
                    reader = null;
                }

                _readers[path] = reader;
            }

            return reader;
        }

        public void Dispose()
        {
            foreach (var reader in _readers.Values)
            {
                reader?.Dispose();
            }

            _readers.Clear();
        }
    }
}
