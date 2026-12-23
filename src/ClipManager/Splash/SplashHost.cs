using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipManager.Core;

namespace ClipManager.Splash;

/// <summary>
/// Der Startbildschirm als eigenes durchsichtiges Fenster. Läuft in einem eigenen Thread, damit die Animation nicht
/// stehen bleibt, während das Hauptfenster aufgebaut wird. Geht etwas schief, startet Clippy trotzdem.
/// </summary>
internal sealed class SplashHost
{
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Dispatcher? _dispatcher;
    private SplashStage? _stage;
    private Window? _window;

    private SplashHost()
    {
    }

    public static SplashHost Start(string design, IReadOnlyList<string> colors, string version)
    {
        var host = new SplashHost();
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() => host.Run(design, colors, version, ready))
        {
            IsBackground = true,
            Name = "Clippy-Startbildschirm",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(3));
        return host;
    }

    private void Run(string design, IReadOnlyList<string> colors, string version, ManualResetEventSlim ready)
    {
        try
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.UnhandledException += (_, e) =>
            {
                Log.Error("Fehler im Startbildschirm", e.Exception);
                e.Handled = true;
                End();
            };
            _stage = new SplashStage { Version = version };
            _stage.Show(design, colors);
            _stage.Finished += () => _finished.TrySetResult();
            _stage.Gone += End;
            _window = new Window
            {
                Title = "Clippy",
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/clippy.ico")),
                Width = SplashScenes.Width,
                Height = SplashScenes.Height,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                // Eigene leere Vorlage: das Fenster-Aussehen der App zeichnet sonst einen dünnen Rahmen drumherum
                Template = PlainTemplate(),
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = _stage,
            };
            _window.Closed += (_, _) => dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
            _window.Show();
            _dispatcher = dispatcher;
            ready.Set();
            var shown = System.Diagnostics.Stopwatch.StartNew();
            _stage.Finished += () => Log.Info($"Startbildschirm „{design}“ durchgelaufen nach {shown.Elapsed.TotalSeconds:0.0} s");
            Dispatcher.Run();
            Log.Info($"Startbildschirm zu nach {shown.Elapsed.TotalSeconds:0.0} s");
        }
        catch (Exception ex)
        {
            // Ohne Startbildschirm geht es auch.
            Log.Error("Startbildschirm konnte nicht angezeigt werden", ex);
        }
        finally
        {
            _dispatcher = null;
            _finished.TrySetResult();
            ready.Set();
        }
    }

    private void End()
    {
        _finished.TrySetResult();
        _window?.Close();
    }

    /// <summary>Zeigt den nächsten Ladeschritt (Text und Fortschritt 0–100).</summary>
    public void SetStep(string text, double percent) => Post(() => _stage?.SetStep(text, percent));

    /// <summary>Wartet, bis die Animation bei 100 % angekommen ist (höchstens 5 s).</summary>
    public Task WaitUntilFinishedAsync() => Task.WhenAny(_finished.Task, Task.Delay(5000));

    /// <summary>Über das Hauptfenster legen und verschwinden lassen.</summary>
    public void BeginExit() => Post(() =>
    {
        if (_window != null)
        {
            _window.Topmost = true;
            // Nicht mehr anklickbar, darunter ist schon das Programm
            _window.IsHitTestVisible = false;
        }

        _stage?.Exit();
    });

    /// <summary>Sofort weg, z.B. vor einer Fehlermeldung.</summary>
    public void Close() => Post(End);

    private void Post(Action action)
    {
        try
        {
            _dispatcher?.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // Thread ist gerade zu Ende gegangen
        }
    }

    private static System.Windows.Controls.ControlTemplate PlainTemplate() => new(typeof(Window))
    {
        VisualTree = new FrameworkElementFactory(typeof(System.Windows.Controls.ContentPresenter)),
    };
}
