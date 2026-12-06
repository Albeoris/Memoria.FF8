using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeExamTimerTests
{
    [Fact]
    public void EquivalentTimerPublicationPreservesPlaytimeAndAcceptsClockAndDisplayChanges()
    {
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        GameState initial = session.State;
        NativeExamTimerState timer = session.ExamTimer!;
        session.SetExamTimer(timer with { Alternatives = timer.Alternatives.ToArray() });
        Assert.Same(initial, session.State);

        NativeExamTimerState displayed = timer.SetDisplayIntensity4A6CB0(4096);
        Assert.True(timer.HasSameClock(displayed));
        session.SetExamTimer(displayed);
        Assert.Equal((byte)128, session.ExamTimer!.ReadDisplayColor4A6EB0());
        Assert.Same(initial.Playtime, session.State.Playtime);

        NativeExamTimerState advanced = displayed.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1);
        Assert.False(displayed.HasSameClock(advanced));
        session.SetExamTimer(advanced);
        Assert.Equal(advanced.ClockCalls, session.State.Playtime!.ClockCalls);
        Assert.Equal(advanced.ClockCalls, session.ExamTimer!.ClockCalls);
    }

    [Fact]
    public void NativeUiWritersPreserveCountdownCorrelationsAndUnknownBlinkStopsOnlyTheVisualConsumer()
    {
        NativeExamTimerState timer = NativeExamTimerState.FromReachedSet(600) with { Alternatives = [new(0, 0, 599), new(131071, 131071, 600)] };
        timer = timer.SetDisplayIntensity4A6CB0(4096).SetDisplayEnabled4A6CC0(true);
        Assert.Null(timer.SaveGlobalMask4);
        Assert.Null(timer.Event182Mask4);
        Assert.Equal((byte)128, timer.ReadDisplayColor4A6EB0());
        Assert.All(timer.Alternatives, item => Assert.Equal(unchecked((byte)item.Remaining), item.DisplayBlink!.CachedRemaining817));
        timer = timer.AdvanceCallbacks(NativeTimerCallbackKind.Menu, 1).AdvanceDisplay4A6D00();
        Assert.Equal(2, timer.Alternatives.Length);
        Assert.Equal(new ulong[] { 1, 2 }, timer.Alternatives.Select(item => item.DisplayBlink!.PhaseMask0To63).Order());
        timer = JsonSerializer.Deserialize<NativeExamTimerState>(JsonSerializer.Serialize(timer))!;
        timer.Validate();
        NativeExamTimerState unknown = NativeExamTimerState.FromReachedSet(10).AdvanceDisplay4A6D00();
        Assert.Equal(ulong.MaxValue, Assert.Single(unknown.Alternatives).DisplayBlink!.PhaseMask0To63);
        Assert.Throws<NotSupportedException>(() => unknown.ReadDisplayColon4A6EB0());
        for (int callback = 0; callback < 30; callback++)
        {
            unknown = unknown.AdvanceDisplay4A6D00();
        }
        Assert.False(unknown.ReadDisplayColon4A6EB0());
        Assert.Equal(0, unknown.ClockCalls);
        Assert.Equal(10, unknown.RequireRemaining());
    }

    [Fact]
    public void ExplicitColdProcessTracksPreSetCallbacksAndNewGameResetsItsClockAndUi()
    {
        GameSession session = GameSession.CreateColdProcess();
        Assert.Equal(new NativeTimerAlternative(0, 0, 0) { DisplayBlink = new(1, false, 0) }, Assert.Single(session.ExamTimer!.Alternatives));
        session.StartNewGame();
        NativeExamTimerState running = session.ExamTimer!.AdvanceCallbacks(NativeTimerCallbackKind.NormalField, 100).AdvanceCallbacks(NativeTimerCallbackKind.World, 3).AdvanceCallbacks(NativeTimerCallbackKind.MovieField, 2);
        Assert.False(running.TimerMemoryActivated);
        uint phase = unchecked(214u * 2191);
        Assert.Equal(new NativeTimerAlternative(phase, phase, 0) { DisplayBlink = new(1, false, 0) }, Assert.Single(running.Alternatives));
        NativeExamTimerState set = running.SetRemaining(60).Display(250, 10);
        Assert.Equal(new NativeTimerAlternative(phase, phase, 60) { DisplayBlink = new(1, false, 60) }, Assert.Single(set.Alternatives));
        NativeExamTimerState ticked = set.AdvanceCallbacks(NativeTimerCallbackKind.Menu, 1);
        Assert.Equal(new NativeTimerAlternative(unchecked(phase + 2191) & 0xFFFF, unchecked(phase + 2191) & 0xFFFF, 59) { DisplayBlink = new(1, false, 60) }, Assert.Single(ticked.Alternatives));
        session.SetExamTimer(ticked);
        session.StartNewGame();
        Assert.Equal(0, session.ExamTimer!.ClockCalls);
        Assert.Equal(new NativeTimerAlternative(0, 0, 0) { DisplayBlink = new(1, false, 0) }, Assert.Single(session.ExamTimer.Alternatives));
        Assert.Equal(0, session.ExamTimer.RequireRemaining());
        Assert.False(session.ExamTimer.DisplayEnabled);
        Assert.Equal((ushort)0, session.ExamTimer.DisplayX);
        Assert.Equal((byte)0, session.ExamTimer.DisplayY);
        Assert.False(session.ExamTimer.TimerMemoryActivated);
        Assert.Equal(0x18u, session.WorldControls!.EventFlags104);
    }

    [Fact]
    public void GenericCheckpointConstructionKeepsUnknownClockUntilNewGameInitializesIt()
    {
        GameState state = new();
        GameSession session = new(state);
        Assert.Null(session.ExamTimer);
        session.StartNewGame();
        Assert.NotSame(state, session.State);
        Assert.NotNull(session.ExamTimer);
        Assert.Equal(0, session.ExamTimer.ClockCalls);
        NativeExamTimerState clock = NativeExamTimerState.FromColdProcess();
        string json = JsonSerializer.Serialize(clock);
        var missing = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        missing.AsObject().Remove("TimerMemoryActivated");
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NativeExamTimerState>(missing.ToJsonString()));
    }

    [Fact]
    public void ReachedSetRetainsAllPossiblePriorPhasesAndDisplayDoesNotResetThem()
    {
        NativeExamTimerState initial = NativeExamTimerState.FromReachedSet(600);
        initial.Validate();
        Assert.Equal(new NativeTimerAlternative(0, uint.MaxValue, 600), Assert.Single(initial.Alternatives));
        NativeExamTimerState displayed = initial.Display(250, 10);
        Assert.Equal(initial.Alternatives.Select(item => (item.FirstPhase, item.LastPhase, item.Remaining)), displayed.Alternatives.Select(item => (item.FirstPhase, item.LastPhase, item.Remaining)));
        Assert.Equal((ushort)250, displayed.DisplayX);
        Assert.Equal((byte)10, displayed.DisplayY);
        Assert.True(displayed.SaveGlobalMask4);
        Assert.Equal("09:59", displayed.FieldDisplayText());
        Assert.Equal(displayed.Alternatives, displayed.KillDisplay().Alternatives);
        Assert.False(displayed.KillDisplay().SaveGlobalMask4);
    }

    [Fact]
    public void UnknownPhaseProducesCorrelatedPossibilitiesWithoutGuessingRemaining()
    {
        NativeExamTimerState state = NativeExamTimerState.FromReachedSet(600).AdvanceCallbacks(NativeTimerCallbackKind.NormalField, 1);
        Assert.Equal(2, state.ClockCalls);
        Assert.Equal(599, state.Alternatives.Min(item => item.Remaining));
        Assert.Equal(600, state.Alternatives.Max(item => item.Remaining));
        Assert.Throws<NotSupportedException>(() => state.RequireRemaining());
        Assert.Equal("09:58–09:59", state.FieldDisplayText());
        Assert.All(state.Alternatives.Where(item => item.Remaining == 599), item => Assert.True(item.LastPhase < NativeExamTimerState.Threshold));
    }

    [Fact]
    public void ExactIntervalInterpreterMatchesIndependentNativeScalarClock()
    {
        foreach (int remaining in new[] { 0, 1, 600, -1, int.MinValue })
        {
            foreach (uint phase in new uint[] { 0, 65535, 128881, 131071, 131072, uint.MaxValue - 2191, uint.MaxValue })
            {
                NativeExamTimerState state = NativeExamTimerState.FromReachedSet(remaining) with { Alternatives = [new NativeTimerAlternative(phase, phase, remaining)] };
                uint expectedPhase = phase;
                int expectedRemaining = remaining;
                for (int callback = 0; callback < 100; callback++)
                {
                    for (int call = 0; call < 2; call++)
                    {
                        expectedPhase = unchecked(expectedPhase + 2191);
                        if ((expectedPhase & 0xFFFE0000) != 0 && expectedRemaining != 0)
                        {
                            expectedRemaining = unchecked(expectedRemaining - 1);
                            expectedPhase &= 0xFFFF;
                        }
                    }
                    state = state.AdvanceCallbacks(NativeTimerCallbackKind.NormalField, 1);
                    Assert.Equal(new NativeTimerAlternative(expectedPhase, expectedPhase, expectedRemaining), Assert.Single(state.Alternatives));
                }
            }
        }
    }

    [Fact]
    public void ExactPhaseBatchesMatchScalarClockAndPreserveDisplayState()
    {
        foreach ((NativeTimerCallbackKind kind, int perCallback) in new[] { (NativeTimerCallbackKind.NormalField, 2), (NativeTimerCallbackKind.World, 2), (NativeTimerCallbackKind.Menu, 1), (NativeTimerCallbackKind.Battle, 4), (NativeTimerCallbackKind.MovieField, 4) })
        {
            foreach (int remaining in new[] { 0, 1, 2, 600, -1, int.MinValue })
            {
                foreach (uint phase in new uint[] { 0, 65535, NativeExamTimerState.Threshold - NativeExamTimerState.Increment - 1, NativeExamTimerState.Threshold - NativeExamTimerState.Increment, NativeExamTimerState.Threshold - 1, NativeExamTimerState.Threshold, uint.MaxValue - NativeExamTimerState.Increment, uint.MaxValue - NativeExamTimerState.Increment + 1, uint.MaxValue })
                {
                    foreach (int callbacks in new[] { 0, 1, 60, 30000 })
                    {
                        NativeTimerDisplayBlink blink = new(1UL << 63, true, 255);
                        NativeExamTimerState initial = NativeExamTimerState.FromReachedSet(remaining) with
                        {
                            Alternatives = [new NativeTimerAlternative(phase, phase, remaining) { DisplayBlink = blink }],
                            ClockCalls = 123,
                            DisplayEnabled = true,
                            DisplayX = 250,
                            DisplayY = 10,
                            DisplayIntensity814 = 4096,
                            Event182Mask4 = true,
                            SaveGlobalMask4 = false,
                            Event183Mask1 = true
                        };
                        uint expectedPhase = phase;
                        int expectedRemaining = remaining;
                        int calls = callbacks * perCallback;
                        for (int call = 0; call < calls; call++)
                        {
                            expectedPhase = unchecked(expectedPhase + 2191);
                            if ((expectedPhase & 0xFFFE0000) != 0 && expectedRemaining != 0)
                            {
                                expectedRemaining = unchecked(expectedRemaining - 1);
                                expectedPhase &= 0xFFFF;
                            }
                        }
                        NativeExamTimerState actual = initial.AdvanceCallbacks(kind, callbacks);
                        actual.Validate();
                        Assert.Equal(new NativeTimerAlternative(expectedPhase, expectedPhase, expectedRemaining) { DisplayBlink = blink }, Assert.Single(actual.Alternatives));
                        Assert.Same(blink, actual.Alternatives[0].DisplayBlink);
                        Assert.Equal(123L + calls, actual.ClockCalls);
                        Assert.Equal(initial with { Alternatives = actual.Alternatives, ClockCalls = actual.ClockCalls }, actual);
                    }
                }
            }
        }
    }

    [Fact]
    public void SingletonFastPathRetainsCorruptionAndArgumentValidation()
    {
        NativeExamTimerState valid = NativeExamTimerState.FromColdProcess();
        NativeExamTimerState[] invalidStates =
        [
            valid with { Version = 2 },
            valid with { ClockCalls = -1 },
            valid with { Alternatives = null! },
            valid with { Alternatives = [] },
            valid with { Alternatives = [null!] },
            valid with { Alternatives = [new(2, 1, 0)] },
            valid with { Alternatives = [new(0, 0, 1)] },
            valid with { Alternatives = [new(0, 0, 0) { DisplayBlink = new(0, false, null) }] }
        ];
        foreach (NativeExamTimerState invalid in invalidStates)
        {
            Assert.Throws<InvalidDataException>(() => invalid.Validate());
            Assert.Throws<InvalidDataException>(() => invalid.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1, paused: true));
        }
        Assert.Same(valid, valid.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1, paused: true));
        Assert.Same(valid, valid.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1, clockDisabled: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => valid.AdvanceCallbacks((NativeTimerCallbackKind)999, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => valid.AdvanceCallbacks(NativeTimerCallbackKind.Battle, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => valid.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 30001));
        NativeExamTimerState overflowing = valid with { ClockCalls = long.MaxValue - 3 };
        Assert.Throws<OverflowException>(() => overflowing.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1));
        Assert.Equal(long.MaxValue - 3, overflowing.ClockCalls);
        Assert.Equal(new NativeTimerAlternative(0, 0, 0) { DisplayBlink = new(1, false, 0) }, Assert.Single(overflowing.Alternatives));
    }

    [Fact]
    public void IntervalImageMatchesEnumerationAcrossWrapAndTruncation()
    {
        foreach ((uint first, uint last) in new[] { (128800u, 131300u), (4294965000u, uint.MaxValue), (65530u, 132000u) })
        {
            NativeExamTimerState initial = NativeExamTimerState.FromReachedSet(2) with { Alternatives = [new NativeTimerAlternative(first, last, 2)] };
            NativeExamTimerState advanced = initial.AdvanceCallbacks(NativeTimerCallbackKind.Menu, 1);
            HashSet<(uint Phase, int Remaining)> expected = [];
            for (ulong value = first; value <= last; value++)
            {
                uint phase = unchecked((uint)value + 2191);
                int remaining = 2;
                if ((phase & 0xFFFE0000) != 0)
                {
                    remaining--;
                    phase &= 0xFFFF;
                }
                expected.Add((phase, remaining));
            }
            HashSet<(uint Phase, int Remaining)> actual = [];
            foreach (NativeTimerAlternative alternative in advanced.Alternatives)
            {
                for (ulong value = alternative.FirstPhase; value <= alternative.LastPhase; value++)
                {
                    actual.Add(((uint)value, alternative.Remaining));
                }
            }
            Assert.True(expected.SetEquals(actual));
        }
    }

    [Fact]
    public void ZeroRemainingDoesNotConvergeUnknownPhaseAndPauseDoesNotAdvance()
    {
        NativeExamTimerState state = NativeExamTimerState.FromReachedSet(0);
        NativeExamTimerState advanced = state.AdvanceCallbacks(NativeTimerCallbackKind.NormalField, 100);
        Assert.Equal(state.Alternatives, advanced.Alternatives);
        Assert.Equal(200, advanced.ClockCalls);
        Assert.Same(state, state.AdvanceCallbacks(NativeTimerCallbackKind.NormalField, 100, paused: true));
        Assert.Same(state, state.AdvanceCallbacks(NativeTimerCallbackKind.NormalField, 100, clockDisabled: true));
        Assert.Equal(state.Alternatives.Select(item => item with { Remaining = 1200 }), advanced.SetRemaining(1200).Alternatives);
    }

    [Fact]
    public void JsonRoundTripPreservesCorrelationsAndMissingStateCannotSeedPhase()
    {
        NativeExamTimerState initial = NativeExamTimerState.FromReachedSet(600).Display(250, 10).AdvanceCallbacks(NativeTimerCallbackKind.NormalField, 120);
        NativeExamTimerState restored = JsonSerializer.Deserialize<NativeExamTimerState>(JsonSerializer.Serialize(initial))!;
        restored.Validate();
        Assert.Equal(initial.Alternatives, restored.Alternatives);
        Assert.Equal(initial.ClockCalls, restored.ClockCalls);
        Assert.Equal(initial.FieldDisplayText(), restored.FieldDisplayText());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NativeExamTimerState>("{}"));
        Assert.Throws<InvalidDataException>(() => (restored with { Alternatives = [new NativeTimerAlternative(2, 1, 0)] }).Validate());
    }
}
