using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class BattleEnemyLettersTests
{
    [Fact]
    public void Enemies_sharing_a_name_get_letters_in_combatant_order()
    {
        IReadOnlyDictionary<string, char> letters = BattleEnemyLetters.Assign(
        [
            ("enemy-0", "Bite Bug"),
            ("enemy-1", "Caterchipillar"),
            ("enemy-2", "Bite Bug"),
            ("enemy-3", "Bite Bug")
        ]);
        Assert.Equal('A', letters["enemy-0"]);
        Assert.Equal('B', letters["enemy-2"]);
        Assert.Equal('C', letters["enemy-3"]);
        // A lone enemy keeps its plain name.
        Assert.False(letters.ContainsKey("enemy-1"));
    }

    [Fact]
    public void Names_compare_exactly()
    {
        IReadOnlyDictionary<string, char> letters = BattleEnemyLetters.Assign([("enemy-0", "Gesper"), ("enemy-1", "gesper")]);
        Assert.Empty(letters);
    }
}
