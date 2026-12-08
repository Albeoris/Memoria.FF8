using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private static BattleNativeAction NativePostActionEffect(ushort id)
    {
        return new(0, id, -1, -1) { Name = id switch { 2 => "Poison", 4 => "Regen", 6 => "Darkside cost", 10 => "Devour", _ => throw new ArgumentOutOfRangeException(nameof(id)) }, MagicId = 0, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 3, DamagePresentation = id == 2 ? (byte)5 : (byte)0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = ImmutableArray<byte>.Empty, SupplementalRecord = ImmutableArray<byte>.Empty };
    }

    private bool ResolveNativePostActionHit(BattleCombatant actor, BattleCombatant recipient, BattleNativeAction native, int? hpCostAmount)
    {
        if (native.Command == 0 && native.ActionId == 10)
        {
            if (actor != recipient || WeaponSetupMemory is not { DevourPublication: 1, DevourEffect: byte effect } || effect >= definition.NativeDevourEffects.Length)
            {
                throw new InvalidDataException("A Devour follow-up requires the eater and the effect from its accepted invocation.");
            }
            ApplyNativeDevourEffect(actor, native, definition.NativeDevourEffects[effect]);
            RecordWeaponSetupMemory(WeaponSetupMemory with { DevourPublication = 0 });
            return true;
        }
        if (native.Command != 0 || native.ActionId is not (2 or 4 or 6))
        {
            return false;
        }
        if (native.ActionId == 4)
        {
            int amount = definition.StatusTimingPolicy?.RegenAmount?.Calculate(recipient) ?? recipient.MaximumHp / 20;
            bool zombie = (NativeSavedStatusBits(recipient) & 0x40) != 0;
            if (!zombie)
            {
                MarkNativeContactFlags(0, 1);
            }
            SetNativeContactDamage(zombie ? amount : -amount);
            FinalizeNativeContactPresentation();
            if (zombie)
            {
                ApplyDamage(actor, recipient, amount, native.Name!, counterEligible: false, bypassDamageLimit: true);
            }
            else
            {
                ApplyHealing(recipient, amount, native.Name!);
            }
            return true;
        }
        int damage = native.ActionId == 2 ? (NextRandomByte() % 5 + 5) * recipient.MaximumHp / 100 : hpCostAmount ?? recipient.MaximumHp / 10;
        if (native.ActionId == 2)
        {
            if (definition.Tuning.UsePoisonElementalAffinity)
            {
                damage = NativeBattleDamage.Element(damage, 1 << 4, EffectiveNativeElementDefense(recipient, 4), physical: false, elementPercent: 0);
            }
            damage = definition.StatusTimingPolicy?.PoisonMitigation?.Apply(recipient, damage) ?? damage;
            damage = Math.Clamp(damage, -definition.Tuning.MaximumDamage, definition.Tuning.MaximumDamage);
            if (damage < 0)
            {
                MarkNativeContactFlags(0, 1);
            }
        }
        SetNativeContactDamage(damage);
        FinalizeNativeContactPresentation();
        if (native.ActionId == 2 && damage < 0)
        {
            ApplyHealing(recipient, -damage, native.Name!);
        }
        else if (hpCostAmount.HasValue)
        {
            ApplyDamage(actor, recipient, damage, native.Name!, counterEligible: false, bypassDamageLimit: true, cause: EncounterHpCause.HpCost);
        }
        else
        {
            ApplyDamage(actor, recipient, damage, native.Name!, counterEligible: false, bypassDamageLimit: native.ActionId == 6);
        }
        return true;
    }
}
