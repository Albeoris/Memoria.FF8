namespace Memoria.FF9.Formats;

public readonly record struct QuadMistCard(byte Attack, byte Type, byte PhysicalDefense, byte MagicalDefense, byte Points);
public readonly record struct QuadMistStage(byte Level, byte Wisdom);

/// <summary>Maximum card stats, stage definitions and the sixteen candidate slots of each opponent level.</summary>
public sealed class QuadMistDecks
{
    private readonly byte[] levels;
    public IReadOnlyList<QuadMistCard> Cards { get; }
    public IReadOnlyList<QuadMistStage> Stages { get; }
    public int LevelCount => levels.Length / 16;

    public QuadMistDecks(ReadOnlySpan<byte> cardData, ReadOnlySpan<byte> levelData, ReadOnlySpan<byte> stageData)
    {
        if (cardData.Length != 100 * 5 || levelData.Length != 64 * 16 || stageData.Length != 256 * 2)
        {
            throw new InvalidDataException("Invalid QuadMist table size.");
        }
        QuadMistCard[] cards = new QuadMistCard[cardData.Length / 5];
        for (int i = 0; i < cards.Length; i++)
        {
            ReadOnlySpan<byte> row = cardData[(i * 5)..];
            cards[i] = new QuadMistCard(row[0], row[1], row[2], row[3], row[4]);
        }
        Cards = Array.AsReadOnly(cards);
        foreach (byte id in levelData)
        {
            if (id >= cards.Length)
            {
                throw new InvalidDataException($"Invalid QuadMist card index {id}.");
            }
        }
        levels = levelData.ToArray();
        QuadMistStage[] stages = new QuadMistStage[stageData.Length / 2];
        for (int i = 0; i < stages.Length; i++)
        {
            byte level = stageData[i * 2];
            if (level >= LevelCount)
            {
                throw new InvalidDataException($"Invalid QuadMist opponent level {level}.");
            }
            stages[i] = new QuadMistStage(level, stageData[i * 2 + 1]);
        }
        Stages = Array.AsReadOnly(stages);
    }

    public ReadOnlySpan<byte> Candidates(int stage)
    {
        if ((uint)stage >= Stages.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(stage));
        }
        return levels.AsSpan(Stages[stage].Level * 16, 16);
    }
}
