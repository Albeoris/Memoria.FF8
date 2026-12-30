using System.Collections.Immutable;

namespace Memoria.Battle;

/// <summary>One battle account per origin inventory. Sharing a command across actors never multiplies its supply.</summary>
public sealed class TechniqueInventory
{
    private readonly ImmutableDictionary<int, int> initial;

    public TechniqueInventory(IEnumerable<BattleTechnique> techniques)
    {
        ImmutableDictionary<int, int>.Builder stock = ImmutableDictionary.CreateBuilder<int, int>();
        foreach (BattleTechnique technique in techniques)
        {
            if (technique.Stock is not { } entry)
            {
                continue;
            }
            if (entry.Count < 0 || entry.SourceId < 0 || stock.TryGetValue(entry.SourceId, out int previous) && previous != entry.Count)
            {
                throw new InvalidDataException("A shared inventory entry must have a single nonnegative initial count.");
            }
            stock[entry.SourceId] = entry.Count;
        }
        initial = stock.ToImmutable();
        Spent = ImmutableDictionary<int, int>.Empty;
    }

    private TechniqueInventory(ImmutableDictionary<int, int> initial, ImmutableDictionary<int, int> spent)
    {
        this.initial = initial;
        Spent = spent;
    }

    public ImmutableDictionary<int, int> Spent { get; }

    public int Available(TechniqueStock stock)
    {
        if (!initial.TryGetValue(stock.SourceId, out int count) || count != stock.Count)
        {
            throw new InvalidOperationException("The selected entry does not belong to this inventory.");
        }
        return count - Spent.GetValueOrDefault(stock.SourceId);
    }

    public TechniqueInventory Spend(TechniqueStock stock)
    {
        if (Available(stock) == 0)
        {
            throw new InvalidOperationException("No stock remains for the selected command.");
        }
        return new(initial, Spent.SetItem(stock.SourceId, Spent.GetValueOrDefault(stock.SourceId) + 1));
    }

    public TechniqueInventory Restore(IReadOnlyDictionary<int, int> spent)
    {
        if (spent.Any(pair => !initial.TryGetValue(pair.Key, out int count) || pair.Value < 0 || pair.Value > count))
        {
            throw new InvalidDataException("A saved command debit exceeds the admitted inventory.");
        }
        return new(initial, spent.ToImmutableDictionary());
    }
}

public static class TechniqueAdmission
{
    public static string? Unavailable(this BattleTechnique technique, CombatGauge? gauge, TechniqueInventory inventory, int points = 0, CombatCondition conditions = default)
    {
        if (technique.UnavailableReason is { } reason)
        {
            return reason;
        }
        if (technique.Contacts <= 0 || technique.Contact == null && technique.Damage == null && technique.Meal == null && !technique.Inspect && technique.Theft != CombatTheft.Steal)
        {
            return "This action requires a source operation that is unavailable here.";
        }
        if ((technique.RequiresGauge || technique.ConsumesGauge) && gauge?.Active != true)
        {
            return "The character's special gauge is inactive.";
        }
        if (technique.BlockedBySilence && conditions.HasFlag(CombatCondition.Silence))
        {
            return "The character is silenced.";
        }
        if (technique.Cost < 0 || technique.Cost > points || technique.MinimumMp > points)
        {
            return "Insufficient MP for the selected command.";
        }
        if (technique.Stock is { } stock && inventory.Available(stock) == 0)
        {
            return "No stock remains for the selected command.";
        }
        return null;
    }
}
