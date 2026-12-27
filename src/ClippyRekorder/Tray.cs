using Forms = System.Windows.Forms;

namespace ClippyRekorder;

/// <summary>Symbol neben der Uhr. Das Einzige, was man von der Aufnahme sieht. „Öffnen“ zeigt Clippys Seite „Aufnahme“.</summary>
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripItem _clip;

    public Tray(Action clip, Action quit)
    {
        void Show() => Clippy.Open(recorderPage: true);

        var menu = new Forms.ContextMenuStrip();
        if (Clippy.IsInstalled)
        {
            menu.Items.Add(Texts.T("Aufnahme öffnen"), null, (_, _) => Show());
        }

        _clip = menu.Items.Add(Texts.T("Clip speichern"), null, (_, _) => clip());
        if (Clippy.IsInstalled)
        {
            menu.Items.Add(Texts.T("Clippy öffnen"), null, (_, _) => Clippy.Open());
        }

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Texts.T("Aufnahme beenden"), null, (_, _) => quit());

        _icon = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            ContextMenuStrip = menu,
            Text = Texts.T("Clippy Aufnahme"),
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                Show();
            }
        };
        _icon.BalloonTipClicked += (_, _) => Show();
    }

    public void Show(string text, bool canClip)
    {
        _icon.Text = text.Length <= 127 ? text : text[..127];
        _clip.Enabled = canClip;
    }

    public void Say(string text, bool warning = false) =>
        _icon.ShowBalloonTip(5000, Texts.T("Clippy Aufnahme"), text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
