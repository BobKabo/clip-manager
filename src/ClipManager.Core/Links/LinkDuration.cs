namespace ClipManager.Core.Links;

/// <summary>Wie lange ein hochgeladener Clip online bleibt. Mehr als diese Stufen nimmt Litterbox nicht an.</summary>
public static class LinkDuration
{
    /// <summary>Clip bleibt online (catbox.moe statt Litterbox).</summary>
    public const int Forever = 0;

    public const int DefaultHours = 72;

    /// <summary>Auswahl in Stunden, in der Reihenfolge der Oberfläche.</summary>
    public static IReadOnlyList<int> Choices { get; } = [1, 12, 24, 72, Forever];

    /// <summary>Unbekannte Werte (z. B. von Hand geänderte Einstellungen) werden zum Standard.</summary>
    public static int Normalize(int hours) => Choices.Contains(hours) ? hours : DefaultHours;

    public static string Label(int hours) => hours switch
    {
        Forever => "Bleibt online",
        1 => "1 Stunde online",
        24 => "1 Tag online",
        72 => "3 Tage online",
        _ => $"{hours} Stunden online",
    };

    /// <summary>Satz für Hinweise: was mit dem Clip später passiert.</summary>
    public static string Explain(int hours) => hours switch
    {
        Forever => "Er bleibt online, selbst löschen kannst du ihn nicht.",
        1 => "Nach 1 Stunde verschwindet er von selbst.",
        24 => "Nach 1 Tag verschwindet er von selbst.",
        72 => "Nach 3 Tagen verschwindet er von selbst.",
        _ => $"Nach {hours} Stunden verschwindet er von selbst.",
    };
}
