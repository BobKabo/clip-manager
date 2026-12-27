using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipManager.Views;

/// <summary>Unterordner in der Spiel-Auswahl der Bibliothek: auf- und zuklappen.</summary>
public partial class LibraryView
{
    /// <summary>Aufgeklappte Ordner in der Spiel-Auswahl (bis Clippy zugeht).</summary>
    private readonly HashSet<string> _openFolders = new(StringComparer.OrdinalIgnoreCase);

    private GameChoice? FolderChoice(string? folder) =>
        folder == null ? null : _gameChoices.FirstOrDefault(c => string.Equals(c.Folder, folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sichtbar, wenn alle Ordner darüber aufgeklappt sind.</summary>
    private bool IsShownInTree(GameChoice choice)
    {
        for (var parent = choice.ParentFolder; parent != null; parent = FolderChoice(parent)?.ParentFolder)
        {
            if (!_openFolders.Contains(parent))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Beim Öffnen der Liste: gewählten Unterordner sichtbar machen, einen einzigen Clip-Ordner gleich aufklappen.</summary>
    private void OpenFoldersToSelection()
    {
        for (var parent = _gameChoice.ParentFolder; parent != null; parent = FolderChoice(parent)?.ParentFolder)
        {
            _openFolders.Add(parent);
        }

        var roots = _gameChoices.Where(c => c.Folder != null && c.ParentFolder == null).ToList();
        if (roots.Count == 1)
        {
            _openFolders.Add(roots[0].Folder!);
        }
    }

    private static bool IsOnArrow(DependencyObject? source)
    {
        for (; source is Visual and not ListBoxItem; source = VisualTreeHelper.GetParent(source))
        {
            if (source is Border { Tag: "Arrow" })
            {
                return true;
            }
        }

        return false;
    }

    private void ToggleFolder(GameChoice choice)
    {
        if (!_openFolders.Remove(choice.Folder!))
        {
            _openFolders.Add(choice.Folder!);
        }

        // Die Liste wird neu gefüllt und stünde sonst wieder ganz oben.
        var scroll = FindScrollViewer(GameList);
        var offset = scroll?.VerticalOffset ?? 0;
        FillGameList();
        GameList.UpdateLayout();
        scroll?.ScrollToVerticalOffset(offset);
        GameList.UpdateLayout();

        var items = GameList.Items.OfType<GameChoice>().ToList();
        if (items.FirstOrDefault(c => c.SameAs(choice)) is not { } row)
        {
            return;
        }

        // Neue Unterordner ins Bild holen, der Ordner selbst bleibt dabei zu sehen.
        if (row.IsExpanded && items.LastOrDefault(c => c.ParentFolder == row.Folder) is { } last)
        {
            GameList.ScrollIntoView(last);
            GameList.UpdateLayout();
        }

        GameList.ScrollIntoView(row);

        // Der angeklickte Eintrag ist ersetzt, der neue bekommt den Fokus (für die Pfeiltasten).
        GameList.SelectedItem = row;
        GameList.UpdateLayout();
        (GameList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    /// <summary>Pfeil rechts/links klappt den Ordner auf/zu.</summary>
    private void GameList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right && GameList.SelectedItem is GameChoice { CanExpand: true } choice)
        {
            if (choice.IsExpanded == (e.Key == Key.Left))
            {
                ToggleFolder(choice);
            }

            e.Handled = true;
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScrollViewer(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
