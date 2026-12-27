using System.Buffers.Binary;

namespace ClipManager.Core.Toast;

/// <summary>Macht eine WAV-Datei leiser. Windows kann einzelne Töne nur in voller Lautstärke abspielen.</summary>
public static class ToastSound
{
    /// <summary>Leisere Kopie, null = Format nicht bekannt (dann eben in voller Lautstärke abspielen).</summary>
    public static byte[]? Scale(byte[] wav, double factor)
    {
        if (wav.Length < 44 || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wav.AsSpan(8, 4).SequenceEqual("WAVE"u8))
        {
            return null;
        }

        int format = 0, bits = 0;
        for (long at = 12; at + 8 <= wav.Length;)
        {
            var id = wav.AsSpan((int)at, 4);
            var size = Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan((int)at + 4)), wav.Length - at - 8);
            var body = wav.AsSpan((int)at + 8, (int)size);
            if (id.SequenceEqual("fmt "u8) && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (format == 0xFFFE && size >= 26)
                {
                    // „Extensible“: Das richtige Format steht weiter hinten
                    format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
                }
            }
            else if (id.SequenceEqual("data"u8))
            {
                var copy = (byte[])wav.Clone();
                return ScaleSamples(copy.AsSpan((int)at + 8, (int)size), format, bits, factor) ? copy : null;
            }

            at += 8 + size + size % 2;
        }

        return null;
    }

    private static bool ScaleSamples(Span<byte> data, int format, int bits, double factor)
    {
        switch (format, bits)
        {
            case (1, 8):
                foreach (ref var b in data)
                {
                    b = (byte)(128 + (b - 128) * factor);
                }

                return true;
            case (1, 16):
                for (var i = 0; i + 2 <= data.Length; i += 2)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(data[i..], (short)(BinaryPrimitives.ReadInt16LittleEndian(data[i..]) * factor));
                }

                return true;
            case (1, 24):
                for (var i = 0; i + 3 <= data.Length; i += 3)
                {
                    var value = (int)((data[i] | data[i + 1] << 8 | (sbyte)data[i + 2] << 16) * factor);
                    (data[i], data[i + 1], data[i + 2]) = ((byte)value, (byte)(value >> 8), (byte)(value >> 16));
                }

                return true;
            case (1, 32):
                for (var i = 0; i + 4 <= data.Length; i += 4)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(data[i..], (int)(BinaryPrimitives.ReadInt32LittleEndian(data[i..]) * factor));
                }

                return true;
            case (3, 32):
                for (var i = 0; i + 4 <= data.Length; i += 4)
                {
                    BinaryPrimitives.WriteSingleLittleEndian(data[i..], (float)(BinaryPrimitives.ReadSingleLittleEndian(data[i..]) * factor));
                }

                return true;
            default:
                return false;
        }
    }
}
