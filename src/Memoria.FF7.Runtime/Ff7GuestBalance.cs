namespace Memoria.FF7.Runtime;

public sealed record Ff7GuestDefenseTier(int Rank, int ElementalSlots, int StatusSlots);

public sealed record Ff7GuestBalance(int LevelAllowance, IReadOnlyList<int> ArmorRanks, IReadOnlyList<int> JunctionMaxima, IReadOnlyList<int> SourceMaxima, IReadOnlyList<Ff7GuestDefenseTier> DefenseTiers, bool ScaleWeaponUpgrade, bool BaseOnlyOffensivePercent, IReadOnlyList<decimal> RankExponents)
{
    public const int DefaultOffensiveBonusPercent = 100;
    public int OffensiveBonusPercent { get; init; } = DefaultOffensiveBonusPercent;
}
