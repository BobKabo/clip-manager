using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ClippyRekorder;

/// <summary>Ein erkanntes Spiel mit dem Fenster, das OBS aufnehmen soll.</summary>
/// <param name="Certain">Aus einer Spiele-Bibliothek oder bekannt. Sonst nur ein unbekanntes Programm im Vollbild.</param>
internal sealed record Game(string Path, string Name, bool Certain, string Title, string WindowClass)
{
    public string Exe => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Erkennt, ob vorne gerade ein Spiel ist und wie es heißt: über Steam, Epic, GOG, die üblichen Spiele-Ordner oder eine kleine Liste.
/// Fragt Windows nur nach dem Dateipfad des Programms, das Spiel selbst wird dafür nicht angefasst.
/// </summary>
internal static partial class GameFinder
{
    /// <summary>Kleiner ist es ein Startfenster oder eine Fehlermeldung, kein Spiel.</summary>
    private static readonly Size SmallestWindow = new(640, 360);

    /// <summary>Spiele ohne eigenen Ordner-Hinweis oder mit unschönem Namen (exe ohne Endung).</summary>
    private static readonly Dictionary<string, string> KnownGames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VALORANT-Win64-Shipping"] = "Valorant",
        ["League of Legends"] = "League of Legends",
        ["FortniteClient-Win64-Shipping"] = "Fortnite",
        ["RocketLeague"] = "Rocket League",
        ["cs2"] = "Counter-Strike 2",
        ["r5apex"] = "Apex Legends",
        ["r5apex_dx12"] = "Apex Legends",
        ["RobloxPlayerBeta"] = "Roblox",
        ["Minecraft.Windows"] = "Minecraft",
        ["Overwatch"] = "Overwatch 2",
        ["Wow"] = "World of Warcraft",
        ["Hearthstone"] = "Hearthstone",
        ["Diablo IV"] = "Diablo IV",
        ["GTA5"] = "GTA V",
        ["GTA5_Enhanced"] = "GTA V",
        ["GenshinImpact"] = "Genshin Impact",
        ["EscapeFromTarkov"] = "Escape from Tarkov",
        ["osu!"] = "osu!",
    };

