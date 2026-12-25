using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static partial class StrategicAutoPlayParty
{
    private sealed record TwoSummonerLoadout(NativeCharacterVitals Party, int[] FirstCommands, int[] SecondCommands);
    private sealed record OffensiveSummon(int Id, int Owner, int Element, int NeutralDamage);

    private static TwoSummonerLoadout? PlanTwoSummonerLoadout(NativeCharacterVitals party, byte[] activeRows, int magic, int draw, int summon, int item,
        Func<IReadOnlyList<BattleActionDefinition>> readActions, Func<int, bool> canEquip, int? damageVarianceRadius)
    {
        if (magic == 0 || draw == 0 || summon == 0 || item == 0 ||
            activeRows.Any(row => !canEquip(row) || !party.Records[row].HitPoints.IsPositive || (party.Records[row].Status & 5) != 0))
        {
            return null;
        }
        int first = activeRows[0];
        int second = activeRows[1];
        IReadOnlySet<int> firstLearned = party.JunctionLearnedAbilities(first);
        IReadOnlySet<int> secondLearned = party.JunctionLearnedAbilities(second);
        if (!firstLearned.Contains(magic) || !secondLearned.Contains(magic) || !firstLearned.Contains(summon) || !secondLearned.Contains(summon) ||
            !activeRows.Any(row => party.GetMagicCount(row, ScanSpell) > 0))
        {
            return null;
        }
        int[] firstCurrent = ReadEquippedCommands(party, first);
        int[] secondCurrent = ReadEquippedCommands(party, second);
        bool firstDraw = firstLearned.Contains(draw) && secondLearned.Contains(item);
        bool secondDraw = secondLearned.Contains(draw) && firstLearned.Contains(item);
        if (!firstDraw && !secondDraw)
        {
            return null;
        }

        OffensiveSummon[] candidates = readActions().Where(action => action is { Ability: BattleAbility.GuardianForce, Effect: BattleActionEffect.Damage, Allies: false, NativeAction.AttackType: 11 or 15, Power: > 0 })
            .Select(action => BattlePartyProjection.ProjectGuardianForceAction(party, action))
            .Where(action => action.Available)
            .Select(action => new OffensiveSummon(action.Id, Array.FindIndex(party.Records, record => (record.Junction.GuardianForces & (1 << action.Id)) != 0), action.Element,
                NativeBattleDamage.GuardianForce(0, action.Power, action.Level, action.LevelPowerCoefficient, action.ConstantPower, action.DamagePercent, 128, varianceRadius: damageVarianceRadius)))
            .ToArray();
        bool CanAssign(OffensiveSummon candidate, int target) => party.CanAssignGuardian(target, candidate.Id) && (candidate.Owner == target ||
            (candidate.Owner < 0 || !activeRows.Contains((byte)candidate.Owner) && canEquip(candidate.Owner)));
        var assignment = (from left in candidates
                          where CanAssign(left, first)
                          from right in candidates
                          where left.Id != right.Id && CanAssign(right, second)
                          // Keep both active characters' existing junctions. At most one additional GF is needed from the bench.
                          where left.Owner == first || right.Owner == second
                          orderby left.Element != right.Element descending, left.NeutralDamage + right.NeutralDamage descending,
                              left.Owner == first && right.Owner == second descending, left.Id, right.Id
                          select (Left: left, Right: right)).FirstOrDefault();
        if (assignment.Left is null || assignment.Right is null)
        {
            return null;
        }
        party = AssignSummon(party, assignment.Left, first);
        party = AssignSummon(party, assignment.Right, second);
        int firstDrawKeeps = firstCurrent.Count(command => command == draw) + secondCurrent.Count(command => command == item);
        int secondDrawKeeps = secondCurrent.Count(command => command == draw) + firstCurrent.Count(command => command == item);
        bool drawOnFirst = firstDraw && (!secondDraw || firstDrawKeeps >= secondDrawKeeps);
        return new(party,
            KeepCommandSlots(firstCurrent, [magic, summon, drawOnFirst ? draw : item]),
            KeepCommandSlots(secondCurrent, [magic, summon, drawOnFirst ? item : draw]));
    }

    private static NativeCharacterVitals AssignSummon(NativeCharacterVitals party, OffensiveSummon candidate, int row)
    {
        if (candidate.Owner == row)
        {
            return party;
        }
        return candidate.Owner < 0 ? party.ToggleGuardianForceJunction(row, candidate.Id) : party.ReassignGuardianForceJunction(row, candidate.Id, candidate.Owner);
    }

    private static int[] ReadEquippedCommands(NativeCharacterVitals party, int row)
    {
        uint commands = party.Records[row].Junction.Commands;
        return [(byte)commands, (byte)(commands >> 8), (byte)(commands >> 16)];
    }

    private static int[] KeepCommandSlots(int[] current, int[] wanted)
    {
        Queue<int> replacement = new(wanted.Except(current));
        return current.Select(command => wanted.Contains(command) ? command : replacement.Dequeue()).ToArray();
    }
}
