using System.Windows;
using Wpf.Ui.Controls;

namespace ClipManager.Views;

/// <summary>
/// Eintrag in der Spiel-Auswahl der Bibliothek (ersetzt „Alle Ordner“): Alle Spiele, ein Spiel, „Nicht erkannt“,
/// darunter die Clip-Ordner mit ihren Unterordnern zum Aufklappen. Überschriften sind nicht wählbar.
/// </summary>
public sealed record GameChoice(string Label, string? Game = null, string? Folder = null, int? Count = null, bool IsHeader = false, bool IsCurrent = false)
{
    /// <summary>Icon des Spiels (nur, wenn Spiel-Icons an sind).</summary>
    public GameIcon? Icon { get; init; }

    /// <summary>Symbol für Einträge ohne Spiel (Alle Spiele, Nicht erkannt, Ordner).</summary>
    public SymbolRegular Symbol { get; init; }

    /// <summary>Ordner darüber (nur bei Unterordnern).</summary>
    public string? ParentFolder { get; init; }

    /// <summary>Tiefe in der Ordner-Liste (0 = Clip-Ordner).</summary>
    public int Depth { get; init; }

    /// <summary>Hat Unterordner, zeigt also einen Pfeil zum Aufklappen.</summary>
    public bool CanExpand { get; init; }

    public bool IsExpanded { get; init; }

    /// <summary>Platz für den Pfeil frei halten, damit alle Ordner untereinander stehen.</summary>
    public bool HasArrowSpace { get; init; }

    /// <summary>Kleiner Zusatz hinter dem Namen (bei der Suche: in welchem Ordner der Unterordner liegt).</summary>
    public string Hint { get; init; } = string.Empty;

    public Thickness Indent => new(Depth * 16, 0, 0, 0);

    public bool HasIcon => Icon != null;

    public bool HasSymbol => Symbol != SymbolRegular.Empty;

    public string CountText => Count is { } n ? n.ToString() : string.Empty;

    public bool IsSelectable => !IsHeader;

    /// <summary>Gleiche Auswahl (für das Wiederherstellen nach dem Neuladen der Liste).</summary>
    public bool SameAs(GameChoice? other) =>
        other != null && !IsHeader && !other.IsHeader
        && string.Equals(Game, other.Game, StringComparison.Ordinal)
        && string.Equals(Folder, other.Folder, StringComparison.OrdinalIgnoreCase);
}
