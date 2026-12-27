using System.Windows;
using System.Windows.Controls;
using ClipManager.Core.Updates;
using ClipManager.Theme;

namespace ClipManager;

/// <summary>Kleine Dialoge im Look des Programms.</summary>
internal static class Dialogs
{
    public static Task<bool> ConfirmAsync(string title, string text, string primaryButton) =>
        Task.FromResult(new SiteDialog(title, Message(text), primaryButton, L.T("Abbrechen")).Ask() == DialogAnswer.Primary);

    public static Task InfoAsync(string title, string text)
    {
        new SiteDialog(title, Message(text), primary: null, "OK").Ask();
        return Task.CompletedTask;
    }

    /// <summary>Zwei Antworten zur Wahl: true = erste, false = zweite, null = abgebrochen.</summary>
    public static Task<bool?> AskAsync(string title, string text, string first, string second) =>
        Task.FromResult<bool?>(new SiteDialog(title, Message(text), first, L.T("Abbrechen"), second).Ask() switch
        {
            DialogAnswer.Primary => true,
            DialogAnswer.Secondary => false,
            _ => null,
        });

    public static Task ErrorAsync(string text) => InfoAsync(L.T("Das hat nicht geklappt"), text);

    private static TextBlock Message(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, LineHeight = 20, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>Fragt nach einem Text. Gibt null zurück, wenn abgebrochen wurde.</summary>
    public static Task<string?> PromptAsync(string title, string label, string initialText, string primaryButton)
    {
        var input = new TextBox { Text = initialText, MinWidth = 380 };
        input.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap, MaxWidth = 380 });
        panel.Children.Add(input);

        var answer = new SiteDialog(title, panel, primaryButton, L.T("Abbrechen")).Ask();
        return Task.FromResult(answer == DialogAnswer.Primary ? input.Text : null);
    }

    /// <summary>Zeigt Changelog-Einträge (neueste zuerst) in einem scrollbaren Dialog.</summary>
    public static Task ShowChangelogAsync(string title, IReadOnlyList<ChangelogEntry> entries)
    {
        var panel = new StackPanel();
        if (entries.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = AppUpdater.LastError ?? L.T("Keine Einträge gefunden. Bist du online?"), TextWrapping = TextWrapping.Wrap });
        }

        foreach (var entry in entries)
        {
            var header = $"Version {entry.Version.ToString(3)}{(entry.IsBeta ? $" (Beta{(entry.Prs is { } prs ? " " + prs : "")})" : "")}";
            if (entry.Date is { } date)
            {
                header += "  ·  " + date.ToLocalTime().ToString(L.T("dd.MM.yyyy"), L.Culture);
            }

            var heading = new TextBlock
            {
                Text = header,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 20, 0, 6),
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "SiteSignalBrush");
            panel.Children.Add(heading);

            var lines = entry.Lines.Count > 0 ? entry.Lines : new[] { L.T("Kleine Verbesserungen.") };
            foreach (var line in lines)
            {
                var bullet = line.StartsWith("• ", StringComparison.Ordinal);
                panel.Children.Add(new TextBlock
                {
                    Text = line,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(bullet ? 8 : 0, 2, 0, 2),
                    LineHeight = 20,
                });
            }
        }

        // Feste Breite, damit die Zeilen umbrechen; bei vielen Versionen scrollt nur die Liste
        var list = new ScrollViewer
        {
            Content = panel,
            Width = 540,
            MaxHeight = 460,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 12, 0),
        };
        new SiteDialog(title, list, primary: null, L.T("Schließen")).Ask();
        return Task.CompletedTask;
    }
}
