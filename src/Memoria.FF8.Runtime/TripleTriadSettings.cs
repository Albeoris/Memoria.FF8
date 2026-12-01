namespace Memoria.FF8.Runtime;

public enum TripleTriadAssistance
{
    Off,
    Direct,
    Rules,
    Combo,
    Hand
}

/// <summary>Save-owned Triple Triad rules. Existing saves retain the original board and hand sizes.</summary>
public sealed record TripleTriadSettings
{
    public const int MinimumHandSize = 2;
    public const int MaximumHandSize = 50;
    public const int HardcoreMinimumBoardSide = 4;
    public const int HardcoreMinimumBlockedCells = 2;
    public const int HardcoreMaximumRandomRedraws = 1;
    public const TripleTriadAssistance HardcoreMaximumAssistance = TripleTriadAssistance.Direct;

    public int Width { get; init; } = 3;
    public int Height { get; init; } = 3;
    public int HandSize { get; init; } = 5;
    public int BlockedCellCount { get; init; }
    public int RandomRedraws { get; init; }
    public TripleTriadAssistance Assistance { get; init; }
    public bool UseModifiedSamePlus { get; init; }
    public static bool IsValidDeal(int width, int height, int handSize, int blockedCellCount)
    {
        return width is >= 2 and <= 5 && height is >= 2 and <= 5 && handSize is >= MinimumHandSize and <= MaximumHandSize && blockedCellCount >= 0 && blockedCellCount <= width * height / 3;
    }

    public TripleTriadSettings NormalizeForDifficulty(BattleDifficulty difficulty)
    {
        bool hardcore = difficulty == BattleDifficulty.Hardcore;
        int width = hardcore ? Math.Max(HardcoreMinimumBoardSide, Width) : Width;
        int height = hardcore ? Math.Max(HardcoreMinimumBoardSide, Height) : Height;
        int blocked = Math.Clamp(BlockedCellCount, hardcore ? HardcoreMinimumBlockedCells : 0, width * height / 3);
        return this with
        {
            Width = width,
            Height = height,
            BlockedCellCount = blocked,
            RandomRedraws = hardcore ? Math.Min(HardcoreMaximumRandomRedraws, RandomRedraws) : RandomRedraws,
            Assistance = hardcore && Assistance > HardcoreMaximumAssistance ? HardcoreMaximumAssistance : Assistance
        };
    }

    public void Validate(BattleDifficulty difficulty = BattleDifficulty.Normal)
    {
        if (!IsValidDeal(Width, Height, HandSize, BlockedCellCount) || RandomRedraws is < 0 or > 3 || !Enum.IsDefined(Assistance))
        {
            throw new InvalidDataException("Invalid Triple Triad settings.");
        }
        if (difficulty == BattleDifficulty.Hardcore && (Width < HardcoreMinimumBoardSide || Height < HardcoreMinimumBoardSide || BlockedCellCount < HardcoreMinimumBlockedCells || RandomRedraws > HardcoreMaximumRandomRedraws || Assistance > HardcoreMaximumAssistance))
        {
            throw new InvalidDataException("Hardcore requires a board of at least 4 by 4, at least two blocked cells, at most one redraw and at most Direct assistance.");
        }
    }
}
