using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

public sealed class NativeRenzokukenRuleTests
{
    [Theory]
    [InlineData(7, 124, false, false)]
    [InlineData(9, 116, true, false)]
    [InlineData(14, 96, true, false)]
    [InlineData(15, 92, true, true)]
    [InlineData(27, 44, true, true)]
    public void Gauge_and_manual_press_use_the_same_quarter_frame_clock(int offset, int x, bool near, bool accepted)
    {
        BattlePartyActorModel owner = new(new BattlePartyActorReference("squall"));
        BattleModelRoster roster = new([owner]);
        BattleNativeRenzokukenTimeline timeline = NativeBattleRenzokukenRules.Timeline([20, 10]);
        BattleNativeRenzokukenBlock block = new(1, [20, 10], timeline);
        int clock = timeline.InputThresholds[0] + offset;
        NativeBattleTriggerWidget widget = NativeBattleTriggerWidget.Register(owner, block, 0, NativeBattleUiServices.Initialize(), roster) with
        {
            Input = new(6, (short)(clock - clock % 4), (short)(clock % 4))
        };

        BattleNativeRenzokukenGauge gauge = Assert.IsType<BattleNativeRenzokukenGauge>(NativeBattleTriggerWidgetRules.ReadGauge(widget, canPress: true));
        Assert.Equal(accepted, gauge.TriggerWindowOpen);
        Assert.Equal(new BattleNativeRenzokukenGaugeBar(x, near), Assert.Single(gauge.Bars));
        Assert.False(NativeBattleTriggerWidgetRules.ReadGauge(widget, canPress: false)!.TriggerWindowOpen);
        Assert.Null(NativeBattleTriggerWidgetRules.ReadGauge(widget with { Visible = false }, canPress: true));

        NativeBattleTriggerWidgetStep pressed = NativeBattleTriggerWidgetRules.Advance(widget with { PendingTrigger = true }, false, false, null, roster);
        Assert.Equal(accepted ? (byte)3 : null, pressed.VibrationPattern);
        Assert.Equal(accepted ? (byte)31 : (byte)0, pressed.Widget.TriggerFlashRemaining);
        Assert.False(NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(pressed.Widget));
        if (offset == 27)
        {
            Assert.Equal((short)32, pressed.Contact!.TriggerTiming);
        }
    }

    [Fact]
    public void Early_trigger_locks_that_contact_while_a_later_contact_can_accept_its_own_window()
    {
        BattleNativeRenzokukenTimeline timeline = new([11, 51], 24);
        BattleNativeRenzokukenInputStep early = NativeBattleRenzokukenRules.AdvanceInput(timeline, new(4, 8), true, true, false, null);
        BattleNativeRenzokukenInputStep ignored = NativeBattleRenzokukenRules.AdvanceInput(timeline, early.State with { PoseClock = 28 }, true, true, false, null);
        BattleNativeRenzokukenInputStep first = NativeBattleRenzokukenRules.AdvanceInput(timeline, ignored.State with { PoseClock = 40 }, true, false, false, null);

        Assert.Null(early.VibrationPattern);
        Assert.Null(ignored.VibrationPattern);
        Assert.Equal((short)1, first.Contact!.TriggerTiming);
        Assert.Equal((byte)1, first.Contact.Index);
        BattleNativeRenzokukenInputStep second = NativeBattleRenzokukenRules.AdvanceInput(timeline, first.State with { PoseClock = 68 }, true, true, false, null);
        BattleNativeRenzokukenInputStep final = NativeBattleRenzokukenRules.AdvanceInput(timeline, second.State with { PoseClock = 80 }, true, false, false, null);
        Assert.Equal((byte)3, second.VibrationPattern);
        Assert.Null(final.VibrationPattern);

        Assert.Equal((short)22, final.Contact!.TriggerTiming);
        Assert.Equal((byte)2, final.Contact.Index);
        Assert.Equal((byte)8, final.State.Phase);
        Assert.Null(final.Random);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(100, 3)]
    public void Automatic_trigger_uses_the_distinct_battle_UI_generator_once_at_distance_twenty_five(uint seed, byte pattern)
    {
        BattleNativeRenzokukenTimeline timeline = new([11], 24);
        NativeBattleUiRandomState random = new(seed);
        NativeBattleUiRandomState expected = random.Draw(out ushort roll);

        BattleNativeRenzokukenInputStep trigger = NativeBattleRenzokukenRules.AdvanceInput(timeline, new(6, 36), true, false, true, random);
        BattleNativeRenzokukenInputStep contact = NativeBattleRenzokukenRules.AdvanceInput(timeline, trigger.State, true, false, true, trigger.Random);

        Assert.Null(trigger.Contact);
        Assert.Equal(pattern, trigger.VibrationPattern);
        Assert.Null(contact.VibrationPattern);
        Assert.Equal(expected, contact.Random);
        Assert.Equal(roll <= 0x2000 ? (short)1 : (short)25, contact.Contact!.TriggerTiming);
        Assert.Throws<NotSupportedException>(() => NativeBattleRenzokukenRules.AdvanceInput(timeline, new(6, 36), true, false, true, null));
    }

    [Fact]
    public void UI_subframes_saturate_without_pose_progress_and_each_pose_edge_advances_four_ticks()
    {
        BattleNativeRenzokukenTimeline timeline = new([31], 24);
        BattleNativeRenzokukenInputState state = new(4, 0);
        for (int callback = 0; callback < 10; callback++)
        {
            state = NativeBattleRenzokukenRules.AdvanceInput(timeline, state, false, false, false, null).State;
        }

        Assert.Equal((short)0, state.PoseClock);
        Assert.Equal((short)3, state.SubframeClock);
        state = NativeBattleRenzokukenRules.AdvanceInput(timeline, state, true, false, false, null).State;
        Assert.Equal((short)4, state.PoseClock);
        Assert.Equal((short)0, state.SubframeClock);
    }

    [Fact]
    public void Native_thresholds_include_first_segment_bias_and_capped_final_tail()
    {
        BattleNativeRenzokukenTimeline timeline = NativeBattleRenzokukenRules.Timeline([20, 14, 40]);

        Assert.Equal(new short[] { 61, 117 }, timeline.InputThresholds);
        Assert.Equal((short)46, timeline.TotalPoseFrames);
    }

    [Fact]
    public void Native_segment_bytes_are_sign_extended_before_WORD_timing_projection()
    {
        BattleNativeRenzokukenTimeline timeline = NativeBattleRenzokukenRules.Timeline([255, 40]);

        Assert.Equal(new short[] { -23 }, timeline.InputThresholds);
        Assert.Equal((short)11, timeline.TotalPoseFrames);
    }

    [Fact]
    public void Finisher_acceptance_and_enabled_weapon_selection_preserve_original_inclusive_boundaries()
    {
        Assert.False(NativeBattleRenzokukenRules.HasFinisher(0, 0));
        Assert.True(NativeBattleRenzokukenRules.HasFinisher(1, 60));
        Assert.False(NativeBattleRenzokukenRules.HasFinisher(1, 61));
        Assert.True(NativeBattleRenzokukenRules.HasFinisher(4, 240));
        Assert.False(NativeBattleRenzokukenRules.HasFinisher(4, 241));
        Assert.Equal((byte)2, NativeBattleRenzokukenRules.Finisher(5, 3));
        Assert.Equal((byte)0, NativeBattleRenzokukenRules.Finisher(5, 1));
        Assert.Throws<InvalidDataException>(() => NativeBattleRenzokukenRules.Finisher(4, 1));
    }
}
