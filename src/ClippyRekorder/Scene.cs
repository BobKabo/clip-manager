using System.Text.Json.Nodes;
using ClippyRekorder.Native;

namespace ClippyRekorder;

/// <summary>Das Bild: die Spielaufnahme, darunter auf Wunsch der Bildschirm. Zu sehen ist immer nur eins davon.</summary>
internal sealed class Scene : IDisposable
{
    private const int ScaleInner = 2;

    private readonly nint _scene;
    private nint _monitor, _monitorItem, _gameItem;
    private bool _monitorShown;
    private string _window = "";

    public Scene(Settings settings, VideoSize size)
    {
        _scene = Obs.obs_scene_create("Clippy");
        if (settings.Picture != Picture.Game)
        {
            var options = (JsonObject)settings.MonitorSettings.DeepClone();
            options["monitor_id"] = settings.Monitor.Length > 0 ? settings.Monitor : Screen.PrimaryId();
            _monitor = Create(Platform.MonitorCapture, "Bildschirm", options);
            _monitorItem = Add(_monitor, size);
            _monitorShown = true;
        }

        if (settings.Picture != Picture.Monitor)
        {
            Game = Create(Platform.GameCapture, "Spiel", GameOptions(settings, ""));
            _gameItem = Add(Game, size);
        }

        GameOnly = settings.Picture == Picture.Game;
        Obs.obs_set_output_source(0, Obs.obs_scene_get_source(_scene));
    }

    /// <summary>Quelle der Spielaufnahme (Bild und Ton), 0 = nur der Bildschirm.</summary>
    public nint Game { get; private set; }

    /// <summary>Ohne Spiel gibt es gar kein Bild.</summary>
    public bool GameOnly { get; }

    /// <summary>
    /// Bewusst nicht „jede Vollbildanwendung“: Damit nimmt OBS auch Browser, Videoplayer und Clippy selbst auf.
    /// Das Fenster sucht <see cref="GameFinder"/> aus.
    /// </summary>
    private static JsonObject GameOptions(Settings settings, string window)
    {
        var options = (JsonObject)settings.GameSettings.DeepClone();
        options["capture_mode"] = "window";
        options["window"] = window;
        options["priority"] = 2; // Findet das Fenster über die exe, der Titel darf sich ändern
        options["capture_audio"] = true;
        return options;
    }

    public void SetWindow(Settings settings, Game? game)
    {
        var window = game is null ? "" : $"{Encode(game.Title)}:{Encode(game.WindowClass)}:{Encode(game.Exe)}";
        if (Game == 0 || window == _window)
        {
            return;
        }

        _window = window;
        var data = ObsCore.Data(GameOptions(settings, window));
        Obs.obs_source_update(Game, data);
        Obs.obs_data_release(data);
    }

    /// <summary>So schreibt OBS Fenster auf („Titel:Klasse:exe“).</summary>
    private static string Encode(string text) => text.Replace("#", "#22").Replace(":", "#3A");

    /// <summary>Hat OBS gerade wirklich das Bild vom Spiel?</summary>
    public bool IsGameHooked
    {
        get
        {
            var hooked = false;
            if (Game != 0)
            {
                Obs.Call(Obs.obs_source_get_proc_handler(Game), "get_hooked", (ref Obs.CallData data) => hooked = Obs.AnswerBool(ref data, "hooked"));
            }

            return hooked;
        }
    }

    /// <summary>Ist das Spiel im Bild, muss der Bildschirm darunter nicht auch noch aufgenommen werden.</summary>
    public void ShowMonitor(bool show)
    {
        if (_monitorItem != 0 && _monitorShown != show)
        {
            _monitorShown = show;
            Obs.obs_sceneitem_set_visible(_monitorItem, show);
        }
    }

    private static nint Create(string id, string name, JsonObject options)
    {
        var data = ObsCore.Data(options);
        var source = Obs.obs_source_create(id, name, data, 0);
        Obs.obs_data_release(data);
        return source != 0 ? source : throw new RecorderException("Der Aufnahme-Kern ist unvollständig. Installier Clippy bitte neu.");
    }

    private nint Add(nint source, VideoSize size)
    {
        var item = Obs.obs_scene_add(_scene, source);
        var bounds = new Obs.Vec2 { X = size.BaseWidth, Y = size.BaseHeight };
        Obs.obs_sceneitem_set_bounds_type(item, ScaleInner);
        Obs.obs_sceneitem_set_bounds(item, ref bounds);
        return item;
    }

    public void Dispose()
    {
        Obs.obs_set_output_source(0, 0);
        foreach (var item in new[] { _gameItem, _monitorItem })
        {
            if (item != 0)
            {
                Obs.obs_sceneitem_remove(item);
            }
        }

        Obs.obs_scene_release(_scene);
        foreach (var source in new[] { Game, _monitor })
        {
            if (source != 0)
            {
                Obs.obs_source_release(source);
            }
        }

        (Game, _monitor, _gameItem, _monitorItem) = (0, 0, 0, 0);

        // Ohne Warten hält der alte Spiel-Haken das Spiel noch fest, und der neue kommt nicht dran
        Obs.obs_wait_for_destroy_queue();
    }
}

/// <summary>Zum Testen läuft die Aufnahme auch unter Linux, dort heißen die Quellen anders.</summary>
internal static class Platform
{
    public static string MonitorCapture => OperatingSystem.IsWindows() ? "monitor_capture" : "xshm_input";

    /// <summary>Unter Linux gibt es keine Spielaufnahme, dort steht ein Fensterfoto dafür.</summary>
    public static string GameCapture => OperatingSystem.IsWindows() ? "game_capture" : "xcomposite_input";
}
