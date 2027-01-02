namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleTriggerWidgetTests
{
    private static readonly BattlePartyActorModel Source = new(new("gunblade-user"));
    private static readonly BattleModelRoster Roster = new([Source]);

    [Fact]
    public void Contact_pose_frame_binds_only_the_selected_hit_comparison_and_must_exist_in_the_animation()
    {
        NativeBattleGraphicsResource graphics = new([1, 0, 4, 0, 0xAB, 1, 0, 0xA0, 1, 0xA1, 0xA0, 1, 0xC3, 10, 0xE5, 127, 0xC3, 9, 0xE5, 126, 0xC1, 5, 0xCB, 126, 0xEA, 5, 0xB7]);
        BattleNativeRenzokukenResource resource = new(141, 0, 0, [], [18, 8], graphics, 0, 1, [19, 8], NativeBattleRenzokukenRules.Timeline([19, 8]));
        NativeGunbladeTriggerProfile profile = new(0, null, [new(141, [new(23, 34) { ContactPoseFrame = 6 }])], 6, 2);
        BattleNativeRenzokukenResource selected = profile.BindContactFrames(resource);
        Assert.Equal((byte)6, selected.GraphicsResource.SequenceSection[21]);
        Assert.Equal((byte)5, graphics.SequenceSection[21]);
        Assert.Equal((byte)5, selected.GraphicsResource.SequenceSection[25]);
        Assert.Same(resource.Timeline, selected.Timeline);
        Assert.Same(graphics, profile.BindContactFrames(resource with { MagicId = 160 }).GraphicsResource);
        Assert.Throws<InvalidDataException>(() => profile.BindContactFrames(resource with { AnimationFrameCounts = [18, 5] }));
        Assert.Throws<InvalidDataException>(() => profile.BindContactFrames(resource with { GraphicsResource = graphics with { SequenceSection = graphics.SequenceSection.SetItem(26, 0xAA) } }));
    }

    [Fact]
    public void Converted_weapon_poses_round_up_individually_without_scaling_the_initial_tick_or_native_Limit_frames()
    {
        byte[] sequence = [0xAB, 0, 0, 1, 2, 3, 0xA0, 4, 2, 3, 0xA0, 5, 6, 0xA1];
        byte[] native = [6, 2, 5, 2, 4, 7, 9];
        byte[] converted = [12, 4, 10, 4, 8, 13, 17];
        BattleNativeRenzokukenBlock block = NativeBattleRenzokukenRules.ReadBlock(sequence, 0, converted, 2);
        Assert.Equal(new byte[] { 16, 11, 16 }, block.Segments);
        Assert.Equal(new short[] { 45, 89 }, block.Timeline.InputThresholds);
        Assert.Equal(block.Segments.ToArray(), NativeBattleRenzokukenRules.ReadBlock(sequence, 0, native).Segments);
        Assert.Equal(new byte[] { 31, 22, 30 }, NativeBattleRenzokukenRules.ReadBlock(sequence, 0, converted).Segments);
        sequence[1] = 1;
        Assert.Equal(block.Segments.ToArray(), NativeBattleRenzokukenRules.ReadBlock(sequence, 0, native, 2).Segments);
    }

    [Theory]
    [InlineData(15, 1, false)]
    [InlineData(16, 25, true)]
    [InlineData(23, 32, true)]
    public void Selected_attack_samples_the_moved_window_once_and_publishes_the_original_timing_word(int offset, short timing, bool success)
    {
        NativeBattleTriggerWidget widget = Window();
        NativeGunbladeTriggerProfile profile = new(0, new(16, 23), [], 0, 0);
        Assert.Null(profile.Bind(6, null, widget.Block));
        Assert.False(profile.UsesNativePoseClock(profile.Bind(6, null, widget.Block)));
        Assert.True((profile with { NormalizeAllPoseClocks = true }).UsesNativePoseClock(profile.Bind(6, null, widget.Block)));
        Assert.True(NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(AtOffset(widget, 15)));
        widget = widget with { TriggerPlan = profile.Bind(0, null, widget.Block), TriggerFlashRemaining = 7 };
        widget = AtOffset(widget, offset);
        Assert.Equal(success, NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(widget));
        Assert.Equal(offset == 16, NativeBattleTriggerWidgetRules.ShouldAssist(widget, 0, BattleGunbladeMode.Automatic));
        Assert.False(NativeBattleTriggerWidgetRules.ShouldAssist(widget, 1, BattleGunbladeMode.Automatic));
        NativeBattleTriggerWidgetStep press = NativeBattleTriggerWidgetRules.Advance(widget with { PendingTrigger = true }, widget.Input.SubframeClock == 3, false, null, Roster);
        Assert.Equal(success, press.PlayTriggerSound);
        Assert.Equal(success ? (byte?)3 : null, press.VibrationPattern);
        Assert.Equal(success ? 31 : 7, press.Widget.TriggerFlashRemaining);
        Assert.False(NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(press.Widget));
        if (offset < 23)
        {
            Assert.Null(press.Contact);
            Assert.Equal(timing, press.Widget.Input.TriggerTiming);
            NativeBattleTriggerWidget held = AtOffset(press.Widget, 23) with { PendingTrigger = true };
            press = NativeBattleTriggerWidgetRules.Advance(held, false, false, null, Roster);
            Assert.False(press.PlayTriggerSound);
        }
        Assert.Equal(new BattleNativeRenzokukenContact(1, 1, timing), press.Contact);
        Assert.Equal((byte)8, press.Widget.ClosingPhase);
    }

    [Fact]
    public void Effect_contact_windows_preserve_the_AB_timeline_and_keep_prompt_lead_separate_from_acceptance()
    {
        BattleNativeRenzokukenBlock block = new(1, [20, 14, 10], NativeBattleRenzokukenRules.Timeline([20, 14, 10]));
        NativeGunbladeTriggerProfile profile = new(0, null, [new(141, [new(15, 34), new(23, 30)])], 6, 2);
        Assert.Null(profile.Bind(0, 160, block));
        Assert.False(profile.UsesNativePoseClock(profile.Bind(0, 160, block)));
        Assert.True(profile.UsesNativePoseClock(profile.Bind(0, 141, block)));
        NativeBattleTriggerWidget widget = NativeBattleTriggerWidget.Register(Source, block, 0, NativeBattleUiServices.Initialize(), Roster) with { TriggerPlan = profile.Bind(0, 141, block) };
        Assert.Equal(new short[] { 61, 117 }, widget.Block.Timeline.InputThresholds);
        NativeBattleTriggerWidget before = AtOffset(widget, 9) with { LastGaugeOffset = 8 };
        BattleNativeRenzokukenGauge gauge = Assert.IsType<BattleNativeRenzokukenGauge>(NativeBattleTriggerWidgetRules.ReadGauge(before, true));
        Assert.Equal(88, gauge.Bars[0].X);
        Assert.True(gauge.ShowTriggerPrompt);
        Assert.False(gauge.TriggerWindowOpen);
        Assert.Equal(44, NativeBattleTriggerWidgetRules.ReadGauge(AtOffset(widget, 28), true)!.Bars[0].X);
        Assert.False(NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(AtOffset(widget, 14)));
        NativeBattleTriggerWidget first = AtOffset(widget, 15);
        Assert.True(NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(first));
        NativeBattleTriggerWidgetStep hit = NativeBattleTriggerWidgetRules.Advance(first with { PendingTrigger = true }, false, false, null, Roster);
        Assert.Equal((short)20, hit.Widget.Input.TriggerTiming);
        Assert.True(hit.PlayTriggerSound);
        Assert.Equal((ushort)1, hit.Widget.TriggeredContacts);
        NativeBattleTriggerWidget restored = NativeBattleTestSnapshots.Independent(hit.Widget) with
        {
            TriggerPlan = NativeBattleTestSnapshots.RestoreJson<NativeGunbladeTriggerPlan>(NativeBattleTestSnapshots.Json(hit.Widget.TriggerPlan!)),
            Input = NativeBattleTestSnapshots.RestoreJson<BattleNativeRenzokukenInputState>(NativeBattleTestSnapshots.Json(hit.Widget.Input))
        };
        Assert.Null(NativeBattleTriggerWidgetRules.Advance(AtOffset(restored, 33), false, false, null, Roster).Contact);
        NativeBattleTriggerWidgetStep receipt = NativeBattleTriggerWidgetRules.Advance(AtOffset(restored, 34), true, false, null, Roster);
        Assert.Equal(new BattleNativeRenzokukenContact(1, 2, 20), receipt.Contact);
        Assert.False(NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(AtOffset(receipt.Widget, 22)));
        Assert.True(NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(AtOffset(receipt.Widget, 23)));
        NativeBattleTriggerWidget last = AtOffset(receipt.Widget, 30) with { PendingTrigger = true };
        Assert.Equal(new BattleNativeRenzokukenContact(2, 2, 32), NativeBattleTriggerWidgetRules.Advance(last, false, false, null, Roster).Contact);
    }

    [Fact]
    public void Selected_automatic_limit_keeps_the_UI_draw_and_both_vibrations_when_the_window_upgrades_a_miss()
    {
        NativeBattleTriggerWidget widget = Window();
        widget = widget with { Block = widget.Block with { ShowBar = 1 }, TriggerPlan = new([new(23, 34)], 6, 2) };
        NativeBattleUiRandomState random = new(0);
        NativeBattleUiRandomState expected = random.Draw(out ushort roll);
        Assert.True(roll <= 0x2000);
        NativeBattleTriggerWidgetStep result = NativeBattleTriggerWidgetRules.Advance(AtOffset(widget, 32), false, true, random, Roster);
        Assert.Equal(expected, result.Random);
        Assert.Equal((short)30, result.Widget.Input.TriggerTiming);
        Assert.Equal((byte)2, result.VibrationPattern);
        Assert.Equal((byte)3, result.AdditionalVibrationPattern);
        Assert.Equal((byte)31, result.Widget.TriggerFlashRemaining);
        Assert.True(result.PlayTriggerSound);
    }

    [Fact]
    public void Thirty_hertz_trigger_clock_filters_only_its_own_pose_edges_and_restarts_at_each_selected_AB()
    {
        NativeBattleUiServices ui = NativeBattleUiServices.Initialize() with { Frame33 = true };
        ui = ui.SampleTriggerPose30(true, out bool first);
        Assert.True(first);
        ui = (ui with { Frame33 = false }).SampleTriggerPose30(false, out bool none);
        Assert.False(none);
        ui = NativeBattleTestSnapshots.Independent(ui);
        ui = (ui with { Frame33 = true }).SampleTriggerPose30(false, out bool held);
        Assert.False(held);
        Assert.True(ui.Frame33);
        ui = ui.SampleTriggerPose30(false, out bool next);
        Assert.True(next);
        _ = ui.SampleTriggerPose30(true, out bool reset);
        Assert.True(reset);
    }

    private static NativeBattleTriggerWidget AtOffset(NativeBattleTriggerWidget widget, int distance)
    {
        int clock = widget.Block.Timeline.InputThresholds[widget.Input.ContactIndex] + distance;
        return widget with { Input = widget.Input with { Phase = 6, PoseClock = checked((short)(clock / 4 * 4)), SubframeClock = (short)(clock % 4) } };
    }

    [Fact]
    public void Actual_registration_consumes_phase_zero_and_hidden_widget_still_reaches_one_timed_contact()
    {
        NativeBattleTriggerWidget widget = Window();
        Assert.Equal((byte)1, widget.Input.Phase);
        Assert.False(widget.Visible);
        BattleNativeRenzokukenContact? contact = null;
        NativeBattleUiServices ui = NativeBattleUiServices.Initialize();
        for (int frame = 0; frame < 30 && contact is null; frame++)
        {
            for (int service = 0; service < 4; service++)
            {
                if (service == 3)
                {
                    ui = ui.QueuePublication(4);
                }
                ui = ui.AdvancePublication();
                int distance = widget.Input.PoseClock + widget.Input.SubframeClock - widget.Block.Timeline.InputThresholds[0];
                widget = widget with { PendingTrigger = distance == 20 };
                NativeBattleTriggerWidgetStep step = NativeBattleTriggerWidgetRules.Advance(widget, ui.Frame33!.Value, false, null, Roster);
                widget = step.Widget;
                contact = step.Contact ?? contact;
            }
        }
        Assert.NotNull(contact);
        Assert.Equal((short)25, contact.TriggerTiming);
        Assert.Equal((byte)1, contact.Index);
        Assert.Equal((byte)1, contact.Total);
        Assert.Equal((byte)8, widget.ClosingPhase);
        Assert.Equal((byte)8, widget.Input.Phase);
    }

    [Fact]
    public void Contact_completion_keeps_the_widget_registered_through_tail_twenty_four_callbacks_and_the_final_frame_edge()
    {
        NativeBattleTriggerWidget widget = Window() with { Input = new(8, 104, 0, 1, 0), ClosingPhase = 8 };
        NativeBattleTriggerWidgetStep step = NativeBattleTriggerWidgetRules.Advance(widget, true, false, null, Roster);
        Assert.Equal((byte)10, step.Widget.ClosingPhase);
        Assert.Equal((short)23, step.Widget.ClosingRemaining);
        Assert.False(step.Unregistered);
        widget = NativeBattleTestSnapshots.Independent(step.Widget);
        for (int callback = 0; callback < 23; callback++)
        {
            step = NativeBattleTriggerWidgetRules.Advance(widget, false, false, null, Roster);
            Assert.Equal(callback == 22, step.BeginClose);
            widget = step.Widget;
        }
        Assert.Equal((byte)12, widget.ClosingPhase);
        Assert.False(NativeBattleTriggerWidgetRules.Advance(widget, false, false, null, Roster).Unregistered);
        Assert.True(NativeBattleTriggerWidgetRules.Advance(widget, true, false, null, Roster).Unregistered);
    }

    [Fact]
    public void Native_automatic_option_draws_only_the_owned_UI_random_stream_at_distance_twenty_five()
    {
        NativeBattleTriggerWidget widget = Window() with { Input = new(6, 68, 2, 0, 0) };
        NativeBattleUiRandomState random = new(123);
        NativeBattleTriggerWidgetStep first = NativeBattleTriggerWidgetRules.Advance(widget, false, true, random, Roster);
        NativeBattleUiRandomState expected = random.Draw(out ushort roll);
        Assert.Equal(expected, first.Random);
        Assert.Equal(roll <= 0x2000 ? (short)1 : (short)25, first.Widget.Input.TriggerTiming);
        NativeBattleTriggerWidget copied = NativeBattleTestSnapshots.Independent(first.Widget);
        Assert.Equal(NativeBattleTriggerWidgetRules.Advance(first.Widget, false, true, first.Random, Roster), NativeBattleTriggerWidgetRules.Advance(copied, false, true, first.Random, Roster));
    }

    [Fact]
    public void Timing_success_has_no_invented_upper_bound_and_retains_the_separate_fourth_WORD()
    {
        NativeBattleTriggerReceipt receipt = new(Source, 1, 1, short.MaxValue, 32);
        receipt.Validate(Roster);
        NativeBattleTriggerReceipt copied = NativeBattleTestSnapshots.Independent(receipt);
        Assert.Equal(receipt, copied);
        Assert.Equal((short)32, copied.WordD96);
        Assert.Throws<InvalidDataException>(() => (receipt with { Timing = -1 }).Validate(Roster));
        Assert.Throws<InvalidDataException>(() => (receipt with { WordD96 = 31 }).Validate(Roster));
        Assert.Throws<InvalidDataException>(() => (receipt with { ContactIndex = -1 }).Validate(Roster));
    }

    private static NativeBattleTriggerWidget Window()
    {
        BattleNativeRenzokukenBlock block = new(0, [16, 9], NativeBattleRenzokukenRules.Timeline([16, 9]));
        return NativeBattleTriggerWidget.Register(Source, block, 0, NativeBattleUiServices.Initialize(), Roster);
    }
}