    /// <summary>Können im Vollbild laufen oder liegen in Spiele-Ordnern, sind aber keine Spiele (exe ohne Endung).</summary>
    private static readonly HashSet<string> NoGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "mpv", "mpc-hc64", "mpc-be64", "PotPlayerMini64", "wmplayer", "Microsoft.Media.Player", "Video.UI", "Plex", "Photos", "PhotosApp",
        "Discord", "DiscordPTB", "DiscordCanary", "Spotify", "Teams", "ms-teams", "Zoom", "WhatsApp", "Telegram", "Slack",
        "obs64", "ClippyRekorder", "ClipManager", "Medal", "Streamlabs OBS", "NVIDIA App", "NVIDIA Overlay",
        "POWERPNT", "WINWORD", "EXCEL", "Code", "devenv", "rider64", "UnrealEditor", "Unity", "blender", "Photoshop", "Resolve", "Adobe Premiere Pro",
        "steam", "steamwebhelper", "EADesktop", "Battle.net", "GalaxyClient", "upc", "UbisoftConnect", "Playnite.FullscreenApp", "Playnite.DesktopApp",
        "Riot Client", "RiotClientUx", "RiotClientServices", "LeagueClient", "LeagueClientUx", "SocialClubHelper",
        "wallpaper32", "wallpaper64", "vrmonitor", "vrserver", "Soundpad", "ApplicationFrameHost",
    };

    private static readonly string[] HelperWords =
        ["launcher", "crash", "setup", "install", "anticheat", "anti-cheat", "start_protected_game", "redist", "updater"];

    /// <summary>In diesen Ordnern liegt pro Spiel ein Unterordner mit seinem Namen.</summary>
    private static readonly string[] GameFolders =
    [
        @"\Riot Games\", @"\XboxGames\", @"\Epic Games\", @"\EA Games\", @"\Origin Games\", @"\GOG Galaxy\Games\", @"\GOG Games\",
        @"\Ubisoft Game Launcher\games\", @"\Rockstar Games\",
    ];

    // Der Name eines Spiels ändert sich nicht. So wird jede Bibliothek pro Spiel nur einmal durchsucht
    private static readonly Dictionary<string, string?> LibraryNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Das Spiel im vordersten Fenster, null = dort ist keins. <paramref name="excluded"/> sind exe-Namen, die der Nutzer ausgeschlossen hat.</summary>
    public static Game? InForeground(IReadOnlyCollection<string> excluded)
    {
        var window = GetForegroundWindow();
        if (window == 0 || !GetWindowRect(window, out var area))
        {
            return null;
        }

        _ = GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId || PathOf(process) is not { } path || IsNoGame(path, excluded))
        {
            return null;
        }

        var title = TextOf(window, GetWindowText);
        var name = CertainName(path, title);
        var fullscreen = IsFullscreen(window, area);
        if (!fullscreen && (name is null || area.Width < SmallestWindow.Width || area.Height < SmallestWindow.Height))
        {
            return null;
        }

        return new Game(path, name ?? GuessName(path, title), name is not null, title, TextOf(window, GetClassName));
    }

    /// <summary>Läuft das Programm noch? Der Vergleich läuft über den Pfad, Spiele starten sich manchmal selbst neu.</summary>
    public static bool IsRunning(Game game)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(game.Path));
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }

    private static bool IsNoGame(string path, IReadOnlyCollection<string> excluded)
    {
        var exe = Path.GetFileName(path);
        var name = Path.GetFileNameWithoutExtension(path);
        return excluded.Contains(exe, StringComparer.OrdinalIgnoreCase)
            || Browsers.Executables.Contains(exe, StringComparer.OrdinalIgnoreCase)
            || NoGames.Contains(name)
            || HelperWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))
            || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + '\\', StringComparison.OrdinalIgnoreCase);
    }

    private static string? CertainName(string path, string title)
    {
        var exe = Path.GetFileNameWithoutExtension(path);
        if (KnownGames.TryGetValue(exe, out var known))
        {
            return known;
        }

        // Minecraft Java läuft als „javaw.exe“ wie jedes andere Java-Programm
        if (exe.Equals("javaw", StringComparison.OrdinalIgnoreCase) && title.StartsWith("Minecraft", StringComparison.Ordinal))
        {
            return "Minecraft";
        }

        if (!LibraryNames.TryGetValue(path, out var name))
        {
            name = Clean(FromSteam(path) ?? FromEpic(path) ?? FromGog(path) ?? FolderAfter(path, GameFolders)?.Name);
            LibraryNames[path] = name;
        }

        return name;
    }

    /// <summary>Steam schreibt zu jedem Spiel eine Datei mit Ordner und richtigem Namen.</summary>
    private static string? FromSteam(string path)
    {
        if (FolderAfter(path, [@"\steamapps\common\"]) is not var (common, folder))
        {
            return null;
        }

        return Try(() =>
        {
            foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(common)!, "appmanifest_*.acf"))
            {
                var text = File.ReadAllText(file);
                if (string.Equals(SteamValue(text, "installdir"), folder, StringComparison.OrdinalIgnoreCase))
                {
                    return SteamValue(text, "name");
                }
            }

            return null;
        }) ?? folder;
    }

    private static string? SteamValue(string text, string key)
    {
        var match = Regex.Match(text, $"\"{key}\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
        return match.Success ? Regex.Unescape(match.Groups[1].Value) : null;
    }

    private static string? FromEpic(string path) => Try(() =>
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(folder))
        {
            return null;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.item"))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            if (json.RootElement.TryGetProperty("InstallLocation", out var place) && IsInside(path, place.GetString())
                && json.RootElement.TryGetProperty("DisplayName", out var name))
            {
                return name.GetString();
            }
        }

        return null;
    });

    private static string? FromGog(string path) => Try(() =>
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var games = root.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        foreach (var id in games?.GetSubKeyNames() ?? [])
        {
            using var game = games!.OpenSubKey(id);
            if (IsInside(path, game?.GetValue("path") as string))
            {
                return game!.GetValue("gameName") as string;
            }
        }

        return null;
    });

    /// <summary>Eine kaputte oder gesperrte Bibliothek soll die Aufnahme nicht stören, dann hilft eben der nächste Weg.</summary>
    private static string? Try(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or JsonException or ArgumentException or InvalidOperationException)
        {
            Log.Write($"Spiele-Bibliothek nicht gelesen: {ex.Message}");
            return null;
        }
    }

    private static bool IsInside(string path, string? folder) => !string.IsNullOrWhiteSpace(folder)
        && path.StartsWith(folder.Replace('/', '\\').TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase);

    /// <summary>„D:\Steam\steamapps\common\Rust\Rust.exe“ wird zu („D:\Steam\steamapps\common“, „Rust“).</summary>
    private static (string Parent, string Name)? FolderAfter(string path, string[] markers)
    {
        foreach (var marker in markers)
        {
            var start = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            var name = start + marker.Length;
            var end = start < 0 ? -1 : path.IndexOf('\\', name);
            if (end > 0)
            {
                return (path[..(name - 1)], path[name..end]);
            }
        }

        return null;
    }

    /// <summary>Unbekanntes Programm: Name aus den Datei-Eigenschaften, sonst Fenstertitel, sonst exe.</summary>
    private static string GuessName(string path, string title)
    {
        var product = Try(() => FileVersionInfo.GetVersionInfo(path).ProductName);
        var exe = Path.GetFileNameWithoutExtension(path).Replace("-Win64-Shipping", "", StringComparison.OrdinalIgnoreCase).Replace('_', ' ');
        return Clean(product is null || EngineNames().IsMatch(product) ? null : product) ?? Clean(title) ?? exe;
    }

    /// <summary>Macht daraus einen Namen, der auch als Dateiname geht.</summary>
    private static string? Clean(string? name)
    {
        if (name is null)
        {
            return null;
        }

        var text = new StringBuilder();
        foreach (var letter in name)
        {
            if (letter is not ('®' or '™' or '©'))
            {
                text.Append(Path.GetInvalidFileNameChars().Contains(letter) ? ' ' : letter);
            }
        }

        var clean = Spaces().Replace(text.ToString(), " ").Trim(' ', '.');
        return clean.Length == 0 ? null : clean.Length <= 60 ? clean : clean[..60].Trim(' ', '.');
    }

    // Steht in den Datei-Eigenschaften, wenn der Entwickler nichts eingetragen hat
    [GeneratedRegex("Unreal|UE4|UE5|BootstrapPackagedGame|Unity|Java|Electron|Godot|Windows", RegexOptions.IgnoreCase)]
    private static partial Regex EngineNames();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static bool IsFullscreen(nint window, Rect area)
    {
        const long maximized = 0x01000000, border = 0x00800000;
        var style = GetWindowLongPtr(window, -16);
        if ((style & maximized) != 0 && (style & border) != 0)
        {
            return false; // Normales, groß gezogenes Fenster
        }

        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(window, 2), ref monitor)
            && Math.Abs(area.Left - monitor.Area.Left) <= 2 && Math.Abs(area.Top - monitor.Area.Top) <= 2
            && Math.Abs(area.Right - monitor.Area.Right) <= 2 && Math.Abs(area.Bottom - monitor.Area.Bottom) <= 2;
    }

    private static string? PathOf(uint process)
    {
        var handle = OpenProcess(0x1000, false, process); // Nur Grunddaten lesen
        if (handle == 0)
        {
            return null;
        }

        try
        {
            var text = new StringBuilder(1024);
            var length = text.Capacity;
            return QueryFullProcessImageName(handle, 0, text, ref length) ? text.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string TextOf(nint window, Func<nint, StringBuilder, int, int> read)
    {
        var text = new StringBuilder(512);
        _ = read(window, text, text.Capacity);
        return text.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Area, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect area);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern long GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int length);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder text, int length);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint process);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
