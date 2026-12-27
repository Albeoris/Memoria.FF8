using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Battle commands whose caster spends a shared MP pool instead of individual stocks.</summary>
public sealed record BattleMagicPoints(int Current, int Maximum, ImmutableDictionary<int, int> Costs)
{
    public ImmutableDictionary<int, string> Names { get; init; } = ImmutableDictionary<int, string>.Empty;
    public ImmutableArray<string> Unavailable { get; init; } = [];

    internal void Validate()
    {
        if (Maximum < 0 || (uint)Current > Maximum || Costs.Any(pair => pair.Key <= 0 || pair.Value < 0))
        {
            throw new InvalidDataException("A visiting caster requires valid magic points and spell costs.");
        }
    }

    public MagicCastQuote Quote(int spell)
    {
        if (!Costs.TryGetValue(spell, out int cost))
        {
            return new(0, 0, false, "The caster has not learned this spell.");
        }
        int available = cost == 0 ? int.MaxValue : Current / cost;
        return new(available, cost == 0 ? int.MaxValue : Math.Max(1, Maximum / cost), available > 0, available == 0 ? "Not enough MP." : null);
    }

    internal BattleMagicPoints Spend(int spell)
    {
        MagicCastQuote quote = Quote(spell);
        if (!quote.Allowed)
        {
            throw new InvalidOperationException(quote.Reason);
        }
        return this with { Current = Current - Costs[spell] };
    }
}

public sealed partial class BattleCombatant
{
    public BattleMagicPoints? MagicPoints { get; private set; }
    public uint? StatusPassiveFlags => definition.StatusPassiveFlags;

    internal void RestoreMagicPoints(int? amount)
    {
        if (definition.MagicPoints is not { } pool)
        {
            if (amount.HasValue)
            {
                throw new InvalidDataException("This battle participant has no MP owner.");
            }
            return;
        }
        MagicPoints = pool with { Current = amount ?? pool.Current };
        MagicPoints.Validate();
    }

    internal void SpendMagicPoints(int spell)
    {
        MagicPoints = (MagicPoints ?? throw new InvalidOperationException("The selected caster has no MP owner.")).Spend(spell);
    }
}
