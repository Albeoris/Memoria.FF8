using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleScanDrops(ImmutableArray<BattleScanDropBand> Bands);
public sealed record BattleScanDropBand(int MinimumLevel, int? MaximumLevel, ImmutableArray<BattleScanDrop> Entries);
public sealed record BattleScanDrop(int Slot, string? KnownName, int Quantity, double Probability);

public sealed partial class BattleSession
{
    private (BattleDefinition Definition, BattleCombatantDefinition Source, BattleEnemyVariantRewards? Variant, bool Blocked, BattleScanDrops? Drops)? scanDrops;

    internal BattleScanDrops? ReadScanDrops(BattleCombatant actor)
    {
        BattleCombatantDefinition source = actor.SourceDefinition;
        if (actor.IsPlayer || source.Rewards is not { } rewards)
        {
            return null;
        }
        BattleEnemyVariantRewards? variant = ReadEnemyVariantRewards(actor);
        bool blocked = (actor.NativeCombatantFlags & (0x800 | NativeEnemyRewardedFlag)) != 0 || nativeRewardItems.Count >= 24;
        if (scanDrops is { } cached && ReferenceEquals(cached.Definition, definition) && ReferenceEquals(cached.Source, source) && cached.Variant == variant && cached.Blocked == blocked)
        {
            return cached.Drops;
        }

        BattleScanDrops? drops = ForecastDrops(source.ModelId, variant?.Apply(rewards) ?? rewards, variant?.DropWeights, blocked);
        scanDrops = (definition, source, variant, blocked, drops);
        return drops;
    }

    private BattleScanDrops? ForecastDrops(int modelId, BattleEnemyRewardDefinition rewards, BattleEnemyVariantWeights? weights, bool blocked)
    {
        rewards.Validate();
        if (!rewards.Drops.Any(item => item.Id > 0 && item.Count > 0))
        {
            return null;
        }
        double[] chances = blocked ? new double[4] : DropProbabilities(rewards, weights);
        ImmutableArray<BattleScanDropBand>.Builder bands = ImmutableArray.CreateBuilder<BattleScanDropBand>();
        int minimum = 1;
        while (true)
        {
            int tier = rewards.Tier(minimum);
            int? maximum = tier switch
            {
                0 => rewards.MediumLevel - 1,
                1 => rewards.HighLevel - 1,
                _ => null
            };
            ImmutableArray<BattleScanDrop>.Builder entries = ImmutableArray.CreateBuilder<BattleScanDrop>();
            foreach (var group in Enumerable.Range(0, 4).GroupBy(slot => rewards.Drops[4 * tier + slot]))
            {
                BattleStock item = group.Key;
                if (item.Id == 0 || item.Count == 0)
                {
                    continue;
                }
                string? name = definition.KnownDrops.Contains(modelId, item.Id) ? NativeSpecialName(definition.NativeItemNames, item.Id, "item") : null;
                entries.Add(new(group.First(), name, item.Count, group.Sum(slot => chances[slot])));
            }
            bands.Add(new(minimum, maximum, entries.ToImmutable()));
            if (maximum is null)
            {
                break;
            }
            minimum = maximum.Value + 1;
        }
        return new(bands.ToImmutable());
    }

    private double[] DropProbabilities(BattleEnemyRewardDefinition rewards, BattleEnemyVariantWeights? weights)
    {
        return ForecastDropChances(rewards, definition.Tuning.UseCrtBattleRandom, sample => SelectEnemyItemSlot(weights, sample));
    }

    /// <summary>The chance of each of the four drop slots after a defeat, as Scan shows it. Also used outside battle by the Bestiary.</summary>
    public static double[] ForecastDropChances(BattleEnemyRewardDefinition rewards, bool crtRandom, Func<byte, sbyte> selectSlot)
    {
        ArgumentNullException.ThrowIfNull(rewards);
        ArgumentNullException.ThrowIfNull(selectSlot);
        // The rate check and the slot selection use consecutive draws. Never sample the live cursor.
        Span<int> counts = stackalloc int[256];
        counts.Clear();
        if (crtRandom)
        {
            NativeCrtRandomState.CountFollowingBytes(rewards.DropRate, counts);
        }
        else
        {
            for (int start = 0; start < 256; start++)
            {
                byte phase = (byte)start;
                if (rewards.SelectDrop(NativeBattleRandomState.DrawForecast(ref phase)))
                {
                    counts[NativeBattleRandomState.DrawForecast(ref phase)]++;
                }
            }
        }
        double[] result = new double[4];
        double total = crtRandom ? 1 << 24 : 256;
        for (int sample = 0; sample < counts.Length; sample++)
        {
            result[selectSlot((byte)sample)] += counts[sample] / total;
        }
        return result;
    }
}
