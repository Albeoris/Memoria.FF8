using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;

namespace Memoria.FF8;

internal readonly record struct CrossoverSpellEffect(BattleActionEffect Kind, ushort Elements, uint Statuses);

internal sealed record CrossoverGuestSpell(string Name, int Cost, int Power, CrossoverSpellEffect Effect)
{
    internal static CrossoverSpellEffect? FromFf7(Ff7BattleAttack attack)
    {
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(attack);
        if (action.TargetsMagicPoints || action.UsePhysicalStats || attack.AdditionalEffect != byte.MaxValue)
        {
            return null;
        }
        uint statuses = Ff7NativeBattleStatuses.ReadRecordMask(attack);
        if (Ff7NativeBattleActionResolver.IsRevival(attack))
        {
            return new(BattleActionEffect.Revive, 0, 0);
        }
        if (statuses != 0 && Ff7NativeBattleStatuses.ReadRecordMode(attack) == 1)
        {
            return new(BattleActionEffect.RemoveStatus, 0, statuses);
        }
        if (action.Healing)
        {
            return new(BattleActionEffect.Heal, 0, 0);
        }
        if (attack.Power == 0 && statuses == 0)
        {
            return null;
        }
        return new(attack.Power == 0 ? BattleActionEffect.Status : BattleActionEffect.Damage, action.NativeElements, statuses);
    }

    internal static CrossoverSpellEffect? FromFf8(BattleActionDefinition ability)
    {
        if (ability is not { Ability: BattleAbility.Magic, NativeAction: { } action, Available: true })
        {
            return null;
        }
        if (ability.Effect is BattleActionEffect.Heal or BattleActionEffect.Revive)
        {
            return new(ability.Effect, 0, 0);
        }
        if (ability.Effect is not (BattleActionEffect.Damage or BattleActionEffect.Status or BattleActionEffect.RemoveStatus) ||
            (action.Statuses0 & ~Ff7GuestBattleStatuses.SupportedOrigin) != 0 || (action.Statuses1 & ~Ff7GuestBattleStatuses.SupportedOriginBattle) != 0)
        {
            return null;
        }
        return new(ability.Effect, Ff7GuestBattleElements.ToHost(action.Element), Ff7GuestBattleStatuses.ToHostStatuses(action.Statuses0, action.Statuses1));
    }

    internal static CrossoverSpellEffect? FromFf9(BattleAttack attack, uint statuses)
    {
        // Program selects the operation in the source interpreter, independent of the ability and visual identities.
        BattleActionEffect effect = attack.Program switch
        {
            9 => BattleActionEffect.Damage,
            10 => BattleActionEffect.Heal,
            11 or 14 or 108 or 109 => BattleActionEffect.Status,
            12 => BattleActionEffect.RemoveStatus,
            13 => BattleActionEffect.Revive,
            _ => BattleActionEffect.Native
        };
        if (effect == BattleActionEffect.Native)
        {
            return null;
        }
        if (effect is BattleActionEffect.Heal or BattleActionEffect.Revive)
        {
            return new(effect, 0, 0);
        }
        ushort elements = CrossoverFf9Affinity.SevenElements(attack.Element);
        uint mask = CrossoverFf9Affinity.SevenStatuses(statuses);
        if (CrossoverFf9Affinity.NineElements(elements) != attack.Element || CrossoverFf9Affinity.NineStatuses(mask) != statuses)
        {
            return null;
        }
        return new(effect, elements, mask);
    }

    internal static IEnumerable<(CrossoverGuestSpell Source, T Host)> Match<T>(IEnumerable<CrossoverGuestSpell> learned, IEnumerable<T> catalog, Func<T, CrossoverSpellEffect?> effect, Func<T, int> power)
    {
        var available = catalog.ToLookup(effect);
        foreach (var group in learned.GroupBy(spell => spell.Effect))
        {
            T[] host = available[group.Key].OrderBy(power).ToArray();
            if (host.Length == 0)
            {
                continue;
            }
            CrossoverGuestSpell[] spells = group.OrderBy(spell => spell.Power).ThenBy(spell => spell.Cost).ToArray();
            int rank = 0;
            foreach (CrossoverGuestSpell spell in spells)
            {
                if (rank == host.Length)
                {
                    break;
                }
                yield return (spell, host[rank++]);
            }
        }
    }
}
