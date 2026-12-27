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

    internal static bool CanRecover(PartyMember member) => member.Hp > 0 && (member.Status & 0x41) == 0;
    internal static bool CanRevive(PartyMember member) => member.Hp == 0 && (member.Status & 0x41) == 0;

    public static bool CanTarget(PartyCatalog catalog, BattleAttack spell, PartyMember target)
    {
        return spell.Program switch
        {
            10 => CanRecover(target) && target.Hp < target.MaxHp,
            12 => (target.Status & (int)catalog.AddedStatuses[spell.AddedStatus]) != 0,
            13 => CanRevive(target),
            _ => false
        };
    }

    internal static bool Cast(PartyCatalog catalog, GameProgress progress, PartyMember caster, BattleAttack spell, PartyMember[] members, int targetIndex, bool all, bool highCost)
    {
        if (!CanCast(caster, spell, highCost) || all && !CanSplit(spell))
        {
            return false;
        }
        bool concentrate = caster.HasSupport(SupportAbility.Concentrate);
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
                    int multiplier = RecoveryMagic.Roll(caster.Magic, caster.Level, progress.Random);
                    int heal = RecoveryMagic.Heal(spell.Power, multiplier, concentrate, all);
                    progress.Party.SetFieldVitals(target.Slot, hp: target.Hp + heal);
                    break;
                case 12:
                    progress.Party.SetFieldVitals(target.Slot, clearStatus: (int)catalog.AddedStatuses[spell.AddedStatus]);
                    break;
                case 13:
                    progress.Party.SetFieldVitals(target.Slot, hp: RecoveryMagic.Revive(target.MaxHp, target.Spirit, spell.Power, concentrate));
                    break;
                default:
                    throw new NotSupportedException($"Unsupported field spell program {spell.Program}.");
            }
            applied = true;
        }

        if (applied)
        {
            progress.Party.SetFieldVitals(caster.Slot, mp: caster.Mp - Cost(spell, highCost));
        }
        return applied;
    }
}
