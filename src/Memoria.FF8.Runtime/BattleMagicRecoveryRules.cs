namespace Memoria.FF8.Runtime;

public sealed record BattleMagicRecoveryCandidate<T>(int ActionId, T Target, int Position, int MissingHp, int RemovedStatuses = 0, double Revived = 0, BattleDamageForecast? Healing = null);

public static class BattleMagicRecoveryRules
{
    /// <summary>Reads the source action's eligible negative status masks before the target owner's timed protection.</summary>
    public static BattleStatusPresentation ReadNativeStatusRemoval(BattleNativeAction native, ushort saved, uint battle)
    {
        if (native.AttackType is not (3 or 4 or 21 or 25 or 32) || (native.Power > 0 || native.AttackType == 25) && (saved & 0x40) != 0)
        {
            return default;
        }
        bool bypass = (native.Statuses1 & 0x4000000) != 0;
        bool earthImmune = (native.Element & 8) != 0 && (battle & 0x2000) != 0;
        if (native.AttackType is 3 or 21 && !bypass && ((saved & 1) != 0 || (battle & 0x200000) != 0 || earthImmune))
        {
            return default;
        }
        if (native.AttackType is 4 or 25 or 32 && ((native.Hit ?? 255) <= 1 || native.StatusAttack <= 1))
        {
            return default;
        }
        return new((ushort)(saved & native.Statuses0 & 0x7F), battle & native.Statuses1 & (0x40560Du | NativeBattleParameterRules.DefenseReductionStatus));
    }

    public static BattleMagicRecoveryCandidate<T>? Choose<T>(IReadOnlyList<BattleMagicRecoveryCandidate<T>> candidates)
    {
        if (candidates.Where(candidate => candidate.Revived > 0).OrderByDescending(candidate => candidate.Revived).ThenBy(candidate => candidate.Position).ThenBy(candidate => candidate.ActionId).FirstOrDefault() is { } revival)
        {
            return revival;
        }
        if (candidates.Where(candidate => candidate.RemovedStatuses > 0).OrderByDescending(candidate => candidate.RemovedStatuses).ThenBy(candidate => candidate.Position).ThenBy(candidate => candidate.ActionId).FirstOrDefault() is { } statuses)
        {
            return statuses;
        }
        BattleMagicRecoveryCandidate<T>[] heals = candidates.Where(candidate => candidate.Healing?.ExpectedDamage > 0).ToArray();
        if (heals.Length == 0)
        {
            return null;
        }
        int injured = heals.OrderByDescending(candidate => candidate.MissingHp).ThenBy(candidate => candidate.Position).First().Position;
        return heals.Where(candidate => candidate.Position == injured && candidate.Healing!.KillProbability >= 0.8).OrderBy(candidate => candidate.Healing!.ExpectedDamage).ThenBy(candidate => candidate.ActionId).FirstOrDefault()
            ?? heals.Where(candidate => candidate.Position == injured).OrderByDescending(candidate => candidate.Healing!.ExpectedDamage).ThenBy(candidate => candidate.ActionId).First();
    }
}
