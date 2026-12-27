using System.Globalization;
using System.Text;

namespace ClippyRekorder;

/// <summary>
/// Schreibt, was gerade los ist, als Zeilen <c>schluessel=wert</c>. Die ersten heißen wie beim OBS-Skript, so zeigt Clippy oben in der Leiste
/// beides gleich an. Neu geschrieben wird nur bei Änderungen und alle paar Sekunden als Lebenszeichen.
/// </summary>
internal sealed class StatusFile
{
    private const long HeartbeatMs = 5000;

    private string _written = "";
    private long _writtenAt;

    public void Write(IEnumerable<(string Key, object? Value)> values)
    {
        var text = new StringBuilder();
        foreach (var (key, value) in values)
        {
            text.Append(key).Append('=').Append(Convert.ToString(value, CultureInfo.InvariantCulture)?.ReplaceLineEndings(" ")).Append('\n');
        }

        var now = Environment.TickCount64;
        if (text.ToString() == _written && now - _writtenAt < HeartbeatMs)
        {
            return;
        }

        try
        {
            // Erst daneben schreiben und dann tauschen: So liest niemand eine halbe Datei
            Directory.CreateDirectory(Path.GetDirectoryName(Files.Status)!);
            var part = Files.Status + ".neu";
            File.WriteAllText(part, $"{text}time={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n");
            File.Move(part, Files.Status, overwrite: true);
            (_written, _writtenAt) = (text.ToString(), now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Jemand liest gerade, beim nächsten Mal klappt es
            _written = "";
        }
    }
}
