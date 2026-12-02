using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record BattleDrawQuantityRule(
    [property: JsonRequired] int Numerator,
    [property: JsonRequired] int Divisor,
    [property: JsonRequired] int Maximum,
    [property: JsonRequired] bool SubtractSlotResistance,
    int? AssignedGuardianForce = null,
    int AssignedGuardianForceBonus = 0)
{
    internal static BattleDrawQuantityRule Original { get; } = new(1, 5, 9, true);

    public void Validate()
    {
        if (Numerator is < 1 or > 16 || Divisor is < 1 or > 256 || Maximum is < 1 or > 100
            || AssignedGuardianForce is < 0 or > 15 || AssignedGuardianForceBonus is < -100 or > 100
            || AssignedGuardianForce is null && AssignedGuardianForceBonus != 0)
        {
            throw new InvalidDataException("A battle Draw quantity rule has unsupported multipliers, cap or assigned GF parameters.");
        }
    }
}

public sealed record BattleDrawCastRule(
    [property: JsonRequired] byte RandomMask,
    [property: JsonRequired] int RandomBias,
    [property: JsonRequired] int Divisor)
{
    internal static BattleDrawCastRule Original { get; } = new(255, 10, 150);

    public void Validate()
    {
        if (RandomBias is < 0 or > 255 || Divisor is < 1 or > 256)
        {
            throw new InvalidDataException("A Draw Cast rule requires a bounded nonnegative bias and positive divisor.");
        }
    }
}

public sealed record BattleDrawPolicy(BattleDrawQuantityRule? Quantity = null, BattleDrawCastRule? Cast = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint StockPreservingPassiveMask { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequireBattleMagicForSpell { get; init; }

    internal int MaximumQuantity => (Quantity ?? BattleDrawQuantityRule.Original).Maximum;

    public void Validate()
    {
        if (Quantity is null && Cast is null && StockPreservingPassiveMask == 0 && !RequireBattleMagicForSpell)
        {
            throw new InvalidDataException("A battle Draw policy requires at least one rule.");
        }
        if (StockPreservingPassiveMask != 0 && (!System.Numerics.BitOperations.IsPow2(StockPreservingPassiveMask) || StockPreservingPassiveMask > 0x800000))
        {
            throw new InvalidDataException("A stock-preserving passive must select one native character ability flag.");
        }
        Quantity?.Validate();
        Cast?.Validate();
    }
}
