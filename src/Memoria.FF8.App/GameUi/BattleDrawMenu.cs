namespace Memoria.FF8.GameUi;

internal readonly record struct BattleDrawChoice<T>(int Spell, T Donor, int Score);

internal static class BattleDrawMenu
{
    internal static bool IsDrawable(int spell, bool cast) => spell > 0 && (!cast || spell < 64);

    internal static BattleDrawChoice<T>[] ChooseDonors<T>(IEnumerable<BattleDrawChoice<T>> candidates, bool cast)
    {
        Dictionary<int, BattleDrawChoice<T>> choices = [];
        foreach (BattleDrawChoice<T> candidate in candidates)
        {
            if (IsDrawable(candidate.Spell, cast) && candidate.Score > 0 && (!choices.TryGetValue(candidate.Spell, out BattleDrawChoice<T> retained) || candidate.Score > retained.Score))
            {
                choices[candidate.Spell] = candidate;
            }
        }
        return choices.Values.OrderBy(choice => choice.Spell).ToArray();
    }
}
