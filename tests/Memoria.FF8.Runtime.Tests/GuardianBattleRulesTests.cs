namespace Memoria.FF8.Runtime.Tests;

public sealed class GuardianBattleRulesTests
{
    [Theory]
    [InlineData(110, 1000, 10, 199, true)]
    [InlineData(111, 1000, 10, 199, false)]
    [InlineData(109, 1000, 10, 200, false)]
    [InlineData(110, 999, 10, 0, false)]
    [InlineData(10, 1000, 0, 0, false)]
    [InlineData(10, 1000, 10, 0, false)]
    public void FinisherChecksRemainingHpAndZantetsukenResistance(int hp, int maximum, int damage, int resistance, bool expected)
    {
        Assert.Equal(expected, GuardianBattleRules.CanFinish(hp, maximum, damage, 10, resistance));
        Assert.False(GuardianBattleRules.CanFinish(hp, maximum, damage, null, resistance));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void GuardsCoverEntryMagicAndScriptedStatusesOnBothSides(bool party, bool undead)
    {
        BattleCombatantDefinition Target(bool player) => new()
        {
            Id = player ? "ally" : "enemy", Name = "Target", IsPlayer = player, NativeStatus1 = 0x402,
            NativeStatus0 = player == party && undead ? (ushort)0x40 : (ushort)0, NativeStatusResistances = new byte[40]
        };
        BattleSession session = new(new()
        {
            ChronoGuard = true, DeathGuard = true, NativeStatusRules = new(0, [.. Enumerable.Repeat((byte)30, 14)]),
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(), Combatants = [Target(true), Target(false)]
        }, BattleAtbMode.Normal);
        BattleCombatant actor = session.Combatants.Single(c => c.IsPlayer == party);
        Assert.Equal(undead ? 0x400u : 0u, actor.NativeStatus1);
        actor.NativeStatus1 = 0;
        bool Apply(int index, uint mask, bool battle) => Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(session, "TryApplyNativeStatus", actor, index, mask, battle, 0, 0, (byte)255, false));
        foreach (int bit in new[] { 1, 2, 3 })
        {
            Assert.False(Apply(bit + 8, 1u << bit, true));
            DetachedExpandedAiFixture.InvokeBattle(session, "SetNativeAiStatus", actor, bit + 16, 1);
        }
        Assert.Equal(0u, actor.NativeStatus1);
        // Native Zombie itself prevents magical Doom, but the scripted status setter remains available.
        Assert.False(Apply(18, 0x400, true));
        DetachedExpandedAiFixture.InvokeBattle(session, "SetNativeAiStatus", actor, 26, 1);
        Assert.Equal(undead, (actor.NativeStatus1 & 0x400) != 0);
        Assert.False(Apply(6, 0x40, false));
        Assert.False(Apply(0, 1, false));
        Assert.Equal(undead, (actor.NativeStatus0 & 0x40) != 0);
        Assert.True(Apply(12, 0x10, true));
        DetachedExpandedAiFixture.InvokeBattle(session, "SetNativeAiStatus", actor, 0, 1);
        Assert.Equal(undead, (actor.NativeStatus0 & 1) != 0);
    }

