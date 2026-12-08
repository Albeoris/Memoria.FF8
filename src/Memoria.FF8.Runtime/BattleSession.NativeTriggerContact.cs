namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private (BattleNativeAction Action, short Timing) PrepareNativeTriggerHit(BattleCombatant actor, BattleCombatant recipient, byte headerCommand, NativeBattleTriggerReceipt receipt, bool repeatedWeaponAttack = false)
    {
        bool ordinary = receipt.TotalContacts == 1 || repeatedWeaponAttack;
        byte command = ordinary ? headerCommand switch { 12 => (byte)248, 28 => (byte)243, _ => (byte)253 } : (byte)251;
        bool last = receipt.ContactIndex == receipt.TotalContacts;
        //48F480 reads E03 only when the supplied contact index equals the total.
        bool finisher = last && (nativeActionScratch.FinisherPendingE03 ?? throw new NotSupportedException("Native48F480 requires the retained E03 finisher byte."));
        bool deferred = !last || finisher;
        byte sequence = repeatedWeaponAttack ? (byte)4 : deferred ? (byte)255 : command == 251 ? (NativeSavedStatusBits(recipient) & 1) != 0 ? (byte)4 : (byte)255 : (byte)4;
        BattleNativeAction weapon = actor.NativeAttack ?? throw new NotSupportedException("Native485160 requires the retained actor's weapon/junction metadata.");
        byte power = ordinary ? weapon.Power : actor.NativeLimit?.RenzokukenPower ?? actor.NativePlayerStatRules?.CharacterRecord[33] ?? throw new NotSupportedException("Native251 requires its character kernel power byte33.");
        power = definition.NativeWeaponDamage?.TriggerPower?.FirstOrDefault(rule => rule.Matches(actor, command, power))?.ResultPower ?? power;
        NativeGunbladeSharedPhysical? shared = definition.NativeDamageStages?.GunbladeSharedPhysical;
        if (shared is not null)
        {
            command = NativeGunbladeSharedPhysical.FormulaCommand(command);
        }
        nativeActionScratch = nativeActionScratch with { Command = command, DeferredEffectsE00 = deferred, FinisherPendingE03 = last && finisher ? false : nativeActionScratch.FinisherPendingE03 };
        BattleNativeAction native = weapon with { Command = command, AttackType = 10, Power = power, HitCount = 1, Critical = shared is null ? (byte)0 : weapon.Critical, DamagePresentation = sequence };
        if (!ordinary)
        {
            native = native with { ActionId = nativeActionScratch.Action ?? throw new NotSupportedException("Native251 requires the retained AF4 action WORD."), AttackFlags = 0, Element = 0, ElementPercent = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = shared is null ? (byte)255 : weapon.Hit };
        }
        short timing = ordinary && (NativeSavedStatusBits(actor) & 8) != 0 ? (short)1 : receipt.Timing;
        return (native, timing);
    }
}
