using System.Windows;
using System.Windows.Input;

namespace ClipManager.Editor;

/// <summary>
/// Titelleiste für kleine Fenster mit einem ganz normalen Schließen-Knopf. Die Leiste von WPF-UI meldet ihren Knopf an Windows
/// als Teil des Fensterrahmens und wertet Mausklicks selbst aus. Im Export-Fenster flackerte er deshalb und nahm Klicks nicht an (Kev, 23.12.2026).
/// </summary>
public partial class DialogTitleBar : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(DialogTitleBar),
        new PropertyMetadata(string.Empty, (d, e) => ((DialogTitleBar)d).TitleText.Text = ((string)e.NewValue).Replace("ß", "ss").ToUpper()));

    public DialogTitleBar()
    {
        InitializeComponent();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    private void Bar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            Window.GetWindow(this)?.DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
