namespace Memoria.FF8.Runtime;

public sealed record TripleTriadRandomLevelSelection(byte RolledLevel, byte LevelMask)
{
    private const int CardsPerLevel = 11;
    private const int CommonLevels = NativeCardInventory.CommonCardCount / CardsPerLevel;

    public bool Includes(int cardId)
    {
        return LevelMask == 0 || (uint)cardId < NativeCardInventory.CommonCardCount && (LevelMask & (1 << (cardId / CardsPerLevel))) != 0;
    }

    public void Validate()
    {
        if (RolledLevel is < 1 or > CommonLevels || LevelMask != 0 && ((LevelMask & (1 << (RolledLevel - 1))) == 0 || (LevelMask >> RolledLevel) != 0))
        {
            throw new InvalidDataException("A saved Random hand has an invalid rolled level or selection mask.");
        }
    }

    public static (TripleTriadRandomLevelSelection Selection, uint RandomState) Roll(NativeCardInventory inventory, byte opponentLevelMask, uint state, int handSize)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentOutOfRangeException.ThrowIfLessThan(handSize, 1);
        int mask = opponentLevelMask & 0x7F;
        int[] levels = Enumerable.Range(0, CommonLevels).Where(level => (mask & (1 << level)) != 0).ToArray();
        TripleTriadRandom random = new TripleTriadRandom(state).Draw(out int value);
        int rolled = levels.Length == 0 ? 0 : levels[value % levels.Length];
        int lowestIncluded = rolled;
        int selected = 0;
        int available = 0;
        void Include(int level)
        {
            selected |= 1 << level;
            lowestIncluded = level;
            for (int id = level * CardsPerLevel; id < (level + 1) * CardsPerLevel; id++)
            {
                available += Math.Max(0, inventory.AvailableCount(id));
            }
        }
        Include(rolled);
        for (int level = rolled - 1; level >= 0 && available < handSize; level--)
        {
            if ((mask & (1 << level)) != 0)
            {
                Include(level);
            }
        }
        for (int level = lowestIncluded - 1; level >= 0 && available < handSize; level--)
        {
            Include(level);
        }
        return (new TripleTriadRandomLevelSelection((byte)(rolled + 1), available >= handSize ? (byte)selected : (byte)0), random.State);
    }
}
