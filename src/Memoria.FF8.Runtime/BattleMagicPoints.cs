using System.Collections.Immutable;
using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

/// <summary>Battle commands whose caster spends a shared MP pool instead of individual stocks.</summary>
public sealed record BattleMagicPoints(int Current, int Maximum, ImmutableDictionary<int, CombatSpell> Spells)
{
    internal bool GaugeActive { get; init; }
    internal ImmutableDictionary<int, int> GroupUses { get; init; } = Spells.Where(pair => pair.Value.GroupUses.HasValue).ToImmutableDictionary(pair => pair.Key, pair => pair.Value.GroupUses!.Value);
    internal ImmutableDictionary<int, int> Uses { get; init; } = Spells.Where(pair => pair.Value.Uses.HasValue).ToImmutableDictionary(pair => pair.Key, pair => pair.Value.Uses!.Value);
    internal ImmutableDictionary<int, int> RepeatUses { get; init; } = Spells.Where(pair => pair.Value.RepeatUses > 0).ToImmutableDictionary(pair => pair.Key, pair => pair.Value.RepeatUses);
    public ImmutableArray<string> Unavailable { get; init; } = [];

    internal void Validate()
    {
        if (Maximum < 0 || (uint)Current > Maximum || Spells.Any(pair => pair.Key <= 0 || pair.Value.Cost < 0 || pair.Value.Contacts <= 0 || pair.Value.Repetitions <= 0 || pair.Value.RepeatUses < 0 || pair.Value.GroupUses.HasValue && pair.Value.Targets?.Scope != TargetScope.SelectableGroup))
        {
            throw new InvalidDataException("A visiting caster requires valid magic points and spell costs.");
        }
        ValidateUses(Uses, spell => spell.Uses);
        ValidateUses(RepeatUses, spell => spell.RepeatUses > 0 ? spell.RepeatUses : null);
        ValidateUses(GroupUses, spell => spell.GroupUses);
    }

    private void ValidateUses(ImmutableDictionary<int, int> counts, Func<CombatSpell, int?> read)
    {
        if (counts.Count != Spells.Values.Count(spell => read(spell).HasValue) ||
            counts.Any(pair => !Spells.TryGetValue(pair.Key, out CombatSpell? spell) || read(spell) is not int maximum || (uint)pair.Value > maximum))
        {
            throw new InvalidDataException("A visiting caster has inconsistent spell counts.");
        }
    }

    public MagicCastQuote Quote(int spell)
    {
        if (!Spells.TryGetValue(spell, out CombatSpell? source))
        {
            return new(0, 0, false, "The caster has not learned this spell.");
        }
        if (source.RequiresGauge && !GaugeActive)
        {
            return new(0, 0, false, "The character's special gauge is inactive.");
        }
        int uses = Uses.TryGetValue(spell, out int charges) ? checked(charges + RepeatUses.GetValueOrDefault(spell)) : int.MaxValue;
        int available = source.Cost == 0 ? uses : Math.Min(uses, Current / source.Cost);
        int maximum = source.Uses is int initial ? checked(initial + source.RepeatUses) : int.MaxValue;
        if (source.Cost > 0)
        {
            maximum = Math.Min(maximum, Maximum / source.Cost);
        }
        return new(available, Math.Max(1, maximum), available > 0, uses == 0 ? "No uses remain." : available == 0 ? "Not enough MP." : null);
    }

    internal bool Repeats(int spell) => RepeatUses.GetValueOrDefault(spell) > 0;

    internal int ContactCount(int spell)
    {
        CombatSpell source = Spells[spell];
        return checked(source.Contacts * (Repeats(spell) ? source.Repetitions : 1));
    }

    public bool CanGroup(int spell, int casts = 1)
    {
        return casts > 0 && Spells.GetValueOrDefault(spell)?.Targets?.Scope == TargetScope.SelectableGroup &&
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
        return this with
        {
            Current = Current - Spells[spell].Cost,
            GroupUses = remaining,
            RepeatUses = Repeats(spell) ? RepeatUses.SetItem(spell, RepeatUses[spell] - 1) : RepeatUses,
            Uses = !Repeats(spell) && Uses.TryGetValue(spell, out int charges) ? Uses.SetItem(spell, charges - 1) : Uses
        };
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
        return action.Ability == BattleAbility.Magic && original.HasValue && MagicPoints?.Spells.GetValueOrDefault(action.Id)?.Targets is { } targets
            ? Ff8BattleProfile.Targets(group ? targets with { Scope = TargetScope.Group } : targets, original.Value) : original;
    }

    public uint? StatusPassiveFlags => definition.StatusPassiveFlags;

    internal void RestoreMagicPoints(int? amount, ImmutableDictionary<int, int>? groups = null, ImmutableDictionary<int, int>? uses = null, ImmutableDictionary<int, int>? repeats = null)
    {
        if (definition.MagicPoints is not { } pool)
        {
            if (amount.HasValue || groups is not null || uses is not null || repeats is not null)
            {
                throw new InvalidDataException("This battle participant has no MP owner.");
            }
            return;
        }
        BattleMagicPoints restored = pool with { Current = amount ?? pool.Current, GroupUses = groups ?? pool.GroupUses, Uses = uses ?? pool.Uses, RepeatUses = repeats ?? pool.RepeatUses };
        restored = restored with { GaugeActive = Gauge?.Active == true };
        restored.Validate();
        MagicPoints = restored;
    }

    internal void SpendMagicPoints(int spell, bool group)
    {
        MagicPoints = (MagicPoints ?? throw new InvalidOperationException("The selected caster has no MP owner.")).Spend(spell, group);
    }
}
