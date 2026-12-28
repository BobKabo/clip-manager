using ClipManager.Core.Toast;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClipManager.Core;
using ClipManager.Core.Library;
using ClipManager.Core.Media;
using ClipManager.Core.Settings;
using ClipManager.Core.Splash;
using ClipManager.Theme;

namespace ClipManager;

public partial class App : Application
{
    public static SettingsStore SettingsStore { get; private set; } = null!;

    public static LibraryDb Db { get; private set; } = null!;

    public static ThumbnailCache Thumbnails { get; private set; } = null!;

    public static FilmstripCache Filmstrips { get; private set; } = null!;

    public static AudioTrackCache AudioTracks { get; private set; } = null!;

    /// <summary>Kopien fürs Abspielen, wenn der Windows-Player das Format nicht kann (WebM).</summary>
    public static PlayableCopies PlayableCopies { get; private set; } = null!;

    /// <summary>Hier landen Exporte, bis man sie speichert (Reinziehen/Kopieren braucht keine zweite Datei).</summary>
    public static string ExportTempFolder => Path.Combine(Path.GetTempPath(), AppIdentity.DataFolder, "Export");

    public static IProcessRunner ProcessRunner { get; } = new ProcessRunner();

    public static AppSettings Settings { get; private set; } = null!;

    /// <summary>Standard-Ort des Zwischenspeichers: %LocalAppData%\Clippy-eyt.</summary>
    public static string DefaultCacheRoot { get; private set; } = "";

    /// <summary>Aktueller Ort des Zwischenspeichers (Tonspuren in "audio", Bilder in "thumbs").</summary>
    public static string CacheRoot
    {
        get
        {
            var custom = Settings.CacheFolder;
            // Eigener Ordner auf einem Laufwerk, das gerade fehlt (z.B. USB-Platte): Standard nehmen.
            if (!string.IsNullOrWhiteSpace(custom) && Path.GetPathRoot(custom) is { Length: > 0 } drive && !Directory.Exists(drive))
            {
                return DefaultCacheRoot;
            }

            return Core.Storage.CacheFolder.Resolve(custom, DefaultCacheRoot);
        }
    }

    /// <summary>Zwischenspeicher (neu) an <see cref="CacheRoot"/> einrichten, z.B. nach dem Ändern des Ordners.</summary>
    public static void ApplyCacheRoot()
    {
        var root = CacheRoot;
        Thumbnails = new ThumbnailCache(Path.Combine(root, Core.Storage.CacheFolder.ThumbsFolder), ProcessRunner);
        Filmstrips = new FilmstripCache(Path.Combine(root, Core.Storage.CacheFolder.ThumbsFolder), ProcessRunner);
        AudioTracks = new AudioTrackCache(Path.Combine(root, Core.Storage.CacheFolder.AudioFolder), ProcessRunner)
        {
            MaxBytes = Settings.AudioCacheMaxBytes(),
        };
        PlayableCopies = new PlayableCopies(AudioTracks.Directory);
    }

