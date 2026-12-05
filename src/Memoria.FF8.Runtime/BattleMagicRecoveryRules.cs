namespace Memoria.FF8.Runtime;

public sealed record BattleMagicRecoveryCandidate<T>(int ActionId, T Target, int Position, int MissingHp, int RemovedStatuses = 0, double Revived = 0, BattleDamageForecast? Healing = null);

public static class BattleMagicRecoveryRules
{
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
