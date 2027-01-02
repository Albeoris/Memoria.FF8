using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleGuardianBoostTests
{
    internal static NativeGuardianBoostProfile ReviewedProfile { get; } = new(40, 40, 250, 100, true, 4, 6,
        [new(40, 60, 90), new(75, 60, 80), new(80, 55, 70), new(85, 50, 60), new(90, 40, 50), new(95, 35, 35), new(100, 30, 30), new(110, 23, 25), new(120, 15, 20)]);

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ThirtyStepBoostLatchesWarningAcrossTierChangesAndKeepsFinalWarningPressSafe()
    {
        NativeGuardianBoostProfile profile = new(45, 40, 250, 100, true, 15, 14, [new(40, 60, 85, 12), new(46, 1, 1, 0)], 30, 10, true);
        NativeBattleGuardianBoost widget = NativeBattleGuardianBoost.Register(1, 4, true, profile);
        Assert.Equal((short)30, widget.WindowRemaining);
        Assert.Equal((short)120, widget.Remaining);
        NativeBattleUiRandomState random = new(42);
        NativeBattleGuardianBoostStep safe = NativeBattleGuardianBoostRules.Advance(widget with { Phase = 3 }, false, true, false, random, profile);
        NativeBattleUiRandomState expected = random.Draw(out ushort first).Draw(out ushort second);
        Assert.Equal(expected, safe.Random);
        Assert.Equal(30 * (first / 10922 % 3 + second / 10922 % 3 + 2) * 60 / 100, safe.Widget.WindowRemaining);
        Assert.Equal((byte)12, safe.Widget.WarningSteps);
        Assert.Equal((byte)0, safe.Widget.CrossOpacity);
        Assert.Equal((byte)100, NativeBattleGuardianBoostSkip.Complete(safe.Widget, true, safe.Random, profile).RecomputePercent);

        NativeBattleGuardianBoostStep crossed = NativeBattleGuardianBoostRules.Advance(safe.Widget with { WindowRemaining = 13 }, true, true, true, safe.Random, profile);
        Assert.Equal((ushort)46, crossed.Widget.Percent);
        Assert.Equal((byte)64, crossed.Widget.CrossOpacity);
        Assert.Equal((byte)255, (crossed.Widget with { FadeWarning = false }).CrossOpacity);
        NativeBattleGuardianBoost restored = JsonSerializer.Deserialize<NativeBattleGuardianBoost>(JsonSerializer.Serialize(crossed.Widget))!;
        Assert.Equal((byte)12, restored.WarningSteps);
        Assert.Equal((byte)224, (restored with { WindowRemaining = 1 }).CrossOpacity);
        NativeBattleGuardianBoostStep red = NativeBattleGuardianBoostRules.Advance(restored with { WindowRemaining = 1 }, true, true, true, crossed.Random, profile);
        Assert.Equal((ushort)47, red.Widget.Percent);
        Assert.Equal((byte)12, red.Widget.WarningSteps);
        Assert.Equal((byte)255, red.Widget.CrossOpacity);
        Assert.Equal((short)14, red.Widget.WindowRemaining);
        NativeBattleGuardianBoostStep next = NativeBattleGuardianBoostRules.Advance(red.Widget with { WindowRemaining = 1 }, true, true, false, red.Random, profile);
        Assert.Equal((short)15, next.Widget.WindowRemaining);
        Assert.Equal((byte)0, next.Widget.WarningSteps);
        Assert.Equal((byte)0, (next.Widget with { WindowRemaining = 1 }).CrossOpacity);
        NativeBattleGuardianBoostStep noWarningRed = NativeBattleGuardianBoostRules.Advance(next.Widget with { WindowRemaining = 1 }, true, true, false, next.Random, profile);
        Assert.Equal((byte)255, noWarningRed.Widget.CrossOpacity);
        Assert.Equal((ushort)40, NativeBattleGuardianBoostRules.Advance(red.Widget, true, true, true, red.Random, profile).Widget.Percent);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ClockCountsTwoFineStepsForEachStockStepAtEveryPresentationRate()
    {
        foreach (var cadence in new[] { NativeBattleFrameCadence.Original, NativeBattleFrameCadence.Data30, NativeBattleFrameCadence.Display60 })
        {
            NativeBattleUiServices ui = NativeBattleUiServices.Initialize();
            int stock = 0;
            int fine = 0;
            for (int poll = 0; poll < 60; poll++)
            {
                if (poll % cadence.UiPollsPerFrame == 0)
                {
                    ui = ui.QueuePublication(1);
                }
                ui = ui.AdvancePublication(cadence);
                if (NativeBattleGuardianBoostRules.IsTimerStep(ui, cadence, ReviewedProfile))
                {
                    stock++;
                }
                if (NativeBattleGuardianBoostRules.IsTimerStep(ui, cadence, ReviewedProfile with { StepsPerSecond = 30 }))
                {
                    fine++;
                }
            }
            Assert.Equal(15, stock);
            Assert.Equal(30, fine);
        }
    }

    [Fact]
    public void AuthoredBoostKeepsKernelClocksAndSeparatesVisibleBaseFromUntouchedDamage()
    {
        NativeGuardianBoostProfile profile = ReviewedProfile;
        NativeBattleGuardianBoost widget = NativeBattleGuardianBoost.Register(1, 2, true, profile);
        Assert.Equal((short)15, widget.WindowRemaining);
        Assert.Equal((short)30, widget.Remaining);
        Assert.Equal((ushort)40, widget.DisplayPercent);
        Assert.Equal((ushort)0, widget.Percent);
        NativeBattleUiRandomState random = new(42);
        NativeBattleGuardianBoostStep safe = NativeBattleGuardianBoostRules.Advance(widget with { Phase = 3 }, false, true, false, random, profile);
        NativeBattleUiRandomState expected = random.Draw(out ushort first).Draw(out ushort second);
        Assert.Equal(expected, safe.Random);
        Assert.Equal(15 * (first / 10922 % 3 + second / 10922 % 3 + 2) * 60 / 100, safe.Widget.WindowRemaining);
        Assert.Equal(widget.Remaining, safe.Widget.Remaining);
        Assert.Equal((byte)100, NativeBattleGuardianBoostSkip.Complete(safe.Widget, true, safe.Random, profile).RecomputePercent);
        Assert.Equal((byte)85, NativeBattleGuardianBoostSkip.Complete(safe.Widget, true, safe.Random, profile with { Unused = 85 }).RecomputePercent);
    }

    [Fact]
    public void AuthoredBoostPressPrecedesTheNextPhaseTierAndTheResetDisplayDecays()
    {
        NativeGuardianBoostProfile profile = ReviewedProfile;
        NativeBattleGuardianBoost widget = new(4, 100, 1, 1, true, 0, 99, 99);
        NativeBattleUiRandomState random = new(42);
        NativeBattleGuardianBoostStep red = NativeBattleGuardianBoostRules.Advance(widget, true, true, true, random, profile);
        NativeBattleUiRandomState afterRed = random.Draw(out ushort next);
        Assert.Equal(afterRed, red.Random);
        Assert.Equal((ushort)100, red.Widget.Percent);
        Assert.Equal((ushort)100, red.Widget.DisplayPercent);
        Assert.Equal((sbyte)0, red.Widget.Window);
        Assert.Null(red.Widget.WarningSteps);
        Assert.Equal((byte)0, red.Widget.CrossOpacity);
        Assert.Equal(Math.Max(6, 15 * (next / 10922 % 3 + 1) * 30 / 100), red.Widget.WindowRemaining);

        NativeBattleGuardianBoostStep safe = NativeBattleGuardianBoostRules.Advance(red.Widget with { WindowRemaining = 1 }, true, true, true, red.Random, profile);
        NativeBattleUiRandomState afterSafe = afterRed.Draw(out ushort first).Draw(out ushort second);
        Assert.Equal(afterSafe, safe.Random);
        Assert.Equal((ushort)40, safe.Widget.Percent);
        Assert.Equal((ushort)97, safe.Widget.DisplayPercent);
        Assert.Equal((sbyte)1, safe.Widget.Window);
        Assert.Equal(15 * (first / 10922 % 3 + second / 10922 % 3 + 2) * 60 / 100, safe.Widget.WindowRemaining);
        NativeGuardianBoostProfile restoredProfile = JsonSerializer.Deserialize<NativeGuardianBoostProfile>(JsonSerializer.Serialize(profile))!;
        NativeBattleGuardianBoost restored = JsonSerializer.Deserialize<NativeBattleGuardianBoost>(JsonSerializer.Serialize(safe.Widget))!;
        Assert.Equal(NativeBattleGuardianBoostSkip.Complete(safe.Widget, true, safe.Random, profile), NativeBattleGuardianBoostSkip.Complete(restored, true, safe.Random, restoredProfile));
    }

    [Fact]
    public void Preparation_counts_only_publication_edges_then_uses_two_UI_draws()
    {
        NativeBattleGuardianBoost widget = NativeBattleGuardianBoost.Register(1, 2, true);
        NativeBattleUiRandomState random = new(42);
        for (int callback = 0; callback < 100; callback++)
        {
            NativeBattleGuardianBoostStep idle = NativeBattleGuardianBoostRules.Advance(widget, false, true, true, random);
            widget = idle.Widget;
            Assert.Equal(random, idle.Random);
            Assert.Null(idle.RecomputePercent);
        }
        Assert.Equal((short)15, widget.WindowRemaining);
        for (int edge = 0; edge < 15; edge++)
        {
            widget = NativeBattleGuardianBoostRules.Advance(widget, true, true, false, random).Widget;
        }
        Assert.Equal((byte)3, widget.Phase);
        NativeBattleGuardianBoostStep opened = NativeBattleGuardianBoostRules.Advance(widget, false, true, false, random);
        NativeBattleUiRandomState expected = random.Draw(out ushort first).Draw(out ushort second);
        Assert.Equal(expected, opened.Random);
        Assert.Equal(15 * (first / 10922 % 3 + second / 10922 % 3 + 2), opened.Widget.WindowRemaining);
        Assert.Equal((short)30, opened.Widget.Remaining);
        Assert.Equal((sbyte)1, opened.Widget.Window);
    }

    [Fact]
    public void Forbidden_press_resets_to_seventy_five_and_display_decays_without_formula_replay()
    {
        NativeBattleGuardianBoost widget = new(4, 20, 10, 0, true, 4, 200, 200);
        NativeBattleGuardianBoostStep failed = NativeBattleGuardianBoostRules.Advance(widget, false, true, true, null);
        Assert.Equal((ushort)75, failed.Widget.Percent);
        Assert.Equal((ushort)197, failed.Widget.DisplayPercent);
        NativeBattleGuardianBoost ignored = NativeBattleGuardianBoostRules.Advance(widget, false, false, true, null).Widget;
        Assert.Equal((ushort)200, ignored.Percent);
        NativeBattleGuardianBoost success = NativeBattleGuardianBoostRules.Advance(widget with { Window = 1, Percent = 250, DisplayPercent = 250 }, false, true, true, null).Widget;
        Assert.Equal((ushort)250, success.Percent);
        Assert.Equal((ushort)250, success.DisplayPercent);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(75, 75)]
    [InlineData(250, 250)]
    public void Final_edge_recomputes_once_then_later_callback_unregisters(int storedPercent, int appliedPercent)
    {
        NativeBattleGuardianBoost widget = new(4, 1, 10, 1, true, 0, (ushort)storedPercent, (ushort)storedPercent);
        NativeBattleGuardianBoost restored = JsonSerializer.Deserialize<NativeBattleGuardianBoost>(JsonSerializer.Serialize(widget))!;
        NativeBattleGuardianBoostStep final = NativeBattleGuardianBoostRules.Advance(widget, true, true, true, null);
        NativeBattleGuardianBoostStep repeated = NativeBattleGuardianBoostRules.Advance(restored, true, true, true, null);
        Assert.Equal(final, repeated);
        Assert.Equal((byte)appliedPercent, final.RecomputePercent);
        Assert.False(final.Unregister);
        Assert.Equal((byte)6, final.Widget.Phase);
        Assert.False(final.Widget.Enabled);
        NativeBattleGuardianBoostStep close = NativeBattleGuardianBoostRules.Advance(final.Widget, false, true, true, null);
        Assert.True(close.Unregister);
        Assert.Null(close.RecomputePercent);
    }
}
