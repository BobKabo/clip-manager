using SoundTouch;

namespace ClipManager.Core.Media;

/// <summary>
/// Spielt Ton mit wechselndem Tempo ab, ohne die Tonhöhe zu ändern (SoundTouch, wie atempo im Export).
/// Liest Samples aus einer Quelle (Zeit im Original) und fragt für jedes kleine Stück das Tempo ab.
/// Merkt sich, welche Stelle im Original zu welchem ausgegebenen Sample gehört (für die Abspielposition).
/// Ohne Tempo-Änderung (Tempo überall 1) wird der Ton unverändert durchgereicht.
/// </summary>
public sealed class TempoStream
{
    /// <summary>So viele Samples pro Kanal werden auf einmal mit einem Tempo verarbeitet (~20 ms).</summary>
    public const int BlockFrames = 1024;

    private readonly Func<float[], int, int, int> _readSource;
    private readonly Func<double, double> _speedAt;
    private readonly int _channels;
    private readonly double _rate;
    private readonly SoundTouchProcessor _processor;
    private readonly float[] _block;
    private readonly List<(long OutFrame, double Source, double Speed)> _marks = new();
    private long _sourceFrames;
    private long _outFrames;
    private double _start;
    private bool _stretching;
    private bool _flushed;

    /// <param name="readSource">Liest Samples (verschachtelt) aus der Quelle: (Puffer, Versatz, Anzahl) → gelesen.</param>
    /// <param name="speedAt">Tempo bei einer Stelle im Original (Sekunden), 1 = normal.</param>
    public TempoStream(Func<float[], int, int, int> readSource, Func<double, double> speedAt, int sampleRate, int channels)
    {
        _readSource = readSource;
        _speedAt = speedAt;
        _channels = channels;
        _rate = sampleRate;
        _processor = new SoundTouchProcessor { SampleRate = sampleRate, Channels = channels };
        _block = new float[BlockFrames * channels];
    }

    /// <summary>Neu anfangen bei einer Stelle im Original (nach einem Sprung).</summary>
    public void Reset(double sourceSeconds)
    {
        _processor.Clear();
        _start = sourceSeconds;
        _sourceFrames = 0;
        _outFrames = 0;
        _stretching = false;
        _flushed = false;
        lock (_marks)
        {
            _marks.Clear();
            _marks.Add((0, sourceSeconds, 1));
        }
    }

    /// <summary>Stelle im Original, die das ausgegebene Sample Nummer <paramref name="outFrame"/> (seit Reset) zeigt.</summary>
    public double SourceAt(long outFrame)
    {
        lock (_marks)
        {
            if (_marks.Count == 0)
            {
                return _start + outFrame / _rate;
            }

            var mark = _marks[0];
            var drop = 0;
            for (var i = 0; i < _marks.Count; i++)
            {
                if (_marks[i].OutFrame > outFrame)
                {
                    break;
                }

                mark = _marks[i];
                drop = i;
            }

            // Alte Marken braucht keiner mehr (die Position läuft nur vorwärts).
            if (drop > 64)
            {
                _marks.RemoveRange(0, drop - 1);
            }

            return mark.Source + (outFrame - mark.OutFrame) / _rate * mark.Speed;
        }
    }

    private double SourceSeconds => _start + _sourceFrames / _rate;

    /// <summary>Liest <paramref name="count"/> Samples (verschachtelt). Am Ende der Quelle weniger.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        var frames = count / _channels;
        var written = 0;
        while (written < frames)
        {
            var speed = _speedAt(SourceSeconds);
            if (!_stretching && Math.Abs(speed - 1) < 0.0001)
            {
                // Normales Tempo: direkt durchreichen, aber nur bis kurz vor einer möglichen Änderung.
                var n = Math.Min(frames - written, BlockFrames);
                var read = _readSource(buffer, offset + written * _channels, n * _channels) / _channels;
                if (read <= 0)
                {
                    break;
                }

                Mark(_outFrames, SourceSeconds, 1);
                _sourceFrames += read;
                _outFrames += read;
                written += read;
                continue;
            }

            if (_processor.AvailableSamples > 0)
            {
                var span = new Span<float>(buffer, offset + written * _channels, (frames - written) * _channels);
                var got = _processor.ReceiveSamples(span, frames - written);
                if (got > 0)
                {
                    // Was jetzt rauskommt, liegt um das noch Unverarbeitete hinter dem bereits Gelesenen.
                    var pending = _processor.UnprocessedSampleCount + _processor.AvailableSamples;
                    var current = _processor.Tempo;
                    var at = SourceSeconds - (pending + got * current) / _rate;
                    Mark(_outFrames, Math.Max(_start, at), current);
                    _outFrames += got;
                    written += got;
                    continue;
                }
            }

            if (Math.Abs(speed - 1) < 0.0001 && _processor.UnprocessedSampleCount == 0 && _processor.AvailableSamples == 0)
            {
                _stretching = false;
                continue;
            }

            // Nächstes Stück mit seinem Tempo in den Strecker.
            var readBlock = _readSource(_block, 0, _block.Length) / _channels;
            if (readBlock <= 0)
            {
                // Quelle zu Ende: einmal den Rest aus dem Strecker holen, danach ist Schluss.
                if (_flushed)
                {
                    break;
                }

                _flushed = true;
                _processor.Flush();
                continue;
            }

            _stretching = Math.Abs(speed - 1) >= 0.0001 || _processor.UnprocessedSampleCount > 0 || _processor.AvailableSamples > 0;
            _processor.Tempo = speed;
            _processor.PutSamples(new ReadOnlySpan<float>(_block, 0, readBlock * _channels), readBlock);
            _sourceFrames += readBlock;
        }

        return written * _channels;
    }

    private void Mark(long outFrame, double source, double speed)
    {
        lock (_marks)
        {
            if (_marks.Count > 0)
            {
                var last = _marks[^1];
                var expected = last.Source + (outFrame - last.OutFrame) / _rate * last.Speed;
                if (Math.Abs(last.Speed - speed) < 0.0001 && Math.Abs(expected - source) < 0.002)
                {
                    return;
                }
            }

            _marks.Add((outFrame, source, speed));
        }
    }
}
