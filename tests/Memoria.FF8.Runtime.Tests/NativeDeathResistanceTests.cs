using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeDeathResistanceTests
{
    [Theory]
    [InlineData(13, 14, 199, 1, true, true)]
    [InlineData(14, 14, 199, 1, false, false)]
    [InlineData(14, 14, 255, 1, true, false)]
    [InlineData(14, 14, 199, 2, true, true)]
    [InlineData(13, 13, 199, 1, false, false)]
    public void Assigned_guardian_changes_only_the_incoming_death_gate_before_random(int assigned, int configured, byte chance, ushort mask, bool applied, bool drew)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[1] = vitals.Records[1] with { Junction = vitals.Records[1].Junction with { GuardianForces = (ushort)(1 << assigned) } };
        byte[] resistance = Enumerable.Repeat((byte)100, 40).ToArray();
        resistance[0] = 151;
        BattleSession battle = new(new BattleDefinition
        {
            Tuning = new() { DeathResistanceGuardianForce = configured, DeathResistanceBonus = 50 },
            MagicVitals = vitals,
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, Magic = 255, MagicRecordId = 0 },
                new() { Id = "target", Name = "Recipient", IsPlayer = true, ModelId = 1, Spirit = 1, MagicRecordId = 1, NativeStatusResistances = resistance },
                new() { Id = "opponent", Name = "Opponent" }
            ]
        }, BattleAtbMode.TurnBased);
        BattleNativeAction action = new(2, 1, 1, 1)
        {
            MagicId = 1, AttackType = 8, Power = 0, HitCount = 1, TargetFlags = 0x15, AttackFlags = 0, DamagePresentation = 0, Element = 0,
            ElementPercent = 0, StatusAttack = chance, Statuses0 = mask, Statuses1 = 0, Hit = 255, Critical = 0, PowerModifier = 0, LevelModifier = 0, RawRecord = [], SupplementalRecord = []
        };
        NativeBattleRandomState before = battle.Capture().Random!;
        BattleCombatant target = battle.Combatants[1];
        ApplyNativeActionStatuses(battle, battle.Combatants[0], target, action, false);
        Assert.Equal(applied, (target.NativeStatus0 & mask) != 0);
        Assert.Equal(JsonSerializer.Serialize(drew ? before.Draw(out _) : before), JsonSerializer.Serialize(battle.Capture().Random));
        Assert.Equal(151, target.NativeStatusResistances[0]);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyNativeActionStatuses(BattleSession battle, BattleCombatant actor, BattleCombatant recipient, BattleNativeAction action, bool cure);
}
