namespace Memoria.FF7.Runtime;

public sealed record Ff7GuestDefenseTier(int Rank, int ElementalSlots, int StatusSlots);

public sealed record Ff7GuestExperienceCurve(int CharacterId, int LevelOffset)
{
    public void Validate()
    {
        if (CharacterId is < 0 or > 8)
        {
            throw new InvalidDataException("Guest experienceCurve.characterId must be between 0 and 8.");
        }
        if (LevelOffset is < 0 or > 1)
        {
            throw new InvalidDataException("Guest experienceCurve.levelOffset must be 0 or 1.");
        }
    }
}

public sealed record Ff7GuestBalance(int LevelAllowance, IReadOnlyList<int> ArmorRanks, IReadOnlyList<int> JunctionMaxima, IReadOnlyList<int> SourceMaxima, IReadOnlyList<Ff7GuestDefenseTier> DefenseTiers, bool ScaleWeaponUpgrade, bool BaseOnlyOffensivePercent, IReadOnlyList<decimal> RankExponents)
{
    public const int DefaultOffensiveBonusPercent = 100;
    public int OffensiveBonusPercent { get; init; } = DefaultOffensiveBonusPercent;
    public Ff7GuestExperienceCurve? ExperienceCurve { get; init; }
}
