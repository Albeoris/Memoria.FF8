using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7GuestLimitProcessUiTests
{
    [Theory]
    [InlineData(ControlDevice.Keyboard)]
    [InlineData(ControlDevice.Controller)]
    public void DuelPanelUsesTheDisplayedBindingsAndOwnsInputUntilDismissed(ControlDevice device)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Duel", 1, 4, nativeProcess: true);
        fixture.OpenNativeSelection();
        fixture.AdvanceToNativeInput();
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        Ff7Scene scene = Scene(fixture);
        KeyboardInput input = Get<KeyboardInput>(scene, "sharedInput");
        input.Profile = input.Profile.SwapDuelButtons(device, ControlAction.Confirm, ControlAction.Menu);
        MethodInfo sampleInput = typeof(Ff7Scene).GetMethod("SampleSharedInput", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Set(scene, "acceptsInput", true);
        Sample(false);
        Sample(true, withShortcut: true);
        Assert.True(Read(scene));
        Assert.Equal((ushort)0x40, input.HeldControlButtons);
        Assert.Equal((ushort)0x20, Get<ushort>(provider, "processButtons"));
        Assert.Equal(input.NativeButtonBindingHint(0x40), input.DuelButtonBindingHint(0x20));
        BattleUiTests.TestCanvas canvas = Draw(scene);
        foreach (BattleNativeDuelChoice choice in provider.DuelProcessChoices.Where(choice => choice.Learned))
        {
            Assert.Contains(choice.Name, canvas.Texts);
            Assert.Contains(string.Join(" ", choice.Buttons.Select(input.DuelButtonBindingHint)), canvas.Texts);
        }
        InputFrame hostInput = Get<InputFrame>(scene, "semanticInput");
        bool openedDebug = input.DebugRoomRequested;

        Sample(false);
        Assert.True(Read(scene));
        Assert.Equal((ushort)0, Get<ushort>(provider, "processButtons"));
        Set(scene, "unavailableBattleCommand", new Ff7BattleCommandOption(Ff7BattleCommand.Magic, 0, 0, true, false));
        Sample(true);
        Assert.True(Get<InputFrame>(scene, "semanticInput").Confirm);
        Assert.True((bool)typeof(Ff7Scene).GetMethod("ReadUnavailableBattleCommand", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, [false])!);
        Assert.Null(Get<object?>(scene, "unavailableBattleCommand"));
        Sample(true);
        Assert.True(Read(scene));
        Assert.Multiple(
            () => Assert.Equal(default(InputFrame), hostInput),
            () => Assert.False(openedDebug),
            () => Assert.Equal((ushort)0, Get<ushort>(provider, "processButtons")));
        Sample(false);
        Sample(true);
        Assert.True(Read(scene));
        Assert.Equal((ushort)0x20, Get<ushort>(provider, "processButtons"));

        void Sample(bool pressed, bool withShortcut = false)
        {
            KeyboardState keys = default;
            if (pressed && device == ControlDevice.Keyboard)
            {
                keys = withShortcut ? new(Keys.X, Keys.F2) : new(Keys.X);
            }
            GamePadState pad = new(Vector2.Zero, Vector2.Zero, 0, 0, pressed && device == ControlDevice.Controller ? Buttons.A : Buttons.None);
            sampleInput.Invoke(scene, [keys, pad]);
        }
    }

    [Fact]
    public void Shot_panel_forwards_fire_and_finish_to_native_process()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Shot", 2, 4, nativeProcess: true);
        fixture.OpenNativeSelection(0x0E00);
        fixture.AdvanceToNativeInput();
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        Ff7Scene scene = Scene(fixture);
        KeyboardInput input = Get<KeyboardInput>(scene, "sharedInput");
        Set(input, "<GunbladeTriggerRequested>k__BackingField", true);
        Assert.True(Read(scene));
        Assert.Equal(BattleNativeShotPhase.Ready, provider.ShotProcess!.Phase);
        AdvanceUntil(BattleNativeShotPhase.AwaitingEffect);
        Assert.Equal(BattleNativeShotPhase.AwaitingEffect, provider.ShotProcess!.Phase);
        Assert.Contains("2 ammo", Draw(scene).Texts);
        Set(input, "<GunbladeTriggerRequested>k__BackingField", false);
        Set(scene, "semanticInput", new InputFrame(0, 0, false, true, false, false));
        Assert.True(Read(scene));
        AdvanceUntil(BattleNativeShotPhase.Ending);
        Assert.Equal(BattleNativeShotPhase.Ending, provider.ShotProcess!.Phase);

        void AdvanceUntil(BattleNativeShotPhase phase)
        {
            for (int tick = 0; tick < 60 && provider.ShotProcess?.Phase != phase; tick++)
            {
                fixture.ProcessHost.Advance(waitForCommand: true);
            }
        }
    }

    [Fact]
    public void Shot_preflights_the_selected_enemy_and_an_exhausted_shared_stock_closes_without_debit()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Shot", 2, 4, nativeProcess: true);
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        CrossoverGuestEncounter encounter = Get<CrossoverGuestEncounter>(provider, "encounter");
        BattleAssets assets = Get<BattleAssets>(provider, "assets");
        BattleNativeAction shot = Assert.Single(assets.NativeActions, action => action is { Command: 237, ActionId: 0 });
        Set(provider, "processTarget", (ushort)(1 << 5));
        MethodInfo preflightTarget = typeof(CrossoverGuestHostActions).GetMethod("ProcessActionTarget", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(5, (int)preflightTarget.Invoke(provider, [shot])!);

        Ff7BattleSession host = fixture.ProcessHost;
        Set(provider, "mixedProcessActive", true);
        Set(provider, "processClock", host.Tick);
        Set(provider, "mixedShot", new BattleNativeShotState(0, BattleTargetRequest.None, 200, 200, 3, BattleNativeShotPhase.Ready)
        {
            Widget = NativeBattleShotWidgetState.Register(200) with { Phase = 5 }
        });
        for (int round = 0; round < 3; round++)
        {
            encounter.Items = encounter.Items!.Reserve(new(host.RequestId, host.Tick, 1, 5, 101)).Complete(1, 5, 101, false);
        }
        provider.TriggerProcessShot();
        provider.AdvanceProcess(host.Tick + 4);
        Assert.Equal((byte)0, provider.ShotProcess?.RemainingAmmo);
        Assert.Equal(BattleNativeShotPhase.Ending, provider.ShotProcess?.Phase);
        Assert.DoesNotContain(encounter.Items!.Ledger, debit => debit.Selection.ActorSlot == provider.ActorSlot);
        Assert.Equal(3, encounter.Items.Ledger.Length);
    }

    [Fact]
    public void Slots_Do_over_changes_source_roll_and_Cast_accepts_current_roll()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Slot", 5, 4, nativeProcess: true);
        fixture.OpenNativeSelection();
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        Ff7Scene scene = Scene(fixture);
        CrossoverNativeRenzokukenSelection before = Get<CrossoverNativeRenzokukenSelection>(provider, "limitSelection");
        Set(scene, "semanticInput", new InputFrame(0, 0, true, false, false, false));
        Assert.True(Read(scene));
        Assert.NotEqual(before.Random.Indexes, Get<CrossoverNativeRenzokukenSelection>(provider, "limitSelection").Random.Indexes);
        fixture.SelectSlotsSpell("Fire");
        Set(scene, "mixedSlotsChoice", 1);
        Assert.True(Read(scene));
        Assert.False(provider.SlotsChoosing);
        Assert.True(provider.ProcessActive);
    }

    [Fact]
    public void Unsupported_Slots_cast_can_be_dismissed_then_rerolled_or_cancelled()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Slot", 5, 4, nativeProcess: true);
        fixture.OpenNativeSelection();
        fixture.SelectSlotsSpell("Rapture");
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        Ff7Scene scene = Scene(fixture);
        Set(scene, "mixedSlotsChoice", 1);
        Set(scene, "semanticInput", new InputFrame(0, 0, true, false, false, false));
        Assert.True(Read(scene));
        Assert.True(provider.SlotsChoosing);
        Assert.NotNull(provider.ProcessFailure);
        Assert.True(Read(scene));
        Assert.NotNull(Get<object?>(scene, "unavailableBattleCommand"));
        Assert.True((bool)typeof(Ff7Scene).GetMethod("ReadUnavailableBattleCommand", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, [false])!);
        Assert.Null(Get<object?>(scene, "unavailableBattleCommand"));
        Set(scene, "semanticInput", new InputFrame(0, 0, false, true, false, false));
        Assert.True(Read(scene));
        Assert.False(provider.ProcessActive);
        Assert.Equal(0, fixture.ProcessHost.ReadyPlayer);
    }

    [Fact]
    public void Standard_Slots_cancel_keeps_Crisis_and_reopens_the_same_turn_with_advanced_random()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Slot", 5, 4, nativeProcess: true);
        fixture.OpenNativeSelection();
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        Ff7BattleSession host = fixture.ProcessHost;
        Ff7Scene scene = Scene(fixture);
        CrossoverNativeRenzokukenSelection opened = Get<CrossoverNativeRenzokukenSelection>(provider, "limitSelection");
        Set(scene, "semanticInput", new InputFrame(0, 0, true, false, false, false));
        Assert.True(Read(scene));
        CrossoverNativeRenzokukenSelection rolled = Get<CrossoverNativeRenzokukenSelection>(provider, "limitSelection");
        Assert.NotEqual(opened.Random.Indexes, rolled.Random.Indexes);
        Set(scene, "semanticInput", new InputFrame(0, 0, false, true, false, false));
        Assert.True(Read(scene));
        Assert.Equal(0, host.ReadyPlayer);
        Assert.Equal(rolled, provider.Capture().LimitSelection);
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, 0x1000, 1));
        fixture.AdvanceToNativeInput();
        CrossoverNativeRenzokukenSelection reopened = Get<CrossoverNativeRenzokukenSelection>(provider, "limitSelection");
        Assert.Equal(rolled.Crisis, reopened.Crisis);
        Assert.Equal(rolled.ReadyTick, reopened.ReadyTick);
        Assert.NotEqual(rolled.Random.Indexes, reopened.Random.Indexes);
        fixture.SelectSlotsSpell("Fire");
        Set(scene, "mixedSlotsChoice", 1);
        Set(scene, "semanticInput", new InputFrame(0, 0, true, false, false, false));
        Assert.True(Read(scene));
        Assert.False(provider.SlotsChoosing);
        CrossoverNativeRenzokukenSelection accepted = Get<CrossoverNativeRenzokukenSelection>(provider, "limitSelection");
        Assert.Equal(0, accepted.Crisis);
        Assert.Null(accepted.ReadyTick);
        for (int tick = 0; tick < 2000 && provider.ProcessActive; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.False(provider.ProcessActive);
        Assert.Null(host.GuestAbilityFailure);
        Assert.Equal(0, host.Actors.Single(actor => actor.Actor.Slot == 0).Gauge);
    }

    [Theory]
    [InlineData((ushort)0x1300)]
    [InlineData((ushort)0x1304)]
    public void Rinoa_noninteractive_Limit_leaves_the_other_host_actor_ready(ushort ability)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true);
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        Ff7BattleSession host = fixture.ProcessHost;
        provider.BindLimitProgress(Get<GameplaySaveLimitProgress>(provider, "originLimitProgress") with { AngeloFlags = 0x10 });
        Set(provider, "limitSelection", new CrossoverNativeRenzokukenSelection(NativeBattleRandomState.Initialize(0), host.Tick, 4));
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, ability, 1));
        Ff7BattleSnapshot snapshot = host.Capture();
        Set(host, "state", snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot == 1 ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true, Actor = actor.Actor with { Statuses = 0 } } : actor).ToArray() });
        for (int tick = 0; tick < 240 && !provider.ProcessActive; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.True(provider.ProcessActive);
        Assert.Equal(1, host.ReadyPlayer);
        Assert.False(Read(Scene(fixture)));
        Assert.True(host.Submit(1, Ff7BattleCommand.Defend, 0, 2));
    }

    [Fact]
    public async Task Slots_draw_reads_only_the_current_roll_and_a_pending_cast_submits_after_admission()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Slot", 5, 4, nativeProcess: true);
        fixture.OpenNativeSelection();
        fixture.SelectSlotsSpell("Fire");
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        using CrossoverGuestCapabilityPreparation preparation = new(TestResources.GameDirectory);
        provider.EnableCapabilityPreparation(preparation);
        Ff7Scene scene = Scene(fixture);
        Assert.Contains("Checking presentation", Draw(scene).Texts);
        provider.PrepareCommandCapabilities();
        provider.AcceptProcessSlots();
        Assert.True(provider.SlotsChoosing);
        Assert.Null(provider.ProcessFailure);
        Assert.Throws<NotSupportedException>(() => provider.CaptureActor());

        fixture.SelectSlotsSpell("Rapture");
        provider.PrepareCommandCapabilities();
        Assert.DoesNotContain("Checking presentation", Draw(scene).Texts);
        Assert.NotNull(provider.SlotsCastUnsupportedReason);
        provider.AcceptProcessSlots();
        Assert.NotNull(provider.ProcessFailure);
        provider.ClearProcessFailure();
        fixture.SelectSlotsSpell("Fire");
        provider.PrepareCommandCapabilities();
        provider.AcceptProcessSlots();

        CancellationToken stop = TestContext.Current.CancellationToken;
        Stopwatch timeout = Stopwatch.StartNew();
        while (provider.SlotsChoosing && provider.ProcessFailure is null && timeout.Elapsed < TimeSpan.FromSeconds(15))
        {
            provider.PrepareCommandCapabilities();
            fixture.ProcessHost.Advance(waitForCommand: true);
            await Task.Delay(1, stop);
        }
        Assert.Null(provider.ProcessFailure);
        Assert.False(provider.SlotsChoosing);
        Assert.True(provider.ProcessActive);
    }

    [Fact]
    public async Task Duel_finisher_draw_reads_the_worker_proof_with_the_retained_move_set()
    {
        using CrossoverCompositeActionTests.Fixture legacy = new("Duel", 1, 4, nativeProcess: true);
        legacy.OpenNativeSelection();
        legacy.AdvanceToNativeInput();
        BattleNativeDuelChoice original = FindDuelChoice(legacy.ProcessProvider, choice => choice.Finisher);
        string? expected = legacy.ProcessProvider.DuelProcessChoiceUnsupportedReason(original);
        using CrossoverCompositeActionTests.Fixture fixture = new("Duel", 1, 4, nativeProcess: true);
        fixture.OpenNativeSelection();
        fixture.AdvanceToNativeInput();
        BattleNativeDuelChoice choice = FindDuelChoice(fixture.ProcessProvider, choice => choice.Finisher);
        Assert.Equal(original.ActionId, choice.ActionId);
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        using CrossoverGuestCapabilityPreparation preparation = new(TestResources.GameDirectory);
        provider.EnableCapabilityPreparation(preparation);
        Ff7Scene scene = Scene(fixture);
        Assert.True(provider.IsProcessCapabilityChecking(provider.DuelProcessChoiceUnsupportedReason(choice)));
        Assert.Contains(Draw(scene).Texts, text => text.Contains("Checking presentation", StringComparison.Ordinal));
        long tick = fixture.ProcessHost.Tick;
        NativeCharacterVitals stock = provider.WorkingStock;
        CancellationToken stop = TestContext.Current.CancellationToken;
        Stopwatch timeout = Stopwatch.StartNew();
        while (provider.IsProcessCapabilityChecking(provider.DuelProcessChoiceUnsupportedReason(choice)) && timeout.Elapsed < TimeSpan.FromSeconds(15))
        {
            provider.PrepareCommandCapabilities();
            await Task.Delay(1, stop);
        }
        Assert.Equal(expected, provider.DuelProcessChoiceUnsupportedReason(choice));
        Assert.Equal(tick, fixture.ProcessHost.Tick);
        Assert.Same(stock, provider.WorkingStock);
    }

    [Fact]
    public void Closed_Duel_checks_confirmed_move_across_updates_without_advancing_the_live_owner()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Duel", 1, 4, nativeProcess: true);
        fixture.OpenNativeSelection();
        fixture.AdvanceToNativeInput();
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        Ff7BattleSession host = fixture.ProcessHost;
        var presented = typeof(CrossoverGuestHostActions).GetProperty("PresentedFire", BindingFlags.Instance | BindingFlags.NonPublic)!;
        NativeBattleEffectPresentation? effect = null;
        for (int tick = 0; tick < 1000; tick++)
        {
            effect = (presented.GetValue(provider) as CrossoverGuestFireHostState)?.Presentation.Effect;
            if (effect is { ServiceComplete: true })
            {
                break;
            }
            host.Advance(waitForCommand: true);
        }
        Assert.True(effect?.ServiceComplete);
        BattleNativeDuelChoice choice = FindDuelChoice(provider, choice => !choice.Finisher && choice.Name == "Dolphin Blow");
        using CrossoverGuestCapabilityPreparation preparation = new(TestResources.GameDirectory);
        provider.EnableCapabilityPreparation(preparation);
        provider.PrepareCommandCapabilities();
        Assert.Equal("Checked on selection", provider.ProcessCapabilityStatus(provider.DuelProcessChoiceUnsupportedReason(choice)));
        for (int pulse = 0; pulse < 2 * choice.Buttons.Length - 1; pulse++)
        {
            provider.SetProcessButtons((pulse & 1) == 0 ? choice.Buttons[pulse / 2] : (ushort)0);
            host.Advance(waitForCommand: true);
        }
        for (int tick = 0; tick < 32 && !provider.IsProcessCapabilityChecking(provider.DuelProcessChoiceUnsupportedReason(choice)); tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.True(provider.IsProcessCapabilityChecking(provider.DuelProcessChoiceUnsupportedReason(choice)));
        Assert.Throws<NotSupportedException>(() => provider.CaptureActor());
        var startTick = host.Tick;
        var liveSource = effect!.Source;
        var liveRandom = effect.Random;
        Func<int, Ff7BattleActorGeometry> liveGeometry = Get<Func<int, Ff7BattleActorGeometry>>(provider, "readForeignGeometry");
        Func<int, Ff7BattleActorGeometry> replacedGeometry = _ => throw new InvalidOperationException("The private preflight must use the geometry captured at confirmation.");
        Set(provider, "readForeignGeometry", replacedGeometry);
        int updates = 0;
        while (provider.IsProcessCapabilityChecking(provider.DuelProcessChoiceUnsupportedReason(choice)) && updates < 4096)
        {
            provider.PrepareCommandCapabilities();
            updates++;
        }
        Set(provider, "readForeignGeometry", liveGeometry);
        Assert.True(updates > 1);
        Assert.Null(provider.DuelProcessChoiceUnsupportedReason(choice));
        Assert.Equal(startTick, host.Tick);
        Assert.Equal(liveRandom, effect.Random);
        Assert.Same(liveSource, effect.Source);
        for (int tick = 0; tick < 32 && provider.Invocation?.GuestAbility != (ushort)(0xF100 | choice.ActionId); tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.Equal((ushort)(0xF100 | choice.ActionId), provider.Invocation?.GuestAbility);
    }

    private static BattleNativeDuelChoice FindDuelChoice(CrossoverGuestHostActions provider, Func<BattleNativeDuelChoice, bool> desired)
    {
        BattleNativeDuelState duel = Assert.IsType<BattleNativeDuelState>(provider.DuelProcess);
        Queue<byte> moves = new([duel.MoveSetId]);
        HashSet<byte> visited = [];
        while (moves.TryDequeue(out byte moveSet))
        {
            if (!visited.Add(moveSet))
            {
                continue;
            }
            Set(provider, "mixedDuel", duel with { MoveSetId = moveSet, WidgetRevealQ12 = 4096 });
            foreach (BattleNativeDuelChoice choice in provider.DuelProcessChoices.Where(choice => choice.Learned))
            {
                if (desired(choice))
                {
                    return choice;
                }
                moves.Enqueue(choice.MoveSetId);
            }
        }
        throw new InvalidDataException("The requested recipe is unreachable from the original Duel move set.");
    }

    private static Ff7Scene Scene(CrossoverCompositeActionTests.Fixture fixture)
    {
        CrossoverMixedBattle mixed = (CrossoverMixedBattle)RuntimeHelpers.GetUninitializedObject(typeof(CrossoverMixedBattle));
        Set(mixed, "<Guests>k__BackingField", new[] { fixture.ProcessProvider });
        Set(mixed, "<Host>k__BackingField", fixture.ProcessHost);
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        Set(scene, "mixedCombat", mixed);
        Set(scene, "sharedInput", new KeyboardInput());
        Set(scene, "envelope", new CombinedSessionSave());
        return scene;
    }

    private static bool Read(Ff7Scene scene) => (bool)typeof(Ff7Scene).GetMethod("ReadGuestLimitProcess", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, [TimeSpan.Zero, false, false])!;

    private static BattleUiTests.TestCanvas Draw(Ff7Scene scene)
    {
        BattleUiTests.TestCanvas canvas = new();
        Assert.True((bool)typeof(Ff7Scene).GetMethod("DrawGuestLimitProcess", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, [canvas, new UiTheme(), new BattleHudLayout(new(0, 0, 960, 672)), 1f])!);
        return canvas;
    }

    private static T Get<T>(object owner, string field) => (T)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Set(object owner, string field, object value) => owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, value);
}
