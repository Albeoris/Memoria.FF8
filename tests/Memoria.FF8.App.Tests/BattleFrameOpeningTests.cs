using Memoria.FF8.Runtime;
using Xunit;

namespace Memoria.FF8;

public sealed class BattleFrameOpeningTests
{
    [Fact]
    public void OpeningPreparationStopsOnFirstCompleteFrameOrAfterTwoNativeIntervals()
    {
        TimeSpan limit = BattlePresentationTiming.ElapsedForCallbacks(2);
        Assert.True(RecreateGame.CanContinueOpeningRecording(false, TimeSpan.Zero));
        Assert.True(RecreateGame.CanContinueOpeningRecording(false, limit - TimeSpan.FromTicks(1)));
        Assert.False(RecreateGame.CanContinueOpeningRecording(true, TimeSpan.Zero));
        Assert.False(RecreateGame.CanContinueOpeningRecording(false, limit));
    }

    [Fact]
    public void OpeningPreparationFollowsTheWipeTargetUploadAndStageOwners()
    {
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(107, 107, true, true, false));
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(107, 107, false, false, false));
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(107, 107, false, true, true));
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(107, null, false, true, false));
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(null, null, false, true, false));
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(107, 113, false, true, false));
        Assert.True(RecreateGame.CanWarmUpOpeningRecording(107, 107, false, true, false));
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(107, 113, false, true, false));
        Assert.False(RecreateGame.CanWarmUpOpeningRecording(107, 107, false, true, true));
    }
}
