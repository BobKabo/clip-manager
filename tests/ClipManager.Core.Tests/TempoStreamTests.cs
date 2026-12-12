using ClipManager.Core.Media;

namespace ClipManager.Core.Tests;

public class TempoStreamTests
{
    private const int Rate = 48000;

    /// <summary>Quelle: Sinus mit 440 Hz, Stereo, <paramref name="seconds"/> lang.</summary>
    private static Func<float[], int, int, int> Sine(double seconds)
    {
        long pos = 0;
        var total = (long)(seconds * Rate);
        return (buffer, offset, count) =>
        {
            var frames = (int)Math.Min(count / 2, total - pos);
            for (var i = 0; i < frames; i++)
            {
                var v = (float)Math.Sin(2 * Math.PI * 440 * (pos + i) / Rate);
                buffer[offset + 2 * i] = v;
                buffer[offset + 2 * i + 1] = v;
            }

            pos += frames;
            return frames * 2;
        };
    }

    private static float[] ReadAll(TempoStream stream)
    {
        var result = new List<float>();
        var buffer = new float[4800];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            result.AddRange(buffer.Take(read));
        }

        return result.ToArray();
    }

    private static double Frequency(float[] samples, int fromFrame, int frames)
    {
        var crossings = 0;
        for (var i = fromFrame + 1; i < fromFrame + frames; i++)
        {
            if (samples[2 * (i - 1)] < 0 && samples[2 * i] >= 0)
            {
                crossings++;
            }
        }

        return crossings * (double)Rate / frames;
    }

    [Fact]
    public void NormalSpeed_PassesThrough()
    {
        var stream = new TempoStream(Sine(1), _ => 1, Rate, 2);
        stream.Reset(0);
        var output = ReadAll(stream);
        Assert.Equal(Rate * 2, output.Length);
        Assert.Equal(0.5, stream.SourceAt(Rate / 2), 3);
    }

    [Fact]
    public void HalfSpeed_DoublesLength_KeepsPitch()
    {
        var stream = new TempoStream(Sine(2), _ => 0.5, Rate, 2);
        stream.Reset(0);
        var output = ReadAll(stream);
        Assert.InRange(output.Length / 2.0 / Rate, 3.8, 4.2);
        Assert.InRange(Frequency(output, Rate, Rate), 430, 450);
        Assert.InRange(stream.SourceAt(2 * Rate), 0.85, 1.15);
    }

    [Fact]
    public void SpeedSectionInTheMiddle()
    {
        // 0–1 s normal, 1–2 s doppelt so schnell, danach normal
        var stream = new TempoStream(Sine(3), t => t >= 1 && t < 2 ? 2 : 1, Rate, 2);
        stream.Reset(0);
        var output = ReadAll(stream);
        Assert.InRange(output.Length / 2.0 / Rate, 2.4, 2.6);
        Assert.InRange(Frequency(output, Rate * 11 / 10, Rate / 4), 420, 460);
        Assert.InRange(stream.SourceAt(Rate / 2), 0.49, 0.51);
        Assert.InRange(stream.SourceAt(Rate * 2), 2.4, 2.6);
    }
}

public class TempoStreamPositionTests
{
    [Fact]
    public void Position_NeverJumpsBack_AtVerySlowSpeed()
    {
        long pos = 0;
        Func<float[], int, int, int> source = (buffer, offset, count) =>
        {
            for (var i = 0; i < count; i++)
            {
                buffer[offset + i] = (float)Math.Sin((pos + i / 2) * 0.05);
            }

            pos += count / 2;
            return count;
        };

        // 0,5–1,5 s mit 0,1×, mit Übergang
        var stream = new TempoStream(source, t => t >= 0.5 && t < 1.5 ? 0.1 : 1, 48000, 2);
        stream.Reset(0);
        var buffer = new float[9600];
        var last = 0.0;
        for (var block = 0; block < 300; block++)
        {
            stream.Read(buffer, 0, buffer.Length);
            for (long f = block * 4800L; f < (block + 1) * 4800L; f += 480)
            {
                var at = stream.SourceAt(f);
                Assert.True(at >= last - 1e-9, $"Rücksprung bei {f}: {at} < {last}");
                last = at;
            }
        }

        // 300 × 0,1 s Ausgabe = 30 s: 0,5 s normal, dann 1 s Original in 10 s, danach wieder normal
        Assert.InRange(last, 20, 21);
    }
}
