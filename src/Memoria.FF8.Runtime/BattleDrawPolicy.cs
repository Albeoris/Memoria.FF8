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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SubtractSlotResistanceBeforeDivision { get; init; }

    public void Validate()
    {
        if (Numerator is < 1 or > 16 || Divisor is < 1 or > 256 || Maximum is < 1 or > 100
            || AssignedGuardianForce is < 0 or > 15 || AssignedGuardianForceBonus is < -100 or > 100
            || AssignedGuardianForce is null && AssignedGuardianForceBonus != 0)
        {
            throw new InvalidDataException("A battle Draw quantity rule has unsupported multipliers, cap or assigned GF parameters.");
        }
        if (SubtractSlotResistanceBeforeDivision && !SubtractSlotResistance)
        {
            throw new InvalidDataException("Subtracting slot resistance before division requires slot resistance subtraction to be enabled.");
        }
    }
}

public sealed record BattleDrawCastRule(
    [property: JsonRequired] byte RandomMask,
    [property: JsonRequired] int RandomBias,
    [property: JsonRequired] int Divisor)
{
    public static BattleDrawCastRule Original { get; } = new(255, 10, 150);

    public bool ConsumeRandom { get; init; } = true;

    public void Validate()
    {
        if (!ConsumeRandom && RandomMask != 0)
        {
            throw new InvalidDataException("A Draw Cast rule without a random draw requires a zero random mask.");
        }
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

    public bool PreservesStock(uint equippedPassives) => (equippedPassives & StockPreservingPassiveMask) != 0;

    public MagicCastQuote ApplyStockedSpellRequirement(MagicCastQuote quote, int magic, int? resistance)
    {
        return RequireBattleMagicForSpell && quote.Allowed && magic > 0 && resistance is int minimum && magic < minimum
            ? quote with { Available = 0, Allowed = false, Reason = "The caster's Magic is below this spell's requirement.", FailsMagicRequirement = true }
            : quote;
    }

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