    /// <summary>
    /// Ordner, in dem die ClipManager.exe liegt. Bewusst über den Prozesspfad und nicht über
    /// AppContext.BaseDirectory, das bei Single-File-Programmen auf einen Entpack-Ordner zeigen kann.
    /// </summary>
    public static string AppDirectory =>
        Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } dir ? dir : AppContext.BaseDirectory;

    /// <summary>
    /// True, wenn das Programm aus einem Temp-Ordner läuft, z.B. weil es direkt aus der ZIP-Datei
    /// gestartet wurde, ohne sie zu entpacken. Dann fehlt der ffmpeg-Ordner daneben.
    /// </summary>
    public static bool RunsFromTempFolder =>
        AppDirectory.StartsWith(Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Standard-Exportordner, falls in den Einstellungen keiner gewählt ist.</summary>
    public static string DefaultExportFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clip Manager Exporte");

    public static string ExportFolder =>
        string.IsNullOrWhiteSpace(Settings.ExportFolder) ? DefaultExportFolder : Settings.ExportFolder;

    public static string LogFolder => Path.GetDirectoryName(Log.FilePath) ?? AppDirectory;

    /// <summary>Leichte KI fürs Verfolgen (kommt mit dem Programm).</summary>
    public static string VitModelPath => Path.Combine(AppDirectory, "Ki", "vittrack.onnx");

    /// <summary>Hier landet SAM 2, wenn man es einschaltet (fester Ort, nicht im verschiebbaren Zwischenspeicher).</summary>
    public static string Sam2Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.DataFolder, "ki", "sam2");

    private static Task<FfmpegStatus>? _ffmpegStatus;

    /// <summary>FFmpeg- und GPU-Prüfung, nur einmal pro Programmstart (der GPU-Test dauert ein paar Sekunden).</summary>
    public static Task<FfmpegStatus> GetFfmpegStatusAsync() =>
        _ffmpegStatus ??= new FfmpegProbe(ProcessRunner).CheckAsync(LocateFfmpeg());

    /// <summary>Akzentfarbe von Windows als #RRGGBB.</summary>
    public static string WindowsAccent()
    {
        try
        {
            var c = Wpf.Ui.Appearance.ApplicationAccentColorManager.GetColorizationColor();
            return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }
        catch (Exception ex)
        {
            Log.Error("Windows-Akzentfarbe konnte nicht gelesen werden", ex);
            return "#3DA5FF";
        }
    }

    public static void SaveSettings() => SettingsStore.Save(Settings);

    /// <summary>Zuletzt gesetzte Akzent-Farben (gleich = nichts zu tun, z.B. beim Ziehen am Richtungs-Regler).</summary>
    private static string? _accentSignature;

    /// <summary>
    /// Farbe anwenden: das Lime von eyt.to, eine gewählte Farbe, die von Windows oder (mit eigenem Farbverlauf) dessen
    /// bunteste Farbe. Alle anderen Töne mischt <see cref="SiteTheme"/> daraus.
    /// WPF-UI legt seine Pinsel (Knöpfe, Haken, Schalter, Regler …) nur einmal an und färbt sie beim Wechsel nicht um.
    /// Deshalb werden alle Pinsel hier selbst neu gesetzt; die Oberfläche holt sie sich sofort neu.
    /// </summary>
    public static void ApplyAccent(bool force = false)
    {
        var palette = AccentColors.PaletteOf(AccentColors.Stops(Settings, WindowsAccent()));
        var look = Settings?.Look ?? new LookSettings();
        var signature = palette.Signature + look.Signature;
        if (!force && signature == _accentSignature)
        {
            return;
        }

        _accentSignature = signature;
        try
        {
            // Farb-Schlüssel von WPF-UI (und Schrift auf Akzent) mit der festen Akzentfarbe
            var shades = palette.Main;
            Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(
                ToColor(shades.System), ToColor(shades.Primary), ToColor(shades.Secondary), ToColor(shades.Tertiary));
        }
        catch (Exception ex)
        {
            Log.Error("Akzentfarbe konnte nicht gesetzt werden", ex);
        }

        // Alles auf einmal austauschen: ein eigenes Wörterbuch zuletzt eingehängt hat Vorrang vor dem Design von WPF-UI.
        // Schlüssel, die WPF-UI direkt in die App-Ressourcen schreibt, werden dort entfernt, damit unsere gelten.
        Colors = SiteColors.From(palette.Main.Primary, look.Background, look.Text);
        var dictionary = SiteTheme.Create(Colors, look, DesignImages);
        var resources = Current.Resources;
        foreach (var key in dictionary.Keys)
        {
            if (resources.Contains(key))
            {
                resources.Remove(key);
            }
        }

        if (_accentDictionary != null)
        {
            resources.MergedDictionaries.Remove(_accentDictionary);
        }

        _accentDictionary = dictionary;
        resources.MergedDictionaries.Add(dictionary);
        ToastMini.AccentChanged();
    }

    private static ResourceDictionary? _accentDictionary;

    /// <summary>Eigene Bilder für Logo und Icons.</summary>
    public static DesignImages DesignImages { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppIdentity.DataFolder, "Design-Bilder"));

    /// <summary>Aktuelle Farben, für alles, was im Code gezeichnet wird (Hintergrund, Zeitleiste, Startbildschirm).</summary>
    public static SiteColors Colors { get; private set; } = SiteColors.From(null);

    private static System.Windows.Media.Color ToColor(string hex) =>
        (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);

    public static FfmpegPaths? LocateFfmpeg() =>
        FfmpegLocator.Locate(Settings.FfmpegPath, AppDirectory, Environment.GetEnvironmentVariable("PATH"));

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unbeobachteter Fehler in Hintergrundaufgabe", args.Exception);
            args.SetObserved();
        };

        var localDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.DataFolder);
        Log.FilePath = Path.Combine(localDir, "log.txt");

        // Für „Mit Adminrechten aufnehmen“ startet Clippy sich selbst, macht nur das und geht wieder zu
        if (Recording.AdminSetup.RunIfAsked(e.Args) is { } done)
        {
            Shutdown(done);
            return;
        }

        WaitForRestart(e.Args);

        // Läuft Clippy schon? Dann das offene Fenster nach vorne holen statt ein zweites zu öffnen.
        _openRecorder = e.Args.Contains("--aufnahme");
        if (!SingleInstance.TryStart(_openRecorder, OnSecondStart))
        {
            Log.Info("Clippy läuft schon, das offene Fenster wird nach vorne geholt");
            Shutdown();
            return;
        }

        Log.Info($"Start, Version {AppUpdater.CurrentVersionText}, Ordner {AppDirectory} (BaseDirectory {AppContext.BaseDirectory})");

        ApplyLanguage();

        // Einstellungen zuerst (geht schnell): da steht drin, welcher Startbildschirm kommt.
        LoadSettings();
        var splash = ShowSplash();
        _ = StartAsync(splash, localDir);
    }

    /// <summary>Gleich nach dem Start Einstellungen → Aufnahme zeigen (<c>--aufnahme</c>, vom Symbol der Aufnahme neben der Uhr).</summary>
    private bool _openRecorder;

    private void OnSecondStart(bool recorderPage)
    {
        if (MainWindow is not ClipManager.MainWindow { IsLoaded: true } main)
        {
            _openRecorder |= recorderPage; // Startet noch
            return;
        }

        SingleInstance.BringToFront(main);
        if (recorderPage)
        {
            main.ShowRecorder();
        }
    }

    private static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppIdentity.DataFolder);

    /// <summary>„de“ oder „en“ für eine Einstellung (null = wie Windows).</summary>
    public static string LanguageFor(string? setting) => L.Resolve(setting, CultureInfo.CurrentUICulture);

    private static void ApplyLanguage()
    {
        SettingsStore = new SettingsStore(Path.Combine(DataFolder, "settings.json"));
        var language = LanguageFor(SettingsStore.ReadLanguage());
        L.Set(language);
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = L.Culture;
        try
        {
            // Für die Aufnahme und das Mini-Programm
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(Path.Combine(DataFolder, L.FileName), language);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Sprache weitergeben", ex);
        }
    }

    /// <summary>
    /// Ab hier ist das Fenster zu und alles gespeichert. Hängt danach noch etwas (z.B. ein Ton-Treiber), liefe Clippy unsichtbar weiter:
    /// Ein neuer Start ginge nicht, und das Update käme nicht an die Dateien.
    /// </summary>
    public static void EndForSure()
    {
        new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(15));
            Log.Info("Clippy hängt beim Beenden und wird hart beendet");
            Process.GetCurrentProcess().Kill();
        }) { IsBackground = true, Name = "Clippy-Ende" }.Start();
    }

    private const string RestartArgument = "--neustart";

    /// <summary>Clippy neu starten, samt Aufnahme und Mini-Programm (die startet das neue Clippy wieder).</summary>
    public static async Task RestartAsync()
    {
        await ToastMini.StopAsync();
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{RestartArgument} {Environment.ProcessId}")
        {
            UseShellExecute = false,
            WorkingDirectory = AppDirectory,
        });
        Current.Shutdown();
    }

    /// <summary>Nach <see cref="RestartAsync"/>: warten, bis das alte Clippy zu ist.</summary>
    private static void WaitForRestart(string[] args)
    {
        if (args is not [RestartArgument, var id] || !int.TryParse(id, out var processId))
        {
            return;
        }

        try
        {
            using var old = Process.GetProcessById(processId);
            old.WaitForExit(15000);
        }
        catch (ArgumentException)
        {
            // Ist schon zu
        }
    }

    /// <summary>Die mitgelieferten Clip-Töne liegen an einem festen Ort, der auch nach einem Umzug von Clippy noch stimmt.</summary>
    private static void CopyClipSounds()
    {
        try
        {
            Core.Obs.ObsScripts.Sync(Path.Combine(AppDirectory, "obs"), Core.Obs.ObsScripts.DefaultTarget);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Clip-Töne kopieren", ex);
        }
    }

    private static void LoadSettings()
    {
        try
        {
            Settings = SettingsStore.Load();
        }
        catch (Exception ex)
        {
            // Wird in StartAsync nochmal versucht, dort mit Meldung.
            Log.Error("Einstellungen konnten nicht gelesen werden", ex);
        }
    }

    /// <summary>Farben eines Startbildschirms. Der von eyt.to nimmt die Farbe des Programms, solange man ihm keine eigene gegeben hat.</summary>
    public static IReadOnlyList<string> SplashColors(SplashDesign design)
    {
        var settings = Settings?.Splash ?? new SplashSettings();
        return design.Id == SplashDesigns.Eyt && Settings != null && !settings.HasOwnColors(design)
            ? new[] { SiteColors.From(AccentColors.PaletteOf(AccentColors.Stops(Settings, WindowsAccent())).Main.Primary).Signal }
            : settings.ColorsFor(design);
    }

    private static Splash.SplashHost? ShowSplash()
    {
        try
        {
            var settings = Settings?.Splash ?? new SplashSettings();
            var design = SplashDesigns.Pick(settings, Random.Shared);
            if (settings.IsRandom && Settings != null)
            {
                settings.LastRandom = design.Id;
                try
                {
                    SaveSettings();
                }
                catch (Exception ex)
                {
                    // Dann kommt derselbe vielleicht nochmal, mehr nicht.
                    Log.Error("Letzten Startbildschirm merken", ex);
                }
            }

            return Splash.SplashHost.Start(design.Id, SplashColors(design).ToList(), AppUpdater.CurrentVersionText);
        }
        catch (Exception ex)
        {
            // Ohne Startbildschirm geht es auch.
            Log.Error("Startbildschirm konnte nicht angezeigt werden", ex);
            return null;
        }
    }

    /// <summary>Lädt alles Nötige, zeigt dabei die Schritte im Startbildschirm und öffnet dann das Hauptfenster.</summary>
    private async Task StartAsync(Splash.SplashHost? splash, string localDir)
    {
        // Kurz warten, damit der Startbildschirm gezeichnet wird, bevor gearbeitet wird.
        async Task Step(string text, double percent)
        {
            splash?.SetStep(text, percent);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
        }

        try
        {
            await Step(L.T("Einstellungen laden …"), 12);
            Settings ??= SettingsStore.Load();
            if (Settings.NewClipsSince == null)
            {
                // Erster Start mit "NEU"-Markierung: nur Clips ab jetzt gelten als neu.
                Settings.NewClipsSince = DateTime.UtcNow;
                SaveSettings();
            }
            Db = LibraryDb.OpenOrSetAside(Path.Combine(DataFolder, "library.db"), DateTime.Now, out var brokenLibrary);

            await Step(L.T("Zwischenspeicher vorbereiten …"), 25);
            DefaultCacheRoot = localDir;
            ApplyCacheRoot();
            await Task.Run(() => AudioTracks.Cleanup());
            await Task.Run(CleanupExportTemp);
            await Task.Run(CopyClipSounds);
            Recording.OwnRecorder.TakeOverOldSettings();
            ToastMini.OnStartup();

            await Step(L.T("FFmpeg suchen …"), 40);
            var ffmpeg = LocateFfmpeg();
            Log.Info(ffmpeg == null ? "FFmpeg nicht gefunden" : $"FFmpeg: {ffmpeg.Ffmpeg}, ffprobe: {ffmpeg.Ffprobe ?? "fehlt"}");

            // Grafikkarten-Test läuft im Hintergrund weiter; höchstens kurz darauf warten.
            await Step(L.T("Grafikkarte prüfen …"), 55);
            await Task.WhenAny(GetFfmpegStatusAsync(), Task.Delay(1500));

            await Step(L.T("Clips einlesen …"), 75);
            // Farben vor dem ersten Fenster setzen: im Code gebaute Symbole übernehmen später geänderte Farben nicht
            ApplyAccent();
            if (!SettingsStore.HasBackup)
            {
                await Task.Run(() => DesignImages.RemoveUnused(Settings.Look.Images()));
            }

            var window = new MainWindow();
            await Task.WhenAny(window.FirstLoad, Task.Delay(5000));

            await Step(L.T("Fertig"), 100);

            // Animation zu Ende spielen lassen, dann verschwindet sie über dem Hauptfenster.
            if (splash != null)
            {
                await splash.WaitUntilFinishedAsync();
            }

            MainWindow = window;
            window.Show();
            window.Activate();
            if (_openRecorder)
            {
                window.ShowRecorder();
            }

            splash?.BeginExit();
            await TellBrokenFilesAsync(brokenLibrary);
        }
        catch (Exception ex)
        {
            Log.Error("Fehler beim Start", ex);
            splash?.Close();
            MessageBox.Show(
                L.F($"Clippy konnte nicht starten:\n\n{ex.Message}"),
                "Clippy",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
        }
    }

    /// <summary>Etwas war kaputt und liegt jetzt beiseite. Nicht verschweigen: Sonst wundert man sich, wo die Sterne sind.</summary>
    private static async Task TellBrokenFilesAsync(string? library)
    {
        if (library is not null)
        {
            await Dialogs.InfoAsync(L.T("Bibliothek war kaputt"),
                L.T("Die Datei mit Favoriten, Schnitten, Namen und Kategorien ließ sich nicht mehr lesen. Clippy fängt damit leer an. Deine Videos sind alle noch da.\n\n")
                + L.F($"Die alte Datei ist nicht gelöscht, sie liegt hier:\n{library}"));
        }

        if (Recording.OwnRecorder.BrokenConfig is { } recording)
        {
            await Dialogs.InfoAsync(L.T("Aufnahme-Einstellungen waren kaputt"),
                L.T("Clippy konnte die Einstellungen der Aufnahme nicht mehr lesen. Schau bitte unter Einstellungen → Aufnahme nach und richte sie neu ein, sonst gibt es vielleicht keine Clips.\n\n")
                + L.F($"Die alte Datei ist nicht gelöscht, sie liegt hier:\n{recording}"));
        }
    }

    /// <summary>Alte Zwischen-Exporte wegräumen (älter als 2 Tage, z.B. nur in Discord gezogen).</summary>
    private static void CleanupExportTemp()
    {
        try
        {
            // Auch liegen gebliebene Arbeitsordner (Objekt-Bilder, GIF-Zwischenvideos).
            ClipManager.Core.Storage.ExportTemp.Cleanup(ExportTempFolder, ClipManager.Core.Storage.ExportTemp.MaxAge);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Alte Exporte konnten nicht aufgeräumt werden", ex);
        }
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unbehandelter Fehler", e.Exception);
        MessageBox.Show(
            L.F($"Da ist etwas schiefgelaufen:\n\n{e.Exception.Message}"),
            "Clippy",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
