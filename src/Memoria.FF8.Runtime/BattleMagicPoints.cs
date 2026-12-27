using System.Collections.Immutable;
using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

/// <summary>Battle commands whose caster spends a shared MP pool instead of individual stocks.</summary>
public sealed record BattleMagicPoints(int Current, int Maximum, ImmutableDictionary<int, int> Costs)
{
    public ImmutableDictionary<int, string> Names { get; init; } = ImmutableDictionary<int, string>.Empty;
    public ImmutableDictionary<int, int> GroupUses { get; init; } = ImmutableDictionary<int, int>.Empty;
    public ImmutableDictionary<int, CombatTargeting> Targeting { get; init; } = ImmutableDictionary<int, CombatTargeting>.Empty;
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

    public bool CanGroup(int spell, int casts = 1)
    {
        return casts > 0 && Targeting.TryGetValue(spell, out CombatTargeting target) && target.Scope == TargetScope.SelectableGroup &&
            (!GroupUses.TryGetValue(spell, out int uses) || uses >= casts);
    }

    internal BattleMagicPoints Spend(int spell, bool group)
    {
        MagicCastQuote quote = Quote(spell);
        if (!quote.Allowed)
        {
            throw new InvalidOperationException(quote.Reason);
        }
        ImmutableDictionary<int, int> remaining = GroupUses;
        if (group && remaining.TryGetValue(spell, out int uses))
        {
            if (uses <= 0)
            {
                throw new InvalidOperationException("No group casts remain.");
            }
            remaining = remaining.SetItem(spell, uses - 1);
        }
        return this with { Current = Current - Costs[spell], GroupUses = remaining };
    }
}

public sealed partial class BattleCombatant
{
    public BattleMagicPoints? MagicPoints { get; private set; }
    public byte? TargetFlags(BattleActionDefinition action, bool group = false)
    {
        byte? original = action.NativeAction?.TargetFlags;
        if (group && (action.Ability != BattleAbility.Magic || MagicPoints?.CanGroup(action.Id) != true))
        {
            throw new InvalidOperationException("The selected caster cannot target a group with this action.");
        }
        return action.Ability == BattleAbility.Magic && original.HasValue && MagicPoints is { } pool && pool.Targeting.TryGetValue(action.Id, out CombatTargeting targets)
            ? Ff8BattleProfile.Targets(group ? targets with { Scope = TargetScope.Group } : targets, original.Value) : original;
    }

    public uint? StatusPassiveFlags => definition.StatusPassiveFlags;

    internal void RestoreMagicPoints(int? amount, ImmutableDictionary<int, int>? uses = null)
    {
        if (definition.MagicPoints is not { } pool)
        {
            if (amount.HasValue || uses is not null)
            {
                throw new InvalidDataException("This battle participant has no MP owner.");
            }
            return;
        }
        if (uses != null && (uses.Count != pool.GroupUses.Count || uses.Any(pair => !pool.GroupUses.TryGetValue(pair.Key, out int maximum) || (uint)pair.Value > maximum)))
        {
            throw new InvalidDataException("A visiting caster has inconsistent group spell counts.");
        }
        MagicPoints = pool with { Current = amount ?? pool.Current, GroupUses = uses ?? pool.GroupUses };
        MagicPoints.Validate();
    }

    internal void SpendMagicPoints(int spell, bool group)
    {
        MagicPoints = (MagicPoints ?? throw new InvalidOperationException("The selected caster has no MP owner.")).Spend(spell, group);
    }
}
