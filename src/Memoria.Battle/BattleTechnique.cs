namespace Memoria.Battle;

/// <summary>Values read at contact, including the host's battle RNG and current target count.</summary>
public readonly record struct TechniqueTarget(int Defense, CombatCondition Source, CombatCondition Target, Func<int> RandomWord, int Count = 1, bool Flying = false);

/// <summary>One unit of the source inventory is consumed for a committed order, never per target.</summary>
public readonly record struct TechniqueStock(int SourceId, int Count);

/// <summary>Source party member and conditions that prevent a combined command.</summary>
public readonly record struct TechniquePartner(int SourceSlot, CombatCondition BlockedCaster, CombatCondition BlockedPartner);

/// <summary>Source health threshold for eating an eligible monster. Eligibility belongs to the host.</summary>
public readonly record struct TechniqueMeal(int Divisor)
{
    public bool CanSwallow(int hp, int maxHp)
    {
        if (Divisor <= 0)
        {
            throw new InvalidDataException("An eating ability needs a health divisor.");
        }
        return hp > 0 && hp <= maxHp / Divisor;
    }
}

public sealed record TechniqueJump(int Duration, bool Repeat, Func<CombatCondition, int> Rate)
{
    public bool Tick(ref int remaining, CombatCondition actor)
    {
        remaining = checked(remaining - Rate(actor));
        return remaining < 0;
    }
}

/// <summary>A source command projected onto the host's turn, targeting and contact transaction.</summary>
public sealed record BattleTechnique(string Name, string Category, CombatTargeting Targets, Func<TechniqueTarget, int>? Damage = null)
{
    public int SourceId { get; init; }
    public int Cost { get; init; }
    public int MinimumMp { get; init; }
    public TechniquePartner? Partner { get; init; }
    public bool Inspect { get; init; }
    public CombatTheft Theft { get; init; }
    public bool FollowWithWeapon { get; init; }
    public Func<int, int, int>? AbsorbHp { get; init; }
    public Func<int, bool, int>? ScaleDamage { get; init; }
    public bool BlockedBySilence { get; init; }
    public CombatContact? Contact { get; init; }
    public TechniqueStock? Stock { get; init; }
    public TechniqueJump? Jump { get; init; }
    public TechniqueMeal? Meal { get; init; }
    public bool RequiresGauge { get; init; }
    public bool ConsumesGauge { get; init; }
    public int Contacts { get; init; } = 1;
    public string? UnavailableReason { get; init; }

    // Apply replacements when choosing an order. An already queued order keeps its original operation.
    public bool InCurrentForm(CombatGauge? gauge, IEnumerable<BattleTechnique> commands)
    {
        if (gauge?.Active != true)
        {
            return !RequiresGauge;
        }
        if (RequiresGauge || Meal == null && Jump == null)
        {
            return true;
        }
        return !commands.Any(active => active.RequiresGauge && (active.Meal != null && Meal != null || active.Jump != null && Jump != null));
    }
}
