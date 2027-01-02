namespace Memoria.FF8.Runtime.Tests;

public sealed class GuardianCommandTests
{
    private static readonly BattleNativeAction Attack = new(1, 0, 4, 1)
    {
        Name = "Attack", MagicId = 0, AttackType = 1, Power = 20, HitCount = 1, TargetFlags = 0x50, AttackFlags = 0,
        DamagePresentation = 4, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
        Hit = 255, Critical = 0, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
    };

    private static BattleSession Start(bool blind = false, bool hide = false)
    {
        return new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = [.. new byte[39]],
            NativeStatusRules = new(0, [.. Enumerable.Repeat((byte)30, 14)]),
            Combatants =
            [
                new()
                {
                    Id = "user", Name = "User", IsPlayer = true, MaximumHp = 1000, CurrentHp = 800, Attack = 35, ModelId = 1, NativeAttack = Attack, InitialAtb = BattleSession.AtbMaximum,
                    NativeStatus0 = blind ? (ushort)8 : (ushort)0, Abilities = [BattleAbility.Attack, BattleAbility.NativeCommand],
                    NativeCommands = [new(1, "Attack", 0x50, 0), new(EngineGuardianAbilities.TauntCommand, "Taunt", 0x50, 0), new(EngineGuardianAbilities.SightUnseeingCommand, "Sight Unseeing", 0x50, 0)],
                    NativeCommandSlots = [1, EngineGuardianAbilities.TauntCommand, EngineGuardianAbilities.SightUnseeingCommand, 0]
                },
                new() { Id = "target", Name = "Target", IsPlayer = true, MaximumHp = 1000, CurrentHp = 100, NativeStatus0 = 0x100, Hide = hide },
                new() { Id = "other", Name = "Other", IsPlayer = true, MaximumHp = 1000, CurrentHp = 950 },
                new() { Id = "enemy", Name = "Enemy", MaximumHp = 9000, CurrentHp = 9000, NativeStatusResistances = new byte[40] }
            ]
        }, BattleAtbMode.Normal);
    }

    [Fact]
    public void SightUnseeingRequiresAndConsumesBlind()
    {
        BattleSession blocked = Start();
        Assert.False(Assert.Single(blocked.GetNativePlayerActionChoices("user", false, EngineGuardianAbilities.SightUnseeingCommand)).Available);
        Assert.Throws<InvalidOperationException>(() => blocked.QueueNativePlayerCommand("user", "enemy", EngineGuardianAbilities.SightUnseeingCommand, 0));
        BattleSession ready = Start(blind: true);
        Assert.True(Assert.Single(ready.GetNativePlayerActionChoices("user", false, EngineGuardianAbilities.SightUnseeingCommand)).Available);
        ready.QueueNativePlayerCommand("user", "enemy", EngineGuardianAbilities.SightUnseeingCommand, 0);
        BattleSession hit = DetachedExpandedAiFixture.PrepareQueuedInvocation(DetachedExpandedAiFixture.Restore(ready.Capture())).Candidate;
        Assert.Equal(0, hit.Combatants[0].NativeStatus0 & 8);
        Assert.True(hit.Combatants[3].CurrentHp < 9000);
    }

    [Fact]
    public void TauntRedirectsOneAttackBeforeHideThenUsesTheStrongestAlly()
    {
        BattleSession ready = Start(hide: true);
        ready.QueueNativePlayerCommand("user", "enemy", EngineGuardianAbilities.TauntCommand, 0);
        BattleSession hit = DetachedExpandedAiFixture.PrepareQueuedInvocation(DetachedExpandedAiFixture.Restore(ready.Capture())).Candidate;
        Assert.Equal(9000, hit.Combatants[3].CurrentHp);
        Assert.Equal("user", hit.Capture().Taunts["enemy"]);
        BattleSession session = DetachedExpandedAiFixture.Restore(Start(hide: true).Capture() with { Taunts = hit.Capture().Taunts });
        Assert.Equal("user", Target(session));
        Assert.Empty(session.Capture().Taunts);
        Assert.Equal("other", Target(session));
        session.Combatants[1].NativeStatus0 = 0;
        Assert.Equal("target", Target(session));
    }

    private static string Target(BattleSession battle)
    {
        BattleNativeAction strike = Attack with { Command = 8 };
        BattleTargetRequest request = new(new BattleTargetSelection.Explicit([new BattlePartyActorReference("target")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);
        BattleActionPresentation command = new("enemy", "target", BattleActionPhase.Windup, request) { NativeQueuedCommand = 8, NativeAction = strike };
        var hits = ((BattleCombatant[] Targets, BattleModelOwner? Source)[])DetachedExpandedAiFixture.InvokeBattle(battle, "PlanNativeHits", battle.Combatants[3], command, strike, null)!;
        return Assert.Single(Assert.Single(hits).Targets).Id;
    }
}
