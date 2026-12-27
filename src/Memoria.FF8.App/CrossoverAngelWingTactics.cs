using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Memoria.Battle;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverAngelWingCast(byte Spell, int Anchor, AngelWingSpellSlot Slot = AngelWingSpellSlot.Attack);

/// <summary>Source tactics own the sequence. Each host supplies its legal recipients and contact forecast.</summary>
internal sealed class CrossoverAngelWingTactics(NativeCharacterVitals vitals, int row, AngelWingPolicy policy,
    Func<ushort, BattleNativeAction?> read, IEnumerable<int> anchors, Func<BattleNativeAction, int, ushort> targets,
    Func<BattleNativeAction, int, ushort, AngelWingRecipientScore> forecast, Func<int, int, double>? randomShare = null)
{
    internal ImmutableArray<CrossoverAngelWingCast> Plan(ulong statuses)
    {
        if ((statuses & (1UL << (int)NativeStatusId.Silence)) != 0 || AngelWingTacticPlanner.SelectSequence(policy, statuses) is not { } sequence)
        {
            return [];
        }
        var options = vitals.GetMagicInventory(row)
            .Where(stock => stock.Count > 0 && MagicJunctionPolicy.CanAccess(vitals, row, stock.SpellId))
            .OrderBy(stock => stock.SpellId)
            .Select(stock => read(stock.SpellId))
            .OfType<BattleNativeAction>()
            .Where(NativeBattleAngelWingRules.SupportsTacticSpell)
            .SelectMany(Options)
            .ToArray();
        return AngelWingTacticPlanner.Plan(sequence, options, policy, (cast, slot) => cast with { Slot = slot });
    }

    private IEnumerable<AngelWingTacticOption<CrossoverAngelWingCast>> Options(BattleNativeAction action)
    {
        bool random = (action.TargetFlags!.Value & 2) != 0;
        byte spell = checked((byte)action.ActionId);
        HashSet<ushort> seen = [];
        Dictionary<int, AngelWingRecipientScore> sampled = [];
        foreach (int anchor in anchors)
        {
            ushort mask = targets(action, anchor);
            if (mask == 0 || !seen.Add(mask))
            {
                continue;
            }
            AngelWingTacticScores scores = Score(action, mask, random, sampled);
            if (scores.EnemyUtility > 0 || scores.AllyUtility > 0 || scores.Damage > 0)
            {
                yield return new(spell, new(spell, anchor), random, (AngelWingElement)action.Element, scores);
            }
        }
    }

    private AngelWingTacticScores Score(BattleNativeAction action, ushort mask, bool random, Dictionary<int, AngelWingRecipientScore>? sampled = null)
    {
        List<int> recipients = [];
        for (int bits = mask; bits != 0; bits &= bits - 1)
        {
            recipients.Add(BitOperations.TrailingZeroCount((uint)bits));
        }
        return AngelWingTacticPlanner.ScoreTargets(recipients, Read, random, randomShare);

        AngelWingRecipientScore Read(int slot)
        {
            if (sampled != null && sampled.TryGetValue(slot, out AngelWingRecipientScore cached))
            {
                return cached;
            }
            AngelWingRecipientScore score = forecast(action, slot, mask);
            sampled?.Add(slot, score);
            return score;
        }
    }

    internal CrossoverAngelWingCast? Next(ref ImmutableArray<CrossoverAngelWingCast> pending, bool recheck)
    {
        while (!pending.IsEmpty)
        {
            CrossoverAngelWingCast cast = pending[0];
            pending = pending.RemoveAt(0);
            if (read(cast.Spell) is not { } action || vitals.GetMagicCount(row, cast.Spell) == 0 || !MagicJunctionPolicy.CanAccess(vitals, row, cast.Spell))
            {
                continue;
            }
            if (recheck)
            {
                byte flags = action.TargetFlags!.Value;
                ushort mask = targets(action, cast.Anchor);
                if (mask == 0 || !AngelWingTacticPlanner.IsUseful(Score(action, mask, (flags & 2) != 0), cast.Slot))
                {
                    if (cast.Slot != AngelWingSpellSlot.Attack || (flags & 0x32) != 0x10 ||
                        Options(action).Where(option => option.Scores.Damage > 0).MaxBy(option => option.Scores.Damage) is not { } replacement)
                    {
                        continue;
                    }
                    cast = replacement.Cast;
                }
            }
            return cast;
        }
        return null;
    }

    internal static AngelWingRecipientScore ScoreRecipient(BattleNativeAction action, AngelWingPolicy policy, int slot, bool ally, long hp, long maxHp,
        CombatForecast preview, Func<int, int> resistanceFor)
    {
        string identity = slot.ToString(CultureInfo.InvariantCulture);
        double damage = action is { Power: > 0, AttackType: 2 or 8 or 22 or 26 } ? preview.Damage * action.HitCount : 0;
        if (preview.BlocksElement && ((AngelWingElement)action.Element & AngelWingTacticPlanner.ElementMask(policy)) != 0)
        {
            return new(identity, ally, 0, 0, null, 0, damage);
        }
        ulong added = preview.Added;
        foreach (NativeStatusId status in policy.ExcludedUtilityStatuses)
        {
            added &= ~(1UL << (int)status);
        }
        uint removedBattle = (uint)(preview.Removed >> 16);
        double healing = action.AttackType is 3 or 4 or 21 or 25 or 32 ? preview.Healing : 0;
        double dispel = AngelWingTacticPlanner.DispelValue(removedBattle, hp);
        double support = AngelWingTacticPlanner.SupportValue((ushort)preview.Removed, removedBattle, action.Power == 0 ? (uint)(added >> 16) : 0, maxHp) +
            AngelWingTacticPlanner.HealValue(hp, maxHp, healing, policy) + preview.Revival;
        double debuff = 0;
        int? lowestResistance = null;
        if (NativeBattleAngelWingRules.CanAddTacticStatuses(action))
        {
            while (added != 0)
            {
                int bit = BitOperations.TrailingZeroCount(added);
                added &= added - 1;
                double weight = AngelWingTacticPlanner.DebuffWeight((NativeStatusId)bit);
                int resistance = resistanceFor(bit);
                if (weight > 0 && resistance < policy.EnemyStatusResistanceBelowPercent)
                {
                    debuff += weight * hp;
                    lowestResistance = Math.Min(lowestResistance ?? resistance, resistance);
                }
            }
        }
        return new(identity, ally, dispel, debuff, lowestResistance, support, damage);
    }
}
