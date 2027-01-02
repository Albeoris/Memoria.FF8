using System.Numerics;
using System.Reflection;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuardianPresentationTests
{
    [Theory]
    [InlineData(GuardianAutoSummon.Odin, GuardianEffectKind.Odin, 0)]
    [InlineData(GuardianAutoSummon.Gilgamesh, GuardianEffectKind.Gilgamesh, 10)]
    public void Automatic_Zantetsuken_retains_ejection_while_a_charged_guardian_uses_the_configured_power(GuardianAutoSummon automatic, GuardianEffectKind kind, int variant)
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        GuardianDefinition configured = new() { Id = "tests/blade", Name = "Blade", Effects = [new(kind, variant)], AutoSummon = automatic, DamagePower = 80 };
        NativeCharacterVitals vitals = GuardianForceAbilityEditorTests.Source().WithGuardianRoster([configured]).AcquireGuardianForce(16);
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { HitPoints = 9, CustomName = "Dawn" };
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 1u << 16 } };

        CrossoverGuestAbility support = Assert.IsType<CrossoverGuestAbility>(CrossoverGuestHostActions.ProjectSupportAbility(assets, vitals, CrossoverGuestGuardianProgress.Empty, (ushort)(0xF500 | variant)));
        BattleNativeAction original = Assert.Single(assets.NativeActions, action => action.Command == 245 && action.ActionId == variant);
        Assert.Same(original, support.NativeAction);
        Assert.True(CrossoverBattleAbilityRules.IsGuardianEjection(support.NativeAction!));
        Assert.False(original.SplitOnDefeat);

        CrossoverFf8BattleKit kit = new(0, 1, 100, 1, 0, null!, new(0, 0, []), null!, new(0, 5, 0, 10, []), 0, [3], []);
        CrossoverGuestAbility choice = Assert.Single(CrossoverGuestAbilityCatalog.Read(assets, vitals, kit, null, 0));
        Assert.Equal("Dawn", choice.Name);
        Assert.Null(choice.RuleUnsupportedReason);
        BattleNativeAction charged = Assert.IsType<BattleNativeAction>(choice.NativeAction);
        Assert.Equal(80, charged.Power);
        Assert.True(charged.SplitOnDefeat);
        Assert.False(CrossoverBattleAbilityRules.IsGuardianEjection(charged));
        Assert.Equal(original.ReadPresentationInvocation(), charged.ReadPresentationInvocation());
        NativeBattleActionHeaderSlot header = CrossoverNativeMagicPresentation.CastHeader(charged, new BattlePartyActorModel(new("guest")), 2, []);
        Assert.Equal(245, header.Command);
        Assert.Equal(variant, header.Action);
        Assert.Equal(original.MagicId, header.Effect);
        Assert.Equal(0x50B830u, NativeBattleActionGraphics.SelectService(header).Callback);

        NativeBattleActionPresentationData data = Assert.IsType<NativeBattleActionPresentationData>(header.PresentationData);
        Assert.True(data.SplitOnDefeat);
        Assert.True(data.ShouldSplit(Contact(charged, 100, 0, 100)));
        Assert.False(data.ShouldSplit(Contact(charged, 100, 1, 99)));
        Assert.False(data.ShouldSplit(Contact(charged, 100, 0, 0)));
        Assert.False(data.ShouldSplit(Contact(charged, 0, 0, 100)));
        Assert.False(data.ShouldSplit(Contact(charged, 100, 0, 100, missed: true)));
        Assert.False(data.ShouldSplit(Contact(charged, 100, 0, 100, enemy: false)));
    }

    [Theory]
    [InlineData(GuardianAutoSummon.Odin, GuardianEffectKind.Odin, 0)]
    [InlineData(GuardianAutoSummon.Gilgamesh, GuardianEffectKind.Gilgamesh, 10)]
    public void Automatic_Zantetsuken_still_removes_enemies_with_high_hp_in_a_mixed_battle(GuardianAutoSummon automatic, GuardianEffectKind kind, int variant)
    {
        GuardianDefinition configured = new() { Id = "tests/blade", Name = "Blade", Effects = [new(kind, variant)], AutoSummon = automatic, DamagePower = 1 };
        using CrossoverCompositeActionTests.Fixture fixture = new("Blade", 0, 0, guardianDefinition: configured);
        fixture.BindAutomaticSupport(automatic == GuardianAutoSummon.Odin ? (byte)2 : (byte)8, 0);
        fixture.SetSupportClock(entry: false);
        fixture.SelectBattleRandom(random => random.NextByte() <= 8 && (variant == 0 || random.NextByte() >= 192));
        Ff7BattleSession host = fixture.ProcessHost;
        bool started = false;
        for (int tick = 0; tick < 6000 && (!started || host.IsGuestAutomaticSummonOccupied); tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            started |= host.Action?.Command.GuestAbility == (0xF500 | variant);
        }
        Assert.True(started);
        Assert.False(host.IsGuestAutomaticSummonOccupied);
        Assert.All(host.Actors.Where(actor => actor.Actor.Slot >= 4), actor => Assert.Equal(0u, actor.Actor.HitPoints));
    }

    [Fact]
    public void Automatic_Odin_respects_enemy_immunity_even_if_his_charged_attack_deals_damage()
    {
        GuardianDefinition configured = new() { Id = "tests/blade", Name = "Blade", Effects = [new(GuardianEffectKind.Odin)], AutoSummon = GuardianAutoSummon.Odin, DamagePower = 80 };
        using CrossoverCompositeActionTests.Fixture fixture = new("Blade", 0, 0, guardianDefinition: configured);
        fixture.BindAutomaticSupport(2, 0);
        Ff7BattleSession host = fixture.ProcessHost;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        Assert.NotNull(guest.SelectAutomaticSupport(host, Ff7BattleGuestSupportStage.Entry, false, false, () => 0));
        Ff7BattleSnapshot state = host.Capture();
        int enemy = Array.FindIndex(state.Actors, actor => actor.Actor.Slot == 4);
        Ff7BattleActorState previous = state.Actors[enemy];
        uint statuses = previous.Actor.Statuses | Ff7NativeBattleStatuses.DeathForce;
        state.Actors[enemy] = previous with { Actor = previous.Actor with { Statuses = statuses }, Timers = Ff7NativeBattleStatusClock.Apply(previous.Timers, previous.Actor.Statuses, statuses) };
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
        Assert.Null(guest.SelectAutomaticSupport(host, Ff7BattleGuestSupportStage.Entry, false, false, () => throw new InvalidOperationException("Protected targets must prevent the Odin roll.")));
    }

    [Theory]
    [InlineData(GuardianEffectKind.Odin, 0)]
    [InlineData(GuardianEffectKind.Gilgamesh, 10)]
    public void Charged_Zantetsuken_splits_only_the_defeated_enemy_in_a_mixed_battle(GuardianEffectKind kind, int variant)
    {
        GuardianDefinition configured = new() { Id = "tests/blade", Name = "Blade", Effects = [new(kind, variant)], DamagePower = 80 };
        using CrossoverCompositeActionTests.Fixture fixture = new("Blade", 0, 0, guardianDefinition: configured, fragileEnemySlot: 4);
        CrossoverNativeMagicPresentationState? invocation = null;
        HashSet<BattleModelOwner> renderedSplits = [];
        fixture.Execute(observe: (_, battle, guest) =>
        {
            if (guest.ActiveAbility?.Presentation is { Effect.Invoked: true } current)
            {
                invocation ??= current;
            }
            if (guest.EffectVisual is { Ordering: { } ordering } visual)
            {
                foreach (var packet in ordering.Packets)
                {
                    if (packet.PilotGeometry is { ForeignSurface: not null, Identity.ModelOwner: { Side: BattleSide.Enemies } owner } && renderedSplits.Add(owner))
                    {
                        Assert.True(visual.Draw(new CrossoverEffectViewportCapture(), battle.RenderCameraOutput, 320, 240) > 0);
                    }
                }
            }
        });
        Assert.NotNull(invocation);
        Assert.Equal(245, invocation.Command);
        Assert.Equal(variant, invocation.Action!.ReadPresentationInvocation().Argument);
        CrossoverNativeMagicTarget defeated = Assert.Single(invocation.BoundContacts, contact => contact.Contact.SplitOnImpact);
        Assert.Equal(4, defeated.HostSlot);
        Assert.Equal(defeated.Contact.Recipient, Assert.Single(renderedSplits));
        Assert.Contains(invocation.BoundContacts, contact => contact.HostSlot > 4 && !contact.Contact.SplitOnImpact);
        Ff7BattleSession host = fixture.ProcessHost;
        Assert.Equal(0u, host.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
        Assert.All(host.Actors.Where(actor => actor.Actor.Slot > 4), actor => Assert.InRange(actor.Actor.HitPoints, 1u, 59999u));
    }

    [Theory]
    [InlineData(GuardianEffectKind.Boko, 244, 2)]
    [InlineData(GuardianEffectKind.Boko, 244, 3)]
    [InlineData(GuardianEffectKind.Boko, 244, 4)]
    [InlineData(GuardianEffectKind.Boko, 244, 5)]
    [InlineData(GuardianEffectKind.Phoenix, 245, 1)]
    [InlineData(GuardianEffectKind.Moomba, 244, 15)]
    public void Charged_guardian_draws_its_support_attack_in_a_mixed_battle(GuardianEffectKind kind, int command, int argument)
    {
        GuardianDefinition configured = new() { Id = "tests/echo", Name = "Echo", Effects = [new(kind)] };
        NativePocketStationState? pocket = null;
        if (kind == GuardianEffectKind.Boko && argument != 2)
        {
            using GameAssets game = new(TestResources.GameDirectory);
            NativePocketStationState initial = game.ReadNewGamePocketStation();
            pocket = initial with { Raw = initial.Raw.SetItem(0, (byte)((initial.Flags | 1) & ~2)).SetItem(1, 10).SetItem(45, checked((byte)(argument - 2))) };
        }
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 0, 0, deadTarget: 1, guardianDefinition: configured, pocket: pocket);
        Ff7BattleSession host = fixture.ProcessHost;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.True(option.UnsupportedReason is null, option.UnsupportedReason);
        ushort targets = option.ValidTargets;
        if (option.SelectSingle && option.GroupUses == 0)
        {
            targets = (ushort)(targets & -targets);
        }
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, targets));
        bool drawn = false;
        for (int tick = 0; tick < 6000; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            Assert.Null(guest.LastPresentationOmission);
            if (!drawn && guest.ActiveAbility?.Presentation is { Effect.Invoked: true } current && guest.EffectVisual is { Ordering.Packets.Count: > 0 } visual)
            {
                Assert.Equal(command, current.Command);
                Assert.Equal(argument, current.Action!.ReadPresentationInvocation().Argument);
                if (kind == GuardianEffectKind.Boko && argument == 5 && !visual.Ordering.Packets.Any(packet => packet.PilotGeometry is { ForeignSurface: not null, Identity: { Effect: 100, ModelOwner.Side: BattleSide.Enemies } }))
                {
                    continue;
                }
                drawn = visual.Draw(new CrossoverEffectViewportCapture(), host.RenderCameraOutput, 320, 240) > 0;
            }
            if (!guest.ProcessActive && guest.Invocation is null && host.Action is null && !host.IsGuestAutomaticSummonOccupied)
            {
                break;
            }
        }
        Assert.True(drawn);
        Assert.False(guest.ProcessActive);
        Assert.Null(guest.Capture().GuardianCharge);
        Assert.Equal(kind == GuardianEffectKind.Phoenix, host.Actors.Single(actor => actor.Actor.Slot == 1).Actor.HitPoints > 0);
    }

    private sealed record Material : INativeBattleForeignMaterial;

    [Fact]
    public void The_host_stage_is_clipped_to_native_coordinates_with_interpolated_materials()
    {
        NativeBattleForeignSurface surface = new(new Material(), [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [Vector4.Zero, Vector4.UnitX, Vector4.UnitY]);
        NativeBattleArenaFace crossing = new(new(0, 0, 0), new(32765, 0, 0), new(32769, 0, 0), new(32765, 4, 0), surface);
        NativeBattleArenaFace outside = crossing with { A = new(0, 0, -40000), B = new(1, 0, -40000), C = new(0, 1, -40000) };
        var faces = NativeBattleArenaDrawing.NativeTriangles(new([crossing, outside]));
        Assert.Equal(2, faces.Length);
        Assert.All(faces, face => Assert.Same(surface.Material, face.Surface.Material));
        Assert.Equal(new NativeBattleVector(short.MaxValue, 0, 0), faces[0].B);
        Assert.Equal(new NativeBattleVector(short.MaxValue, 2, 0), faces[0].C);
        Assert.Equal(new Vector2(0.5f, 0), faces[0].Surface.Uv[1]);
        Assert.Equal(new Vector4(0.5f, 0.5f, 0, 0), faces[0].Surface.Colors[2]);
    }

    private static NativeBattleContactHalf Contact(BattleNativeAction attack, uint before, uint after, int damage, bool missed = false, bool enemy = true)
    {
        Ff7BattleActionVitals target = new(before, 100, 0, 0, 0);
        Ff7BattleActionReceipt receipt = new(target, target with { Hp = after, Statuses = after == 0 ? 1u : 0 }, new(missed, false, damage), 0, 0);
        Ff7BattleGuestPreparedContact prepared = new(new(1, 300, 0, 0, enemy ? 4 : 1), target, target, receipt);
        BattleModelOwner owner = enemy ? new BattleEnemyActorModel(new("enemy")) : new BattlePartyActorModel(new("ally"));
        return CrossoverGuestHostActions.PreparedPresentationContact(attack, prepared, owner);
    }
}
