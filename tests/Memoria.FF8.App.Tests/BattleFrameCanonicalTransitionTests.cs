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
        long origin = presentedAt;
        float? startingPhase = BattleFrameTimeline.ReadStartingPhase(currentCallback, displayed);
        BattleFrameTimeline timeline = new(currentCallback, origin, displayRate, startingPhase, Stopwatch.Frequency / 25);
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
        long origin = presentedAt;
        float? startingPhase = BattleFrameTimeline.ReadStartingPhase(currentCallback, displayed);
        BattleFrameTimeline timeline = new(currentCallback, origin, displayRate, startingPhase, Stopwatch.Frequency / 25);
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

    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public void InterpolationBufferBuildsWithoutReversingOrSlowingNativeCadence(int displayRate)
    {
        const long firstCallback = 107;
        long origin = Stopwatch.Frequency;
        BattleFrameTimeline live = new(firstCallback, origin, displayRate, 0.375f);
        BattleFrameTimeline buffered = new(firstCallback, origin, displayRate, 0.375f, Stopwatch.Frequency / 25);
        Assert.Equal(live.At(0).Phase, buffered.At(0).Phase);
        double previous = 0;
        for (int slot = 0; slot < displayRate; slot++)
        {
            BattleFrameSample frame = buffered.At(slot);
            Assert.Equal(live.At(slot).Deadline, frame.Deadline);
            double position = frame.Callback + frame.Phase;
            Assert.True(position > previous);
            previous = position;
        }
        BattleFrameSample natural = live.At(displayRate);
        BattleFrameSample delayed = buffered.At(displayRate);
        double gap = ((natural.Callback - delayed.Callback) + natural.Phase - delayed.Phase) / 15.5;
        Assert.InRange(gap, 0.03999, 0.04001);
        BattleFrameSample next = buffered.At(displayRate * 2);
        Assert.InRange((next.Callback - delayed.Callback) + next.Phase - delayed.Phase, 15.49999, 15.50001);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public void RebaseRequiresAnAdvancedAvailablePairAndSustainedWrongSource(int displayRate)
    {
        const long opening = 100;
        long sourceInterval = 2 * Stopwatch.Frequency / 31;
        long oneDisplay = (Stopwatch.Frequency + displayRate - 1) / displayRate;
        object generation = new();
        BattleSceneEndpoint previous = Endpoint(generation, opening + 1, 0);
        BattleSceneEndpoint current = Endpoint(generation, opening + 2, sourceInterval);
        BattleSceneFrameWindow available = new(null, previous, current);

        Assert.False(BattleFrameTimeline.NeedsSourceAlignment(available, opening, opening + 3, oneDisplay));
        Assert.False(BattleFrameTimeline.NeedsSourceAlignment(available, opening, opening + 2, 2 * sourceInterval));
        Assert.False(BattleFrameTimeline.NeedsSourceAlignment(available, opening + 2, opening + 3, 2 * sourceInterval));
        Assert.False(BattleFrameTimeline.NeedsSourceAlignment(new(null, Endpoint(generation, opening, 0), current), opening, opening + 3, 2 * sourceInterval));
        Assert.True(BattleFrameTimeline.NeedsSourceAlignment(available, opening, opening + 3, 2 * sourceInterval));
        Assert.True(BattleFrameTimeline.NeedsSourceAlignment(available, opening, opening, 2 * sourceInterval));
    }

    private static BattleSceneEndpoint Endpoint(object generation, long callback, long timestamp) => new(new(generation, callback, null, null, default), timestamp, callback);
}
