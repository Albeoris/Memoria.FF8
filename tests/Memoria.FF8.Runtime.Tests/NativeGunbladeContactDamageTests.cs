using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeGunbladeContactDamageTests
{
    [Theory]
    [InlineData((byte)251, (short)1, false, (byte)4)]
    [InlineData((byte)251, (short)25, false, (byte)4)]
    [InlineData((byte)251, (short)1, true, (byte)4)]
    [InlineData((byte)251, (short)25, true, (byte)4)]
    [InlineData((byte)251, (short)25, true, (byte)255)]
    [InlineData((byte)253, (short)1, false, (byte)4)]
    [InlineData((byte)253, (short)25, false, (byte)4)]
    [InlineData((byte)243, (short)25, true, (byte)4)]
    [InlineData((byte)248, (short)25, true, (byte)4)]
    public void TriggerContactRetainsFormulaRoundingBerserkAndPresentation(byte command, short timing, bool berserk, byte sequence)
    {
        BattleSession session = Create(berserk, false);
        NativeBattleRandomState expectedRandom = session.Capture().Random!.Draw(out byte roll);
        int expected = NativeGunbladeAttack.Damage(20, 5, 20, roll, timing);
        if (berserk)
        {
            expected = expected * 3 >> 1;
        }
        if (command == 243)
        {
            expected *= 3;
        }
        NativeBattleContactPacket packet = Resolve(session, command, timing, sequence);
        Assert.Equal(expected, packet.Primary.Amount6);
        Assert.Equal(expected, Assert.Single(session.Events, item => item.Kind == "Damage").Amount);
        Assert.Equal(timing >= 20 ? (byte)2 : (byte)0, packet.Primary.HitFlags);
        Assert.Equal(sequence == 255 ? (byte)0 : timing >= 20 ? (byte)6 : sequence, packet.Primary.Sequence);
        Assert.Equal(JsonSerializer.Serialize(expectedRandom), JsonSerializer.Serialize(session.Capture().Random));
    }

    [Theory]
    [InlineData((byte)251)]
    [InlineData((byte)253)]
    public void SuccessfulTriggerFlagPrecedesPhysicalImmunityWithoutDrawingDamageRandom(byte command)
    {
        BattleSession session = Create(false, true);
        string random = JsonSerializer.Serialize(session.Capture().Random);
        NativeBattleContactPacket packet = Resolve(session, command, 25, 4);
        Assert.Equal((ushort)0, packet.Primary.Amount6);
        Assert.Equal((byte)2, packet.Primary.HitFlags);
        Assert.Equal((byte)6, packet.Primary.Sequence);
        Assert.Equal(random, JsonSerializer.Serialize(session.Capture().Random));
    }

    private static BattleSession Create(bool berserk, bool immune, int? defenseBase = null, bool accuracyGate = false, int evasion = 0, NativeBattleCommandVariant[]? variants = null, int? varianceRadius = null)
    {
        return new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandVariants = variants,
            NativeDamageStages = new(null, null, null, null) { PhysicalDefenseBase = defenseBase, DamageVarianceRadius = varianceRadius, GunbladeChecksAccuracy = accuracyGate, MaximumHitChecksAccuracy = accuracyGate },
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 0, WeaponId = 0, Attack = 20, NativeStatus0 = berserk ? (ushort)0x20 : (ushort)0 },
                new() { Id = "enemy", Name = "Enemy", MaximumHp = 1000, CurrentHp = 1000, Defense = 5, Evasion = evasion, NativeStatus0 = immune ? (ushort)4 : (ushort)0 }
            ]
        }, BattleAtbMode.Normal);
    }

    [Theory]
    [InlineData(null, 33, 240)]
    [InlineData(10, 21, 246)]
    [InlineData(0, 1, 256)]
    public void GunbladeUsesSelectedPhysicalDefenseInItsOwnIntegerFormula(int? radius, int modulus, int minimum)
    {
        BattleSession session = Create(false, false, 285, varianceRadius: radius);
        NativeBattleRandomState next = session.Capture().Random!.Draw(out byte roll);
        int accumulator = 4 * 20 * ((285 - 5) * (20 + 20 * 20 / 16) / 256) / 128;
        int expected = (roll % modulus + minimum) * 3 * accumulator / 256;
        NativeBattleContactPacket packet = Resolve(session, 251, 25, 4);
        Assert.Equal(expected, packet.Primary.PresentedAmount);
        Assert.Equal(next.Indexes.ToArray(), session.Capture().Random!.Indexes.ToArray());
    }

    [Fact]
    public void GunbladeAccuracyMissConsumesOneHitRollAndSkipsDamageAndCritical()
    {
        BattleSession session = Create(false, false, accuracyGate: true, evasion: 255);
        NativeBattleRandomState afterHit = session.Capture().Random!.Draw(out _);
        NativeBattleContactPacket contact = Resolve(session, 251, 25, 4);
        Assert.Equal(0, contact.Primary.Amount6);
        Assert.DoesNotContain(session.Events, entry => entry.Kind == "Damage");
        Assert.Equal(JsonSerializer.Serialize(afterHit), JsonSerializer.Serialize(session.Capture().Random));
    }

    [Theory]
    [InlineData(0U, false)]
    [InlineData(1U, true)]
    [InlineData(8U, true)]
    public void SelectedMaximumHitGatePreservesGuaranteedStatusHits(uint targetStatus, bool expected)
    {
        Assert.True(NativeBattleDamage.GuaranteesPhysicalHit(255, targetStatus, false));
        Assert.Equal(expected, NativeBattleDamage.GuaranteesPhysicalHit(255, targetStatus, true));
        Assert.Equal(expected, NativeBattleDamage.PhysicalHits(255, 0, 255, 0, 0, targetStatus, 255, true));
    }

    [Fact]
    public void WeaponVariantComposesWithGunbladeDamageAndAdjustsHitBeforeTheRoll()
    {
        NativeBattleCommandVariant rule = new(38, 255, NativeBattleCommandVariantKind.WeaponAttack) { Sequence = 13, DamagePercent = 200, HitAdjustment = -30 };
        BattleSession ordinary = Create(false, false);
        BattleSession boosted = Create(false, false, variants: [rule]);
        NativeBattleContactPacket ordinaryHit = Resolve(ordinary, 253, 25, 4);
        NativeBattleContactPacket boostedHit = Resolve(boosted, 253, 25, 4, queuedCommand: 38, actionId: 255);
        Assert.Equal(ordinaryHit.Primary.PresentedAmount * 2, boostedHit.Primary.PresentedAmount);
        Assert.Equal(JsonSerializer.Serialize(ordinary.Capture().Random), JsonSerializer.Serialize(boosted.Capture().Random));

        BattleSession checkedHit = Create(false, false, accuracyGate: true, evasion: 230, variants: [rule]);
        NativeBattleRandomState afterHit = checkedHit.Capture().Random!.Draw(out _);
        NativeBattleContactPacket missed = Resolve(checkedHit, 253, 25, 4, queuedCommand: 38, actionId: 255);
        Assert.Equal(0, missed.Primary.Amount6);
        Assert.DoesNotContain(checkedHit.Events, item => item.Kind == "Damage");
        Assert.Equal(JsonSerializer.Serialize(afterHit), JsonSerializer.Serialize(checkedHit.Capture().Random));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void BeginNativeReactionBatch(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleContactPacket ResolveInstalledNativeHitWithContact(BattleSession session, BattleCombatant actor, BattleCombatant target, BattleActionPresentation presentation, BattleActionDefinition action, BattleNativeAction native, BattleModelOwner? cover, bool preliminary, int? hpCostAmount);

    private static NativeBattleContactPacket Resolve(BattleSession session, byte command, short timing, byte sequence, byte? queuedCommand = null, ushort actionId = 0)
    {
        BattleCombatant actor = session.Combatants.Single(item => item.Id == "party");
        BattleCombatant target = session.Combatants.Single(item => item.Id == "enemy");
        BattleNativeAction native = new(command, actionId, -1, -1) { MagicId = 0, AttackType = 10, Power = 20, HitCount = 1, AttackFlags = 0, TargetFlags = 0, PowerModifier = 0, LevelModifier = 0, DamagePresentation = sequence, Element = 0, ElementPercent = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, RawRecord = [], SupplementalRecord = [] };
        BattleActionPresentation presentation = new(actor.Id, target.Id, BattleActionPhase.Windup, new BattleTargetRequest(new BattleTargetSelection.Explicit([target.IsPlayer ? new BattlePartyActorReference(target.Id) : new BattleEnemyActorReference(target.Id)]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None), BattleAbility.Attack, 0) { NativeAction = native, NativeQueuedCommand = queuedCommand ?? command, GunbladeTriggerTiming = timing };
        BattleActionDefinition action = new(BattleAbility.Attack, 0, "Trigger contact", BattleActionEffect.Native, 20, false) { NativeAction = native };
        BeginNativeReactionBatch(session);
        return ResolveInstalledNativeHitWithContact(session, actor, target, presentation, action, native, null, false, null);
    }
}