    [Fact]
    public void AutoReviveFollowsKnockoutOnceAndPreservesAutoRegenAcrossForks()
    {
        BattleSession battle = new(new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(), NativeStatusRules = new(0, [.. Enumerable.Repeat((byte)30, 14)]),
            Combatants =
            [
                new() { Id = "ally", Name = "Ally", IsPlayer = true, CurrentHp = 800, MaximumHp = 800, NativeDeathCount = 0, AutoRegen = true, AutoRevive = true },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        static void KnockOut(BattleSession battle)
        {
            DetachedExpandedAiFixture.InvokeBattle(battle, "ApplyDamageCore", battle.Combatants[1], battle.Combatants[0], 800, "Attack", false, true);
        }
        KnockOut(battle);
        Assert.False(battle.Combatants[0].IsAlive);
        BattleSession pending = DetachedExpandedAiFixture.Restore(battle.Capture());
        DetachedExpandedAiFixture.InvokeBattle(pending, "CompleteBattleIfNeeded");
        BattleCombatant recovered = pending.Combatants[0];
        Assert.Equal(BattleOutcome.Active, pending.Outcome);
        Assert.True(recovered.IsAlive);
        Assert.Equal(100, recovered.CurrentHp);
        Assert.Equal(0x10u, recovered.NativeStatus1 & 0x10);
        recovered.NativeStatusTimers[4] = 0;
        DetachedExpandedAiFixture.InvokeBattle(pending, "DispatchNativeStatusTimers");
        Assert.Equal(120, recovered.NativeStatusTimers[4]);
        BattleSession spent = DetachedExpandedAiFixture.Restore(pending.Capture());
        KnockOut(spent);
        DetachedExpandedAiFixture.InvokeBattle(spent, "ResolvePendingAutoRevives");
        Assert.False(spent.Combatants[0].IsAlive);
        Assert.Equal((ushort?)2, spent.Combatants[0].NativeDeathCount);
    }

    [Theory]
    [InlineData(254)]
    [InlineData(245)]
    [InlineData(0)]
    public void PinionsOnlySpendItemsWhileAutomaticAndManualPhoenixShareOneSummon(int route)
    {
        GuardianDefinition phoenix = new() { Id = "tests/rebirth", Name = "Rebirth", AutoSummon = GuardianAutoSummon.Phoenix, Effects = [new(GuardianEffectKind.Phoenix)], OncePerBattle = true };
        NativeCharacterVitals vitals = MagicSystemFixture.Create().DeepCopy().WithGuardianRoster([phoenix]);
        bool acquired = route != 0;
        if (acquired)
        {
            vitals = vitals.AcquireGuardianForce(16);
        }
        BattleSession battle = new(new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(), MagicVitals = vitals,
            NativeSavedBattleFlagsKnownMask = 255, NativeSavedBattleFlags = 0,
            Combatants = [new() { Id = "ally", Name = "Ally", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }],
            GuardianForces = [new(16, 100, 100, acquired)],
            Items = [new(31, 3)]
        }, BattleAtbMode.Normal);
        BattleNativeAction pinion = BattleSession.NativePhoenixRevivalAction() with { Command = 4, AttackType = 14, ActionId = 31 };
        BattleNativeAction automatic = pinion with { Command = 245, ActionId = 1, AttackType = 11 };
        BattleTargetRequest request = new(new BattleTargetSelection.SideGroup(BattleTargetSide.Enemies), BattleTargetEligibility.Living, false, BattleTargetReplacement.None);
        BattleActionPresentation item = new("ally", "enemy", BattleActionPhase.Recovery, request, BattleAbility.Item, 31)
        {
            NativeQueuedCommand = 4,
            NativeAction = pinion,
            IndependentGuardian = new(automatic with { Command = 244 }, 1, null)
        };
        void UsePinion(int remaining)
        {
            Assert.False(battle.IsGuardianCommandBlocked(pinion));
            DetachedExpandedAiFixture.InvokeBattle(battle, "ConsumeNativeItem", 31);
            DetachedExpandedAiFixture.InvokeBattle(battle, "SetNativeSavedBattleFlag", (byte)4);
            DetachedExpandedAiFixture.InvokeBattle(battle, "RegisterGuardianForceSummon", battle.Combatants[0], item);
            BattleSnapshot saved = battle.Capture();
            Assert.Equal(4, saved.NativeScriptState.SavedBattleFlagsSetMask & 4);
            battle = DetachedExpandedAiFixture.Restore(saved);
            Assert.Equal(remaining, battle.Items.Where(stock => stock.Id == 31).Sum(stock => stock.Count));
        }
        bool Available() => Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(battle, "IsGuardianForceAvailableForSummon", 16));
        bool CanFlyIn() => Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(battle, "AllowsAutomaticSummon", GuardianAutoSummon.Phoenix));
        UsePinion(2);
        UsePinion(1);
        Assert.False(battle.HasUsedGuardianForceSummon(16));
        Assert.Equal(acquired, Available());
        Assert.Equal(acquired, CanFlyIn());
        if (!acquired)
        {
            return;
        }
        BattleActionPresentation summon = new("ally", "enemy", BattleActionPhase.Recovery, request, route == 254 ? BattleAbility.GuardianForce : BattleAbility.EnemyAbility, route == 254 ? 16 : 1)
        {
            NativeQueuedCommand = (byte)route,
            NativeAction = route == 245 ? automatic : null,
            NativePlayerReaction = route == 245 ? BattleNativePlayerReaction.AutomaticGuardian : null
        };
        DetachedExpandedAiFixture.InvokeBattle(battle, "RegisterGuardianForceSummon", battle.Combatants[0], summon);
        UsePinion(0);
        Assert.True(battle.HasUsedGuardianForceSummon(16));
        Assert.False(Available());
        Assert.False(CanFlyIn());
        Assert.False(Assert.IsType<bool>(DetachedExpandedAiFixture.InvokeBattle(battle, "TryQueueExpandedPhoenixRecovery")));
    }
}
