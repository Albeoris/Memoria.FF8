namespace Memoria.Battle;

public enum CombatOperation
{
    Damage,
    Heal,
    Revive,
    Inflict,
    Remove,
    DrainHp,
    DrainMp,
    CurrentHpFraction,
    MaximumHpFraction,
    FixedDamage
}

public readonly record struct SpellEffect(CombatOperation Operation, CombatElement Elements = default, CombatCondition Conditions = default);

public readonly record struct SpellTemplate(SpellEffect Effect, int Power);

/// <summary>Source prices and identities belong to the caster. Host templates provide executable operations.</summary>
public sealed record CombatSpell(string Name, int Cost, SpellTemplate Template, int Rank)
{
    public CombatContact? Contact { get; init; }
    public CombatTargeting? Targets { get; init; }
    public bool DoubleCast { get; init; }
    public bool DoubleCastWhileActive { get; init; }
    public int? SourceId { get; init; }
    public bool RequiresGauge { get; init; }
    public int? GroupUses { get; init; }
    public int? Uses { get; init; }
    public bool Steal { get; init; }
    public bool FollowWithWeapon { get; init; }
    public Func<int, int, int>? AbsorbHp { get; init; }
    public int Contacts { get; init; } = 1;
    public int RepeatUses { get; init; }
    public int Repetitions { get; init; } = 1;
    public Func<int, bool, bool, int>? ScaleDamage { get; init; }

    public static CombatSpell Learn(string name, int cost, SpellTemplate spell, IEnumerable<SpellTemplate> catalog)
    {
        if (cost < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cost));
        }

        // The tier is intrinsic to the source catalog. Unequipping another spell cannot change it.
        int rank = catalog.Where(candidate => candidate.Effect == spell.Effect && candidate.Power < spell.Power)
            .Select(candidate => candidate.Power).Distinct().Count();
        return new(name, cost, spell, rank);
    }

    /// <summary>Separate the selected command from the host record used to execute it.</summary>
    public static IEnumerable<(CombatSpell Source, T Host, int Slot)> BindCommands<T>(IEnumerable<CombatSpell> learned, IEnumerable<T> catalog, Func<T, SpellTemplate?> describe, Func<T, int> identity, Func<int, IEnumerable<int>> additionalSlots)
    {
        T[] templates = catalog.ToArray();
        HashSet<int> reserved = templates.Select(identity).ToHashSet();
        HashSet<int> assigned = [];
        foreach ((CombatSpell spell, T template) in Bind(learned, templates, describe, reuseTemplates: true))
        {
            int slot = identity(template);
            if (!assigned.Add(slot))
            {
                slot = additionalSlots(slot).FirstOrDefault(candidate => !reserved.Contains(candidate) && assigned.Add(candidate), -1);
                if (slot < 0)
                {
                    continue;
                }
            }
            yield return (spell, template, slot);
        }
    }

    public static IEnumerable<(CombatSpell Source, T Host)> Bind<T>(IEnumerable<CombatSpell> learned, IEnumerable<T> catalog, Func<T, SpellTemplate?> describe, bool reuseTemplates = false)
    {
        var available = catalog.Select(entry => (Entry: entry, Template: describe(entry)))
            .Where(item => item.Template.HasValue)
            .ToLookup(item => item.Template!.Value.Effect);

        foreach (var group in learned.GroupBy(spell => spell.Template.Effect))
        {
            var tiers = available[group.Key].GroupBy(item => item.Template!.Value.Power)
                .OrderBy(tier => tier.Key).Select(tier => new Queue<T>(tier.Select(item => item.Entry))).ToArray();
            foreach (CombatSpell spell in group)
            {
                if (reuseTemplates && tiers.Length > 0 && spell.Rank >= 0)
                {
                    if (spell.Rank < tiers.Length || spell.Contact?.Effect == spell.Template.Effect && spell.Template.Effect.Operation is CombatOperation.Damage or CombatOperation.Heal)
                    {
                        yield return (spell, tiers[Math.Min(spell.Rank, tiers.Length - 1)].Peek());
                    }
                }
                else if ((uint)spell.Rank < tiers.Length && tiers[spell.Rank].TryDequeue(out T? host))
                {
                    yield return (spell, host);
                }
            }
        }
    }
}
