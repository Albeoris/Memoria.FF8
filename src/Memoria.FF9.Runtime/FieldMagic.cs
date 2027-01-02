using Memoria.Battle;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public static class FieldMagic
{
    public static bool CanSplit(BattleAttack spell) => spell.Cursor is >= 3 and <= 5;

    public static int Cost(BattleAttack spell, bool highCost) => RecoveryMagic.Cost(spell, highCost);

    public static bool CanCast(PartyMember caster, BattleAttack spell, bool highCost)
    {
        return caster.Hp > 0 && (caster.Status & 9) == 0 && (spell.Type & 1) != 0 && caster.Mp >= Cost(spell, highCost);
    }

    public static RecoveryTarget ReadTarget(PartyMember member)
    {
        return new(member.Hp, member.MaxHp, member.Mp, member.MaxMp, member.Spirit, Conditions: Ff9BattleProfile.Conditions.Read((uint)member.Status & byte.MaxValue));
    }

    private static bool CanRestoreVitals(BattleAttack spell, RecoveryTarget target)
    {
        return spell.Program switch
        {
            10 => target.MissingHp,
            13 => target.CanRevive,
            _ => false
        };
    }

    public static bool CanTarget(PartyCatalog catalog, BattleAttack spell, PartyMember target)
    {
        return CanRecover(catalog, spell, ReadTarget(target));
    }

    private static int RecoveredHp(GameplayRandom random, PartyMember caster, BattleAttack spell, RecoveryTarget target, bool all)
    {
        bool concentrate = caster.HasSupport(SupportAbility.Concentrate);
        if (spell.Program == 13)
        {
            return Math.Min(target.MaxHp, RecoveryMagic.Revive(target.MaxHp, target.Spirit, spell.Power, concentrate));
        }
        int multiplier = RecoveryMagic.Roll(caster.Magic, caster.Level, random);
        return Math.Min(target.MaxHp, target.Hp + RecoveryMagic.Heal(spell.Power, multiplier, concentrate, all));
    }

    private static CombatCondition Cures(PartyCatalog catalog, BattleAttack spell)
    {
        return spell.Program == 12 ? Ff9BattleProfile.Conditions.Read((uint)catalog.AddedStatuses[spell.AddedStatus]) : CombatCondition.None;
    }

    public static bool CanRecover(PartyCatalog catalog, BattleAttack spell, RecoveryTarget target)
    {
        return target.Available && (CanRestoreVitals(spell, target) || (Cures(catalog, spell) & target.Conditions) != 0);
    }

    internal static bool Recover(PartyCatalog catalog, GameProgress progress, PartyMember caster, BattleAttack spell, IReadOnlyList<FieldRecovery> transfers, bool highCost, bool assisted)
    {
        bool all = transfers.Count > 1;
        if (!CanCast(caster, spell, highCost) || !FieldRecovery.IsFreshGroup(transfers) || all && (!CanSplit(spell) || transfers.Count > progress.Party.Slots.Length))
        {
            return false;
        }
        GameplayRandom random = new() { State = progress.Random.State };
        bool applied = false;
        CombatCondition clear = Cures(catalog, spell);
        foreach (FieldRecovery transfer in transfers)
        {
            RecoveryTarget target = transfer.Target;
            if (CanRecover(catalog, spell, target))
            {
                int hp = clear != CombatCondition.None ? target.Hp : RecoveredHp(random, caster, spell, target, all);
                applied |= transfer.Stage(hp, clear: clear);
            }
        }
        if (!applied)
        {
            return false;
        }
        progress.Random.State = random.State;
        if (!assisted)
        {
            progress.Party.SetFieldVitals(caster.Slot, mp: caster.Mp - Cost(spell, highCost));
        }
        return true;
    }

    internal static bool Cast(PartyCatalog catalog, GameProgress progress, PartyMember caster, BattleAttack spell, PartyMember[] members, int targetIndex, bool all, bool highCost, bool assisted)
    {
        if (!CanCast(caster, spell, highCost) || all && !CanSplit(spell))
        {
            return false;
        }
        bool applied = false;
        for (int i = 0; i < members.Length; i++)
        {
            PartyMember target = members[i];
            if (!all && i != targetIndex || !CanTarget(catalog, spell, target))
            {
                continue;
            }

            switch (spell.Program)
            {
                case 10:
                case 13:
                    progress.Party.SetFieldVitals(target.Slot, hp: RecoveredHp(progress.Random, caster, spell, ReadTarget(target), all));
                    break;
                case 12:
                    progress.Party.SetFieldVitals(target.Slot, clearStatus: (int)catalog.AddedStatuses[spell.AddedStatus]);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported field spell program {spell.Program}.");
            }
            applied = true;
        }

        if (applied && !assisted)
        {
            progress.Party.SetFieldVitals(caster.Slot, mp: caster.Mp - Cost(spell, highCost));
        }
        return applied;
    }
}
