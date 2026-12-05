using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public readonly record struct CrossoverCardKey(int EnemyId)
{
    public const int MaximumCopies = 100;
    private const int MatchOffset = 0x10000;

    public int MatchId => IsValidEnemyId(EnemyId) ? MatchOffset + EnemyId : throw new ArgumentOutOfRangeException(nameof(EnemyId));

    public static bool IsValidEnemyId(int enemyId) => enemyId is >= 0 and <= short.MaxValue;

    public static bool TryFromMatchId(int id, out CrossoverCardKey key)
    {
        if (id is < MatchOffset or > MatchOffset + short.MaxValue)
        {
            key = default;
            return false;
        }
        key = new(id - MatchOffset);
        return true;
    }

    public static bool IsPlayableId(int id) => (uint)id < NativeCardInventory.CardCount || TryFromMatchId(id, out _);
}

public sealed record CrossoverCardRecipe([property: JsonRequired] bool Ff7, [property: JsonRequired] ushort ItemId, byte Cards, byte Quantity);

public sealed record CrossoverCardDefinition(string Name, byte Level, byte Top, byte Right, byte Bottom, byte Left, [property: JsonRequired] TripleTriadElement Element, CrossoverCardRecipe Recipe)
{
    public TripleTriadCard MatchCard(CrossoverCardKey key) => new(key.MatchId, Top, Right, Bottom, Left, Element);

    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && Level is >= 1 and <= 5 && Top is >= 1 and <= 10 && Right is >= 1 and <= 10 && Bottom is >= 1 and <= 10 && Left is >= 1 and <= 10 && Enum.IsDefined(Element) && Recipe is { Cards: >= 1 and <= 100, Quantity: >= 1 and <= 100 } && (Recipe.Ff7 ? Recipe.ItemId < 320 && Recipe.Quantity <= 99 : Recipe.ItemId is >= 1 and <= 198);
}

public sealed record CrossoverCardStock(CrossoverCardDefinition Definition, [property: JsonRequired] int Count, bool Refined = false);
