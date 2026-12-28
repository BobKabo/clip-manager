namespace ClipManager.Core.Media;

public enum PlayerRecoveryStep
{
    /// <summary>Dieselbe Datei neu öffnen und an derselben Stelle weitermachen.</summary>
    Reopen,

    /// <summary>Mit einer umgewandelten Kopie weitermachen (<see cref="PlayableCopies"/>).</summary>
    UseCopy,

    /// <summary>Aufgeben und die Meldung zeigen.</summary>
    ShowError,
}

/// <summary>Was der Editor tut, wenn der Windows-Player mitten im Clip aussteigt.</summary>
public static class PlayerRecovery
{
    /// <param name="failures">Der wievielte Ausfall mit dieser Datei es ist (ab 1).</param>
    /// <param name="copyTried">Es läuft schon die Kopie, oder sie ließ sich nicht erstellen.</param>
    public static PlayerRecoveryStep Next(int failures, bool copyTried) =>
        failures <= 1 ? PlayerRecoveryStep.Reopen
        : copyTried ? PlayerRecoveryStep.ShowError
        : PlayerRecoveryStep.UseCopy;
}
