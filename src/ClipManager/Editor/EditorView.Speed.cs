using ClipManager.Core.Editing;

namespace ClipManager.Editor;

/// <summary>Zeitlupe/Zeitraffer: Tempo-Stellen anlegen, ändern, löschen.</summary>
public partial class EditorView
{
    /// <summary>Neue Tempo-Stelle von start bis end (aus einem Menü nach dem Aufziehen eines Bereichs).</summary>
    private async Task NewSpeedAsync(TimeSpan start, TimeSpan end)
    {
        var choice = await SpeedDialog.ShowAsync($"Tempo ändern – {TimeText.Format(end - start)} ausgewählt", end - start, null);
        if (choice.Apply)
        {
            _timeline?.SetSpeedRange(start, end, choice.Speed, choice.RampIn, choice.RampOut, choice.Smooth);
        }
    }

    /// <summary>Tempo-Stelle bei time ändern (Fenster mit den bisherigen Werten).</summary>
    private async Task EditSpeedAsync(TimeSpan time)
    {
        if (_timeline?.SpeedRangeAt(time) is not { } current)
        {
            return;
        }

        var choice = await SpeedDialog.ShowAsync("Tempo ändern", current.Range.Duration, current);
        if (choice.Reset)
        {
            _timeline?.RemoveSpeedAt(time);
        }
        else if (choice.Apply)
        {
            _timeline?.ChangeSpeedAt(time, choice.Speed, choice.RampIn, choice.RampOut, choice.Smooth);
        }
    }

    /// <summary>Klick oder Rechtsklick auf eine Tempo-Stelle: ändern oder löschen.</summary>
    private void ShowSpeedMenu(TimeSpan time)
    {
        if (_timeline?.SpeedRangeAt(time) is not { } current)
        {
            return;
        }

        var name = current.IsSlow ? "Zeitlupe" : "Zeitraffer";
        ShowMenu(
            ($"{name} ändern ({SpeedRange.Format(current.Speed)}) …", Wpf.Ui.Controls.SymbolRegular.TopSpeed24, () => _ = EditSpeedAsync(time)),
            ($"{name} löschen", Wpf.Ui.Controls.SymbolRegular.Delete24, () => _timeline?.RemoveSpeedAt(time)),
            ("Ab hier abspielen", Wpf.Ui.Controls.SymbolRegular.Play24, () =>
            {
                Seek(current.Range.Start);
                SetPlaying(true);
            }));
    }

    /// <summary>Menüeintrag "Tempo ändern …" für einen aufgezogenen Bereich.</summary>
    private (string, Wpf.Ui.Controls.SymbolRegular, Action) SpeedMenuItem(TimeSpan start, TimeSpan end) =>
        ($"Zeitlupe / Zeitraffer ({TimeText.Format(end - start)}) …", Wpf.Ui.Controls.SymbolRegular.TopSpeed24, () => _ = NewSpeedAsync(start, end));
}
