using ClipManager.Core.Media;

namespace ClipManager.Core.Tests;

public class PlayerRecoveryTests
{
    [Theory]
    [InlineData(1, false, PlayerRecoveryStep.Reopen)]
    [InlineData(2, false, PlayerRecoveryStep.UseCopy)]
    [InlineData(1, true, PlayerRecoveryStep.Reopen)]
    [InlineData(2, true, PlayerRecoveryStep.ShowError)]
    public void Next_ReopensThenCopiesThenGivesUp(int failures, bool copyTried, PlayerRecoveryStep expected) =>
        Assert.Equal(expected, PlayerRecovery.Next(failures, copyTried));
}
