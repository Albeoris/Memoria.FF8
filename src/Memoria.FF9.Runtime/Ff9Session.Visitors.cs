using Memoria.Battle;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    public void ReturnVisitor(PartyMember member, int hp, int mp, int experience, int abilityPoints, BattleCondition statuses, BattleCondition transferred, CombatGauge? gauge, bool expelled)
    {
        if ((uint)member.Slot >= Progress.Party.Members.Length || Progress.Party.Members[member.Slot] != member || Battle != null)
        {
            throw new InvalidOperationException("The returning visitor must belong to the suspended FFIX party.");
        }
        ArgumentOutOfRangeException.ThrowIfNegative(experience);
        ArgumentOutOfRangeException.ThrowIfNegative(abilityPoints);
        if ((uint)hp > member.MaxHp || (uint)mp > member.MaxMp)
        {
            throw new InvalidDataException("The visiting FFIX character's vitals exceed their equipped maximum.");
        }
        uint combined = (uint)member.Status & ~(uint)transferred | (uint)(statuses & transferred);
        member.Hp = hp;
        member.Mp = mp;
        member.Status = BattleUnit.ExitStatus(combined, expelled, member.HasSupport(SupportAbility.GuardianMog));
        if (gauge.HasValue && Trance(member) is { } rules)
        {
            member.Trance = rules.Exit(gauge.Value);
        }
        if ((experience > 0 || abilityPoints > 0) && BattleRewards.Eligible(member, expelled))
        {
            Award(member, experience, abilityPoints);
        }
    }
}
