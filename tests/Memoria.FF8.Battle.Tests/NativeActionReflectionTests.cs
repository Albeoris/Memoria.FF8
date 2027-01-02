using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

public sealed class NativeActionReflectionTests
{
    [Fact]
    public void GroupMagicReflectsOnceWithOriginalCasterAndDoesNotBounceAgain()
    {
        BattleNativeAction magic = Magic();
        BattleSession battle = BattleTurnClockTestFixture.Create(new BattleDefinition
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeActions = [magic, magic with { Command = 247 }],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 10, false, true) { NativeAction = magic }],
            Combatants =
            [
                new() { Id = "player", Name = "Caster", ModelId = 1, IsPlayer = true, MaximumHp = 1000, CurrentHp = 1000, Magic = 30, InitialAtb = BattleSession.AtbMaximum, NativeStatus1 = 0x80, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 2)] },
                new() { Id = "first", Name = "Reflector1", ModelId = 2, MaximumHp = 1000, CurrentHp = 1000, NativeStatus1 = 0x80 },
                new() { Id = "second", Name = "Reflector2", ModelId = 3, MaximumHp = 1000, CurrentHp = 1000, NativeStatus1 = 0x80 }
            ]
        }, BattleAtbMode.Normal);
        battle.QueueAction("player", "first", BattleAbility.Magic, 1);
        battle.Tick();
        battle = NativeBattleLogicalTestFixture.PrepareAction(battle);
        Assert.Equal(2, battle.Events.Count(item => item.Kind == "Reflect"));
        BattleEvent damage = Assert.Single(battle.Events, item => item.Kind == "Damage");
        Assert.Equal("player", damage.ActorId);
        Assert.Equal("player", damage.TargetId);
        Assert.Equal(1000, battle.Combatants[1].CurrentHp);
        Assert.Equal(1000, battle.Combatants[2].CurrentHp);
        Assert.Equal(1, Assert.Single(battle.Combatants[0].MagicStocks).Count);
        NativeBattleLastAction reflected = battle.Capture().Combatants[0].NativeParticipant!.LastAction!;
        Assert.Equal((byte)247, reflected.Command);
        Assert.Equal((byte)1, reflected.AttackerModelId);
    }

    [Theory]
    [InlineData(false, "second")]
    [InlineData(true, "first")]
    public void DisabledAutomaticReplacementRetainsTheOriginalNativeMask(bool disabled, string expected)
    {
        BattleNativeAction magic = Magic() with { TargetFlags = 0x50, AttackFlags = 1 };
        BattleDefinition definition = new()
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeActions = [magic],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 10, false) { NativeAction = magic }],
            Combatants =
            [
                new() { Id = "player", Name = "Caster", ModelId = 1, IsPlayer = true, Magic = 30, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 2)] },
                new() { Id = "first", Name = "Untargetable", MaximumHp = 1000, CurrentHp = 1000, InitialUntargetable = false },
                new() { Id = "second", Name = "Replacement", MaximumHp = 1000, CurrentHp = 1000 }
            ]
        };
        BattleSession battle = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.TurnBased);
        battle = BattleTurnClockTestFixture.Restore(battle.CaptureForContinuation() with { NativeScriptState = new() { DisableAutomaticTargetReplacement = disabled } });
        battle.QueueAction("player", "first", BattleAbility.Magic, 1);
        battle.Combatants[1].Untargetable = true;
        battle.Tick();
        battle = NativeBattleLogicalTestFixture.PrepareAction(battle);
        Assert.Equal(expected, Assert.Single(battle.Events, item => item.Kind == "Damage").TargetId);
    }

    [Theory]
    [InlineData(false, false, "visible")]
    [InlineData(false, true, "visible")]
    [InlineData(true, false, "hidden")]
    [InlineData(true, true, "hidden")]
    [Trait("Category", "GameplayRegression")]
    public void ReflectedMagicAppliesReplacementAfterSamplingTheOriginalSlot(bool disabled, bool randomHit, string expected)
    {
        BattleNativeAction fire = Magic() with { TargetFlags = 0x54 };
        BattleSession battle = BattleTurnClockTestFixture.Create(new BattleDefinition
        {
            NativeActions = [fire, fire with { Command = 247, TargetFlags = randomHit ? (byte)0x56 : (byte)0x54 }],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 10, false) { NativeAction = fire }],
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, Magic = 30, NativeStatus1 = 0x80, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 2)] },
                new() { Id = "hidden", Name = "Hidden", MaximumHp = 1000, CurrentHp = 1000, InitialUntargetable = true },
                new() { Id = "visible", Name = "Visible", MaximumHp = 1000, CurrentHp = 1000 }
            ]
        }, BattleAtbMode.TurnBased);
        battle.QueueAction("caster", "caster", BattleAbility.Magic, 1);
        battle.Tick();
        // The next byte selects physical enemy slot 3. Replacement must not draw a new slot.
        NativeBattleRandomState random = NativeBattleRandomState.ForecastPhase(2);
        battle = BattleTurnClockTestFixture.Restore(battle.CaptureForContinuation() with { Random = random, NativeScriptState = new() { DisableAutomaticTargetReplacement = disabled } });
        BattleSession prepared = NativeBattleLogicalTestFixture.PrepareAction(battle);
        Assert.Single(prepared.Events, entry => entry.Kind == "Reflect" && entry.TargetId == "caster");
        Assert.Equal(expected, Assert.Single(prepared.Events, entry => entry.Kind == "Damage").TargetId);
        BattleSession.ExpandedHostedInvocation reflected = Assert.Single(NativeBattleLogicalTestFixture.ReadPreparedOperations(prepared).OfType<BattleSession.ExpandedHostedInvocation>(), cast => cast.Header.Command == 247);
        Assert.Equal(expected, Assert.Single(reflected.Contacts).RecipientId);
        NativeBattleRandomState afterSelection = random.Draw(out _);
        if (randomHit)
        {
            // Per-hit sampling rejects vacant slot 6, then selects slot 3 again.
            afterSelection = afterSelection.Draw(out _).Draw(out _);
        }
        Assert.Equal(afterSelection.Draw(out _).Indexes.ToArray(), prepared.Capture().Random!.Indexes.ToArray());
    }

    private static BattleNativeAction Magic()
    {
        return new(2, 1, 1, 1) { Name = "Fire", MagicId = 1, AttackType = 2, Power = 10, HitCount = 1, TargetFlags = 0x40, AttackFlags = 0x11, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = [] };
    }
}
