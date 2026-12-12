namespace Memoria.FF8.GameUi;

/// <summary>Distinguishes enemies that share a display name with A, B, C… in combatant order.</summary>
internal static class BattleEnemyLetters
{
    public static IReadOnlyDictionary<string, char> Assign(IEnumerable<(string Id, string Name)> enemies)
    {
        ArgumentNullException.ThrowIfNull(enemies);
        Dictionary<string, char> letters = new(StringComparer.Ordinal);
        foreach (IGrouping<string, (string Id, string Name)> group in enemies.GroupBy(enemy => enemy.Name, StringComparer.Ordinal))
        {
            // A lone enemy keeps its plain name; letters stop at Z.
            if (group.Skip(1).Any())
            {
                int index = 0;
                foreach (var (id, _) in group.Take(26))
                {
                    letters[id] = (char)('A' + index++);
                }
            }
        }
        return letters;
    }
}
