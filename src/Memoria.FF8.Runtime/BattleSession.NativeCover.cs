namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private readonly Dictionary<string, string> taunts = new(StringComparer.Ordinal);

    private void RestoreTaunts(Dictionary<string, string> saved)
    {
        taunts.Clear();
        foreach ((string enemy, string protector) in saved)
        {
            if (!enemies.Any(actor => actor.Id == enemy) || !allies.Any(actor => actor.Id == protector))
            {
                throw new InvalidDataException("A taunt must connect an enemy to a party member.");
            }
            taunts.Add(enemy, protector);
        }
    }

    private BattleCombatant? TakeTaunt(BattleCombatant actor, BattleActionPresentation command, BattleNativeAction native, BattleCombatant[] targets)
    {
        if (actor.IsPlayer || targets is not [{ IsPlayer: true }] || command.TargetRequest.Selection is BattleTargetSelection.SideGroup ||
            native.AttackType is 3 or 4 or 5 or 6 or 21 or 24 or 25 or 32 || !taunts.Remove(actor.Id, out string? id))
        {
            return null;
        }
        return allies.FirstOrDefault(candidate => candidate.Id == id && CanIntercept(candidate));
    }

    private (BattleCombatant[] Targets, BattleModelOwner? Source) ResolveNativeCover(BattleCombatant actor, BattleActionPresentation command, BattleNativeAction native, BattleCombatant[] targets)
    {
        // The cover check uses the hit count from the action record.
        if (native.HitCount != 1 || actor.IsPlayer || (command.NativeQueuedCommand ?? native.Command) != 8 ||
            command.TargetRequest.Selection is BattleTargetSelection.SideGroup || (native.AttackFlags & 3) != 0 || targets.Length == 0)
        {
            return (targets, null);
        }
        BattleCombatant original = targets[0];
        BattleCoverRule? rule = definition.FormulaRules?.Cover;
        if (!original.IsPlayer || rule is null && (NativeSavedStatusBits(original) & 0x100) == 0)
        {
            return (targets, null);
        }

        if (targets.Length == 1 && original.Hide && (NativeSavedStatusBits(original) & 0x100) != 0)
        {
            BattleCombatant? strongest = allies.Where(candidate => candidate != original && CanIntercept(candidate)).MaxBy(candidate => candidate.CurrentHp);
            if (strongest is not null && (rule is null || RollBasisPoints(rule.Chance(FormulaStatistics(strongest), FormulaStatistics(original)))))
            {
                return ([strongest], CreatePresentationModelOwner(original));
            }
        }

        BattleCombatant? cover;
        if (rule is not null)
        {
            cover = RollCover(original, rule);
        }
        else if (original.NativeActorIndex == 1)
        {
            BattleCombatant? left = FindActiveNativeActor(0);
            BattleCombatant? right = FindActiveNativeActor(2);
            bool leftEligible = left is not null && CanCover(left);
            bool rightEligible = right is not null && CanCover(right);
            cover = leftEligible ? left : rightEligible ? right : null;
            if (leftEligible && rightEligible && NextRandomByte() <= 127)
            {
                cover = right;
            }
        }
        else if (original.NativeActorIndex is 0 or 2)
        {
            // A present, ineligible middle actor blocks the original opposite-slot fallback.
            BattleCombatant? adjacent = FindActiveNativeActor(1) ?? FindActiveNativeActor(2 - original.NativeActorIndex.Value);
            cover = adjacent is not null && CanCover(adjacent) ? adjacent : null;
        }
        else
        {
            cover = null;
        }

        // Extra rows have no original slot precedence. Preserve original selection when it succeeds,
        // then consider the eligible additional rows in battle order. An additional target can use any row.
        if (rule is null)
        {
            cover ??= allies.FirstOrDefault(candidate => candidate != original && candidate.IsActive && candidate.Slot is not null &&
                (original.NativeActorIndex is null || candidate.NativeActorIndex is null) && CanCover(candidate));
        }
        return cover is null ? (targets, null) : ([cover], CreatePresentationModelOwner(original));
    }

    private BattleCombatant? RollCover(BattleCombatant original, BattleCoverRule rule)
    {
        FormulaStats ally = FormulaStatistics(original);
        BattleCombatant? middle = FindActiveNativeActor(1);
        List<(BattleCombatant Actor, int Chance)> candidates = [];
        foreach (BattleCombatant candidate in allies)
        {
            if (candidate == original || !candidate.IsActive || candidate.Slot is null || !CanCover(candidate))
            {
                continue;
            }
            if (original.NativeActorIndex is 0 or 2 && candidate.NativeActorIndex is 0 or 2 && middle is not null)
            {
                continue;
            }
            int chance = rule.Chance(FormulaStatistics(candidate), ally);
            if (chance > 0)
            {
                candidates.Add((candidate, chance));
            }
        }
        candidates.Sort((left, right) => right.Chance.CompareTo(left.Chance));
        if (candidates.Count >= 2 && candidates[0].Chance == candidates[1].Chance && NextRandomByte() <= 127)
        {
            (candidates[0], candidates[1]) = (candidates[1], candidates[0]);
        }
        foreach ((BattleCombatant actor, int chance) in candidates)
        {
            if (RollBasisPoints(chance))
            {
                return actor;
            }
        }
        return null;
    }

    private static bool CanCover(BattleCombatant actor)
    {
        uint flags = actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0;
        return (flags & 0x10) != 0 && CanIntercept(actor);
    }

    private static bool CanIntercept(BattleCombatant actor)
    {
        return actor.IsActive && actor.IsAlive && actor.Slot is not null && (NativeSavedStatusBits(actor) & 5) == 0 && !actor.IsBerserk && (NativeBattleStatusBits(actor) & 0x2004009) == 0;
    }
}
