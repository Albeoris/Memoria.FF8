using System.Diagnostics;
using Xunit;

namespace Memoria.FF8;

public sealed class BattleFrameCanonicalTransitionTests
{
    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public void FirstLaterSlotSharesCanonicalIntervalAfterAnUnavailableRecording(int displayRate)
    {
        const long currentCallback = 107;
        long presentedAt = Stopwatch.Frequency;
        BattleSceneRecordedPhase displayed = new(currentCallback - 1, 21, currentCallback, 22, 0.375f);
        long origin = BattleFrameTimeline.AlignToDisplayedPhase(presentedAt, currentCallback, displayed);
        BattleFrameTimeline timeline = new(currentCallback, origin, displayRate);
        object generation = new();
        BattleSceneEndpoint previous = Endpoint(generation, currentCallback - 1, origin);
        BattleSceneEndpoint current = Endpoint(generation, currentCallback, origin);
        BattleSceneFrameWindow window = new(null, previous, current);

        Assert.True(timeline.TrySampleWindow(presentedAt, window, out _, out _, out float blocked));
        Assert.True((previous.Source.Callback, blocked).CompareTo(displayed.Position) <= 0);

        long nextDisplay = presentedAt + (Stopwatch.Frequency + displayRate - 1) / displayRate;
        Assert.True(timeline.TrySampleWindow(nextDisplay, window, out BattleSceneEndpoint? nextEarlier, out BattleSceneEndpoint? nextCurrent, out float nextPhase));
        Assert.Same(previous, nextEarlier);
        Assert.Same(current, nextCurrent);
        Assert.True((previous.Source.Callback, nextPhase).CompareTo(displayed.Position) > 0);
        Assert.Equal(nextPhase, timeline.At(timeline.SlotAt(nextDisplay)).Phase);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public void MissingLaterNativeEndpointWaitsForPublicationWithoutChangingTheInterval(int displayRate)
    {
        const long currentCallback = 107;
        long presentedAt = Stopwatch.Frequency;
        BattleSceneRecordedPhase displayed = new(currentCallback - 1, 21, currentCallback, 22, 0.95f);
        long origin = BattleFrameTimeline.AlignToDisplayedPhase(presentedAt, currentCallback, displayed);
        BattleFrameTimeline timeline = new(currentCallback, origin, displayRate);
        object generation = new();
        BattleSceneEndpoint previous = Endpoint(generation, currentCallback - 1, origin);
        BattleSceneEndpoint current = Endpoint(generation, currentCallback, origin);
        long nextDisplay = presentedAt + (Stopwatch.Frequency + displayRate - 1) / displayRate;

        Assert.False(timeline.TrySampleWindow(nextDisplay, new(null, previous, current), out _, out _, out _));
        BattleSceneEndpoint next = Endpoint(generation, currentCallback + 1, nextDisplay);
        Assert.True(timeline.TrySampleWindow(nextDisplay, new(previous, current, next), out BattleSceneEndpoint? nextEarlier, out BattleSceneEndpoint? nextCurrent, out float phase));
        Assert.Same(current, nextEarlier);
        Assert.Same(next, nextCurrent);
        Assert.True((current.Source.Callback, phase).CompareTo(displayed.Position) > 0);
    }

    private static BattleSceneEndpoint Endpoint(object generation, long callback, long timestamp) => new(new(generation, callback, null, null, default), timestamp, callback);
}
