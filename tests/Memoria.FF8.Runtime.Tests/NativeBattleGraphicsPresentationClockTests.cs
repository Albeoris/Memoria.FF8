using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleGraphicsPresentationClockTests
{
    [Fact]
    public void HeldPacketCaptureUsesAcceptedInsertionsAndRebuildsCurrentOrderingLinks()
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        NativeBattleReturnedEffectOwner identity = new(0x20DFAB8, new(3));
        NativeBattleHeldEffectPackets held;
        using (NativeBattleHeldPacketCapture capture = source.BeginHeldPacketCapture())
        {
            using (NativeBattleLogicalOrdering.Builder rolledBack = new(source))
            {
                rolledBack.Prepend(17, new("Effect", 0, 0), [0x01000000, 0xE1000001], 0, []);
            }
            source = source.Prepend(17, new("Effect", 0, 4), [0x01FFFFFF, 0xE1000002], 0, []);
            held = new(identity, capture.Complete());
        }
        NativeBattleHeldEffectPacket packet = Assert.Single(held.Packets);
        Assert.Equal(0x01000000u, packet.Words[0]);
        Assert.Equal(0xE1000002u, packet.Words[1]);
        NativeBattleLogicalOrdering current = NativeBattleLogicalOrdering.Clear().SelectTable(1);
        current = current.Prepend(17, new("CurrentModel", 1, 0), [0x01000000, 0xE1000003], 0, []);
        NativeBattlePrimitiveTables tables = new(new byte[256].ToImmutableArray(), new byte[256].ToImmutableArray(), new uint[256].ToImmutableArray(), new uint[256].ToImmutableArray(), new uint[256].ToImmutableArray());
        Assert.Throws<InvalidDataException>(() => held.Replay(identity with { Header = new(4) }, current, tables));
        NativeBattleHeldEffectPacket unsupported = packet with { Words = [0x01000000, 0xA0000000] };
        Assert.Throws<NotSupportedException>(() => (held with { Packets = [packet, unsupported] }).Replay(identity, current, tables));
        Assert.Single(current.Traverse(tables.WordLengths));
        current = held.Replay(identity, current, tables);
        var commands = current.Traverse(tables.WordLengths);
        Assert.Equal(new[] { NativeBattleHeldEffectPackets.BankName, "CurrentModel" }, commands.Select(command => command.Packet.Bank));
        Assert.Equal((byte)1, commands[0].Packet.Buffer);
        Assert.Equal(new uint[] { 0xE1000002, 0xE1000003 }, commands.Select(command => Assert.Single(command.Words)));

        using NativeBattleHeldPacketCapture late = source.BeginHeldPacketCapture(moduleDrawCount: 2, firstModuleDraw: 8);
        source.Prepend(32, new("Effect", 0, 12), [0x01000000, 0xE1000004], 0, [], moduleDraw: 9);
        var deferred = late.Complete();
        Assert.Equal(1, Assert.Single(deferred).ModuleDraw);
        current = NativeBattleHeldEffectPackets.ReplayPackets(deferred, NativeBattleHeldEffectPackets.SubmittedBank, 2, current, tables, firstModuleDraw: 2);
        Assert.Equal(3, Assert.Single(current.Traverse(tables.WordLengths), command => command.Packet.Bank == NativeBattleHeldEffectPackets.SubmittedBank).ModuleDraw);
    }

    [Theory]
    [InlineData(30, 2)]
    [InlineData(60, 1)]
    public void SplitFramePlansKeepFifteenLogicTicksThirtyDataTicksAndSixtyUiPolls(int hostRate, int pollsPerFrame)
    {
        NativeBattleFrameCadence cadence = hostRate == 30 ? NativeBattleFrameCadence.Data30 : NativeBattleFrameCadence.Display60;
        Assert.Equal(hostRate, cadence.CallbacksPerSecond);
        BattlePresentationCallbackStep elapsed = cadence.Advance(0, false, TimeSpan.FromSeconds(2));
        Assert.Equal(new(hostRate * 2, 0, false), elapsed);
        NativeBattleHostFrame[] frames = Enumerable.Range(0, hostRate * 2).Select(ordinal => cadence.Frame(ordinal)).ToArray();
        Assert.Equal(30, frames.Count(frame => frame.BattleLogic));
        Assert.Equal(60, frames.Count(frame => frame.BattleData));
        Assert.Equal(120, frames.Sum(frame => frame.UiPolls));
        Assert.Equal(TimeSpan.FromSeconds(2), cadence.ElapsedForUiPolls(120));
        Assert.All(frames, frame => Assert.Equal(pollsPerFrame, frame.UiPolls));
        Assert.Equal(Enumerable.Range(0, 4), frames.Take(4 / pollsPerFrame).SelectMany(frame => Enumerable.Range(frame.FirstUiPoll, frame.UiPolls)));
        Assert.True(frames[0].BattleLogic && frames[0].BattleData);
        Assert.False(frames[1].BattleLogic);
        Assert.Equal(hostRate == 30, frames[1].BattleData);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public void SplitFramePlanKeepsTheNextPhaseAcrossFractionalTimePartitionsAndRestoration(int hostRate)
    {
        NativeBattleFrameCadence cadence = hostRate == 30 ? NativeBattleFrameCadence.Data30 : NativeBattleFrameCadence.Display60;
        BattlePresentationCallbackStep elapsed = cadence.Advance(0, false, TimeSpan.FromTicks(498_017));
        long nextOrdinal = elapsed.Callbacks;
        Assert.InRange(nextOrdinal, 1, 2);
        elapsed = System.Text.Json.JsonSerializer.Deserialize<BattlePresentationCallbackStep>(System.Text.Json.JsonSerializer.Serialize(elapsed));
        BattlePresentationCallbackStep remainder = cadence.Advance(elapsed.Subticks, elapsed.HalfSubtick, TimeSpan.FromTicks(TimeSpan.TicksPerSecond - 498_017));
        Assert.Equal(hostRate, nextOrdinal + remainder.Callbacks);
        Assert.Equal(0, remainder.Subticks);
        Assert.False(remainder.HalfSubtick);
        NativeBattleHostFrame firstResumed = cadence.Frame(nextOrdinal);
        Assert.False(firstResumed.BattleLogic);
        Assert.True(firstResumed.FirstUiPoll > 0);
        Assert.Equal(cadence.Frame(nextOrdinal + hostRate), firstResumed);
    }

    [Theory]
    [InlineData(30, 2)]
    [InlineData(60, 1)]
    public void ExamClockPreservesAdmittedCallsAndFractionalStateAcrossSplitHostFrames(int hostRate, int callsPerFrame)
    {
        NativeBattleFrameCadence cadence = hostRate == 30 ? NativeBattleFrameCadence.Data30 : NativeBattleFrameCadence.Display60;
        NativeExamTimerState initial = NativeExamTimerState.FromColdProcess().SetRemaining(600);
        NativeExamTimerState timer = initial.AdvanceBattleClockFrame(cadence);
        Assert.Equal(callsPerFrame, timer.ClockCalls);
        Assert.Equal((uint)callsPerFrame * NativeExamTimerState.Increment, Assert.Single(timer.Alternatives).FirstPhase);
        timer = System.Text.Json.JsonSerializer.Deserialize<NativeExamTimerState>(System.Text.Json.JsonSerializer.Serialize(timer))!;
        for (int hostFrame = 1; hostFrame < 2 * hostRate; hostFrame++)
        {
            timer = timer.AdvanceBattleClockFrame(cadence);
        }
        NativeExamTimerState equivalent = initial.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 30);
        Assert.Equal(120, timer.ClockCalls);
        Assert.Equal(equivalent.Alternatives, timer.Alternatives);
        Assert.Equal(598, timer.RequireRemaining());
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(144)]
    public void Display_rate_does_not_change_native_time_or_train_pulses(int displayRate)
    {
        BattlePresentationCallbackStep clock = new(0, 0, false);
        NativeBattleStageSpecializedState stage = NativeBattleStageSpecializedState.FromColdProcess();
        long previous = 0;
        long callbacks = 0;
        int pulses = 0;
        for (int frame = 1; frame <= displayRate * 10; frame++)
        {
            long timestamp = (long)frame * TimeSpan.TicksPerSecond / displayRate;
            clock = BattlePresentationTiming.Advance(clock.Subticks, clock.HalfSubtick, TimeSpan.FromTicks(timestamp - previous));
            previous = timestamp;
            callbacks += clock.Callbacks;
            for (long index = 0; index < clock.Callbacks; index++)
            {
                NativeBattleStageSpecializedStep step = NativeBattleStageSpecialized.Advance(stage, 0x519FC0, 1, 0, 0, 0, () => throw new InvalidOperationException(), () => throw new InvalidOperationException());
                stage = step.State;
                pulses += step.CameraShake == -1 ? 1 : 0;
            }
        }
        Assert.Equal(155, callbacks);
        Assert.Equal(155, stage.Counter19);
        Assert.Equal(77, pulses);
        Assert.Equal(0, clock.Subticks);
        Assert.False(clock.HalfSubtick);
    }

    [Fact]
    public void Callback_duration_conversion_uses_the_same_fixed_rate()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), BattlePresentationTiming.ElapsedForCallbacks(31));
        Assert.Equal(TimeSpan.FromTicks(645_162), BattlePresentationTiming.ElapsedForCallbacks(1));
        Assert.Equal(TimeSpan.Zero, BattlePresentationTiming.ElapsedForCallbacks(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BattlePresentationTiming.ElapsedForCallbacks(-1));
    }

    [Fact]
    public void Ordinary_battle_admits_31_callbacks_in_two_seconds()
    {
        Assert.Equal(new BattlePresentationCallbackStep(31, 0, false), BattlePresentationTiming.Advance(0, false, TimeSpan.FromSeconds(2)));
        Assert.Equal(new BattlePresentationCallbackStep(15, 5_000_000, false), BattlePresentationTiming.Advance(0, false, TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void Shot_countdown_reads_native_service_polls_at_any_host_update_rate(int updatesPerSecond)
    {
        NativeBattleShotWidgetState widget = NativeBattleShotWidgetState.Register(400)
            .Advance(frame33: false, fired: false, closeRequested: false, ammunition: 3).Widget;
        Assert.Equal((short)399, widget.RemainingTimer);
        BattlePresentationCallbackStep clock = default;
        long callbacks = 0;
        const int polls = BattlePresentationTiming.NativeUiServicePollsPerCallback;
        for (int update = 0; update < 2 * updatesPerSecond; update++)
        {
            long before = update * TimeSpan.TicksPerSecond / updatesPerSecond;
            long after = (update + 1) * TimeSpan.TicksPerSecond / updatesPerSecond;
            clock = BattlePresentationTiming.Advance(clock.Subticks, clock.HalfSubtick, TimeSpan.FromTicks(after - before));
            callbacks += clock.Callbacks;
            for (long callback = 0; callback < clock.Callbacks; callback++)
            {
                for (int poll = 0; poll < polls; poll++)
                {
                    widget = widget.Advance(frame33: poll == polls - 1, fired: false, closeRequested: false, ammunition: 3).Widget;
                }
            }
        }
        Assert.Equal(31, callbacks);
        Assert.Equal((short)276, widget.RemainingTimer);

        for (int poll = 0; poll < 2 * polls; poll++)
        {
            widget = widget.Advance(frame33: false, fired: false, closeRequested: false, ammunition: 3).Widget;
        }
        Assert.Equal((short)273, widget.RemainingTimer);
        Assert.Equal((byte)0, widget.PublicationLatch);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void Duel_counts_only_latched_original_service_polls_at_any_host_update_rate(int updatesPerSecond)
    {
        BattleNativeDuelState duel = new(0, BattleTargetRequest.None, 400, 400, BattleNativeDuelPhase.Ready) { Selection1D28DEF = 254, WidgetPhase = 4, PublicationLatch = 4 };
        BattlePresentationCallbackStep clock = default;
        const int polls = BattlePresentationTiming.NativeUiServicePollsPerCallback;
        for (int update = 0; update < 2 * updatesPerSecond; update++)
        {
            long before = update * TimeSpan.TicksPerSecond / updatesPerSecond;
            long after = (update + 1) * TimeSpan.TicksPerSecond / updatesPerSecond;
            clock = BattlePresentationTiming.Advance(clock.Subticks, clock.HalfSubtick, TimeSpan.FromTicks(after - before));
            for (long callback = 0; callback < clock.Callbacks; callback++)
            {
                for (int poll = 0; poll < polls; poll++)
                {
                    duel = NativeBattleDuelRules.AdvanceWidget(duel, poll == polls - 1, 0, false, [], static () => throw new InvalidOperationException());
                }
            }
        }
        Assert.Equal((short)276, duel.RemainingTimer);
        Assert.Equal(0, BattlePresentationTiming.Advance(clock.Subticks, clock.HalfSubtick, TimeSpan.Zero).Callbacks);
        for (int poll = 0; poll < 2 * polls; poll++)
        {
            duel = NativeBattleDuelRules.AdvanceWidget(duel, false, 0, false, [], static () => throw new InvalidOperationException());
        }
        Assert.Equal((short)273, duel.RemainingTimer);
        Assert.Equal((byte)0, duel.PublicationLatch);
    }

    [Fact]
    public void Duel_matches_ordered_pulses_once_and_rearms_on_actual_move_acknowledgment()
    {
        BattleNativeDuelChoice move = new(1, 2, "Move", true, false, [0x40, 0x10]);
        BattleNativeDuelState duel = new(0, BattleTargetRequest.None, 400, 400, BattleNativeDuelPhase.Ready) { Selection1D28DEF = 254, WidgetPhase = 4, WidgetRevealQ12 = 4096, PublicationLatch = 4 };
        duel = NativeBattleDuelRules.AdvanceWidget(duel, true, 0x40, false, [move], static () => throw new InvalidOperationException());
        Assert.Equal((byte)254, duel.Selection1D28DEF);
        duel = NativeBattleDuelRules.AdvanceWidget(duel, false, 0x10, false, [move], static () => throw new InvalidOperationException());
        Assert.Equal(BattleNativeDuelPhase.AwaitingEffect, duel.Phase);
        Assert.Equal((byte)9, duel.WidgetPhase);
        Assert.Equal((byte)1, duel.Selection1D28DEF);
        BattleNativeDuelState waiting = NativeBattleDuelRules.AdvanceWidget(duel, true, 0x40, false, [move], static () => throw new InvalidOperationException());
        Assert.Equal(duel.RemainingTimer, waiting.RemainingTimer);
        Assert.Equal(duel.InputRing, waiting.InputRing);

        BattleNativeDuelState rearmed = NativeBattleDuelRules.AcknowledgeWidgetReady(waiting);
        Assert.Equal(waiting.RemainingTimer, rearmed.RemainingTimer);
        Assert.Equal((byte)0, rearmed.WidgetPhase);
        Assert.All(rearmed.InputRing, pulse => Assert.Equal((ushort)0, pulse));
    }

    [Fact]
    public void Odd_tick_partition_and_private_capture_preserve_fractional_phase()
    {
        NativeBattleGraphicsState graphics = new(new BattleActorModels([]), NativeBattleModelBoundary.FromRetainedMemory(null), 0, 0, Memoria.FF8.Tests.NativeBattleTypedFixture.OriginalEffects());
        long callbacks = 0;
        for (int index = 0; index < 1000; index++)
        {
            BattlePresentationCallbackStep step = BattlePresentationTiming.Advance(graphics.PresentationSubticks, graphics.PresentationHalfSubtick, TimeSpan.FromTicks(333_333));
            callbacks += step.Callbacks;
            graphics = graphics with { PresentationSubticks = step.Subticks, PresentationHalfSubtick = step.HalfSubtick };
            if (index == 500)
            {
                Assert.True(graphics.PresentationHalfSubtick);
                graphics = NativeBattleStorageSnapshots.Fork(graphics);
            }
        }
        Assert.Equal(new BattlePresentationCallbackStep(callbacks, graphics.PresentationSubticks, graphics.PresentationHalfSubtick), BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(333_333_000)));
    }

    [Fact]
    public void Train_pulses_retain_one_pixel_amplitude_at_native_callback_rate()
    {
        NativeBattleStageSpecializedState stage = NativeBattleStageSpecializedState.FromColdProcess();
        long callbacks = BattlePresentationTiming.Advance(0, false, TimeSpan.FromSeconds(2)).Callbacks;
        int pulses = 0;
        for (int index = 0; index < callbacks; index++)
        {
            NativeBattleStageSpecializedStep step = NativeBattleStageSpecialized.Advance(stage, 0x519FC0, 1, 0, 0, 0, () => throw new InvalidOperationException(), () => throw new InvalidOperationException());
            stage = step.State;
            Assert.Equal(index % 2 == 0 ? 0 : -1, step.CameraShake);
            if (step.CameraShake != 0)
            {
                pulses++;
            }
        }
        Assert.Equal(15, pulses);
    }
}
