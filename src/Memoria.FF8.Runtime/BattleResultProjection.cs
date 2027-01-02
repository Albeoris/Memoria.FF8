using Memoria.Battle;

namespace Memoria.FF8.Runtime;

public sealed record BattleCharacterRewardPresentation(byte Row, uint PreviousExperience, uint FinalExperience, int PreviousLevel, int FinalLevel, uint PreviousExperienceToNextLevel, uint ExperienceToNextLevel);
public sealed record BattleGuardianForceRewardPresentation(int Id, byte PreviousLevel, byte FinalLevel, int[] LearnedAbilityIds);
public sealed record BattleRewardSummary(IReadOnlyDictionary<byte, ushort> CharacterExperience, IReadOnlyDictionary<byte, ushort> GuardianForceExperience, IReadOnlyDictionary<int, ushort> GuardianForceAbilityPoints, BattleStock[] Items, byte[] Cards)
{
    public ushort? AbilityPointsNotice { get; init; }
    public ushort VisitorAbilityPoints { get; init; }
    public BattleRewardOffer[] LootOffers { get; init; } = [];
    public IReadOnlyList<byte> ReserveExperienceRows { get; init; } = [];
    public BattleCharacterRewardPresentation[] CharacterGrowth { get; init; } = [];
    public BattleGuardianForceRewardPresentation[] GuardianForceGrowth { get; init; } = [];
    public BattleRefinementUnlock[] RefinementUnlocks { get; init; } = [];
    public LocalizedResultTemplate? RefinementUnlockTemplate { get; init; }
}
public sealed record BattleResultOwners(NativeCharacterVitals CharacterVitals, NativeEconomy Economy, NativeCardInventory? Cards, BattleRewardSummary Rewards)
{
    public IReadOnlyList<BattleGrantedDrop> GrantedDrops { get; init; } = [];
}

/// <summary>Applies observed persistent battle effects and current reward rules without constructing or dispatching combat.</summary>
public static partial class BattleResultProjection
{
    public static BattleResultOwners Apply(BattleResult result, NativeCharacterVitals sourceVitals, NativeEconomy sourceEconomy, IReadOnlyDictionary<int, int> currentEnemyAbilityPoints, IReadOnlyDictionary<int, BattleEnemyRewardDefinition> currentEnemyRewards, NativeBattleExperienceDefinition experienceDefinition, NativeCardInventory? sourceCards, bool noExperience, NativeItemOrderAliases? itemOrderAliases = null, BattleDefinition? admittedBattle = null, NewGamePlusRewardRules? newGamePlusRewards = null, NativeRefinementDefinitions? refinement = null)
    {
        newGamePlusRewards?.Validate();
        result.Validate();
        sourceVitals.Validate();
        sourceEconomy.Validate();
        int guardianCount = sourceVitals.GuardianForces.Length;
        if (result.GuardianForceChanges.Any(change => change.Id >= guardianCount) || result.GuardianForceCounterChanges.Any(change => change.Id >= guardianCount) ||
            result.GuardianForceCompatibilityChanges.Any(change => change.Before.Length != guardianCount) || result.NativeScriptEffects.AcquiredGuardianForces.Any(id => id >= guardianCount) ||
            result.RewardEligibleGuardianForceIds.Any(id => id >= guardianCount) || result.EnemyDefeats.Any(defeat => defeat.GuardianForceId >= guardianCount))
        {
            throw new InvalidDataException("A battle result references Guardian Forces outside the admitted roster.");
        }
        byte[] nativeRows = sourceVitals.GetBattlePartyRows(NativeBattleSlots.AllyCount);
        byte[] party = nativeRows;
        if (admittedBattle is not null)
        {
            if (admittedBattle.EncounterId != result.Encounter.Formation || admittedBattle.EnemySlotCount != result.EnemySlotCount)
            {
                throw new InvalidDataException("Battle result disagrees with its admitted formation.");
            }
            if (result.Tuning.IndividualBattleExperience != admittedBattle.Tuning.IndividualBattleExperience ||
                result.Tuning.ReserveExperienceDivisor != admittedBattle.Tuning.ReserveExperienceDivisor ||
                result.Tuning.GuardianExperienceBelowOwnerLevel != admittedBattle.Tuning.GuardianExperienceBelowOwnerLevel)
            {
                throw new InvalidDataException("The result experience distribution differs from the admitted battle.");
            }
            if (result.SuppressCharacterExperience != admittedBattle.Tuning.SuppressesCharacterExperience(admittedBattle.NativeSavedOptions))
            {
                throw new InvalidDataException("The result experience rule differs from the admitted native settings.");
            }
            if (admittedBattle.GuardianForceGrowth != result.GuardianForceGrowth ||
                result.SuppressGuardianSharedExperience != (admittedBattle.GuardianForceGrowth?.SuppressesSharedExperience(admittedBattle.NativeSavedOptions) == true))
            {
                throw new InvalidDataException("GF growth disagrees with the admitted battle's reward policy and saved options.");
            }
            party = ExpandedBattlePartyRows.ReadBoundRows(admittedBattle, sourceVitals);
        }
        else
        {
            byte[] reportedRows = result.Party.Select(member => member.Row).ToArray();
            if (ExpandedBattlePartyRows.IsSelectedParty(sourceVitals, reportedRows))
            {
                party = reportedRows;
            }
        }
        byte[] entryRows = party;
        (byte[] participatingRows, byte[] finalRows, int[] finalSlots) = ReadPartyOccupancy(result, sourceVitals, admittedBattle, entryRows);
        Dictionary<byte, int> visitingLevels = [];
        List<BattleTechnique>? participatingTechniques = result.TechniqueDebits.IsEmpty ? null : [];
        foreach (BattlePartyResult member in result.Party)
        {
            BattleCombatantDefinition? actor = admittedBattle?.Combatants.FirstOrDefault(actor => actor.IsPlayer && actor.MagicRecordId == member.Row) ?? admittedBattle?.PartyReplacementCandidates.GetValueOrDefault(member.Row);
            if (member.GaugeAfter.HasValue && actor?.GaugeRules is null)
            {
                throw new InvalidDataException("A gauge result requires a participant with matching rules.");
            }
            if (actor?.MagicPoints is { } pool)
            {
                if (member.MagicPointsAfter is not int remaining || (uint)remaining > pool.Maximum || member.HitPointsAfter > actor.MaximumHp)
                {
                    throw new InvalidDataException("A visiting party result exceeds the admitted HP or MP range.");
                }
                visitingLevels.Add(member.Row, actor.Level);
                participatingTechniques?.AddRange(actor.Techniques);
            }
            else if (member.MagicPointsAfter.HasValue)
            {
                throw new InvalidDataException("An MP result requires an admitted visiting caster.");
            }
        }
        if (!participatingRows.SequenceEqual(result.Party.Select(member => member.Row)))
        {
            throw new InvalidDataException($"Battle result party does not match its admitted character rows: recorded [{string.Join(",", result.Party.Select(member => $"{member.Row}:{member.CharacterId}"))}], current [{string.Join(",", participatingRows.Select(row => $"{row}:{sourceVitals.Records[row].CharacterId}"))}].");
        }
        if (participatingTechniques is not null)
        {
            _ = new TechniqueInventory(participatingTechniques).Restore(result.TechniqueDebits);
        }
        if (admittedBattle is not null && sourceVitals.AdditionalCombatParty is null)
        {
            sourceVitals = ExpandedBattlePartyRows.RecoverSelection(sourceVitals, entryRows);
        }
        party = finalRows;
        if (result.EnemyDefeats.Any(defeat => !currentEnemyRewards.ContainsKey(defeat.Slot) || defeat.KillerRow is byte row && !participatingRows.Contains(row)) || result.RemainingEnemyExperience.Any(enemy => !currentEnemyRewards.ContainsKey(enemy.Slot)))
        {
            throw new InvalidDataException("Battle defeat reward facts require their current formation and actual party credit owners.");
        }
        NativeCharacterVitals vitals = ApplyMagicSystemReceipt(result, sourceVitals.DeepCopy());
        NativeEconomy economy = sourceEconomy.DeepCopy();
        if (result.NativeGilChange is { } gil)
        {
            if (gil.Before.Gil != economy.Gil || gil.Before.PastGil != economy.PastGil)
            {
                throw new InvalidDataException("Battle Gil consumption disagrees with its canonical wallet balances.");
            }
            economy = economy with { Gil = gil.After.Gil, PastGil = gil.After.PastGil };
        }
        NativeCharacterVital[] records = vitals.Records.ToArray();
        foreach (BattlePartyResult member in result.Party)
        {
            NativeCharacterVital record = records[member.Row];
            if (record.CharacterId != member.CharacterId || record.HitPoints.Minimum != member.HitPointsBefore || record.HitPoints.Maximum != member.HitPointsBefore || record.Status != member.StatusBefore)
            {
                throw new InvalidDataException("Battle result HP/status effect operands disagree with their current canonical owner.");
            }
            NativeMagicStock[] stocks = record.MagicInventory.ToArray();
            foreach (BattleMagicChange change in result.MagicSystemReceipt is null ? member.MagicChanges : Array.Empty<BattleMagicChange>())
            {
                int slot = Array.FindIndex(stocks, stock => stock.SpellId == change.SpellId);
                int before = slot < 0 ? 0 : stocks[slot].Count;
                if (before != change.CountBefore)
                {
                    throw new InvalidDataException("Battle magic effect requires its observed pre-action stock.");
                }
                if (slot < 0)
                {
                    slot = Array.FindIndex(stocks, stock => stock.SpellId == 0 || stock.Count == 0);
                    if (slot < 0)
                    {
                        throw new InvalidDataException("Battle magic effect exceeds the native thirty-two stock slots.");
                    }
                }
                int after = before + change.Change;
                stocks[slot] = new NativeMagicStock(after == 0 ? (byte)0 : change.SpellId, checked((byte)after));
            }
            if (result.MagicSystemReceipt is null && member.MagicInventoryAfter is { } finalInventory)
            {
                BattleCombatant.ValidateMagicInventory(finalInventory);
                for (int spell = 1; spell < 64; spell++)
                {
                    if ((stocks.FirstOrDefault(stock => stock.SpellId == spell)?.Count ?? 0) != (finalInventory.FirstOrDefault(stock => stock.SpellId == spell)?.Count ?? 0))
                    {
                        throw new InvalidDataException("Battle physical magic inventory contradicts its observed stock changes.");
                    }
                }
                stocks = finalInventory.ToArray();
            }
            //486CD0 retains physical inventory positions and clears any of the twenty junctions whose spell is exhausted.
            byte[] junctions = record.Junction.MagicJunctions.ToArray();
            for (int slot = 0; slot < junctions.Length; slot++)
            {
                bool present = result.MagicSystemReceipt is null ? stocks.Any(stock => stock.SpellId == junctions[slot] && stock.Count > 0) : vitals.GetMagicCount(member.Row, junctions[slot]) > 0;
                if (!present && (slot != 19 || !vitals.MagicSystem.RequiresMemoriaFormat))
                {
                    junctions[slot] = 0;
                }
            }
            records[member.Row] = record with { HitPoints = new NativeHpWord(member.HitPointsAfter, member.HitPointsAfter), Status = member.StatusAfter, MagicInventory = stocks, Junction = record.Junction with { MagicJunctions = junctions } };
        }
        foreach (BattleEnemyDefeat defeat in result.EnemyDefeats.Where(defeat => defeat.Credit == BattleDefeatCredit.Character))
        {
            byte row = defeat.KillerRow!.Value;
            records[row] = records[row] with { KillCount = unchecked((ushort)(records[row].KillCount + 1)) };
        }
        NativeItemStock[] items = economy.Items.ToArray();
        foreach (BattleItemConsumption consumption in result.ItemConsumptions)
        {
            int slot = Array.FindIndex(items, stock => stock.ItemId == consumption.ItemId);
            if (slot < 0 || items[slot].Count != consumption.CountBefore)
            {
                throw new InvalidDataException("Battle item consumption requires its observed pre-action stock.");
            }
            byte remaining = checked((byte)(consumption.CountBefore - consumption.Consumed));
            items[slot] = remaining == 0 ? new NativeItemStock(0, 0) : items[slot] with { Count = remaining };
        }
        if (result.NativeItemInventoryAfter is { } finalItems)
        {
            BattleSession.ValidateNativeItemInventory(finalItems);
            if (finalItems.Length > items.Length)
            {
                throw new InvalidDataException("Battle result inventory exceeds the selected saved inventory layout.");
            }
            NativeItemStock[] settledItems = items.ToArray();
            finalItems.CopyTo(settledItems, 0);
            BattleSession.ValidateNativeItemInventory(settledItems);
            foreach (NativeItemStock before in economy.Items.Where(stock => stock.ItemId != 0))
            {
                int after = settledItems.FirstOrDefault(stock => stock.ItemId == before.ItemId)?.Count ?? 0;
                int consumed = result.ItemConsumptions.FirstOrDefault(consumption => consumption.ItemId == before.ItemId)?.Consumed ?? 0;
                if (after < before.Count ? before.Count - after != consumed : consumed != 0)
                {
                    throw new InvalidDataException("Battle physical item inventory contradicts its observed net consumptions.");
                }
            }
            items = settledItems;
        }
        foreach (BattleGuardianForceCompatibilityChange change in result.GuardianForceCompatibilityChanges)
        {
            if (records[change.Row].GuardianForceCompatibility is not { } before || !before.SequenceEqual(change.Before))
            {
                throw new InvalidDataException("Battle GF compatibility change disagrees with its canonical saved owner.");
            }
            records[change.Row] = records[change.Row] with { GuardianForceCompatibility = change.After.ToArray() };
        }
        vitals = vitals with { Records = ApplyNativeGrowthChanges(result, ApplyNativeDeathCounts(result, records)) };
        foreach (BattlePartyOccupancyChange change in result.PartyOccupancyChanges)
        {
            vitals = change.ApplySavedBinding(vitals);
        }
        foreach (byte id in result.NativeScriptEffects.AcquiredGuardianForces)
        {
            vitals = vitals.AcquireGuardianForce(id);
        }
        NativeGuardianForceVital[] guardianForces = vitals.GuardianForces.ToArray();
        foreach (BattleGuardianForceChange change in result.GuardianForceChanges)
        {
            NativeGuardianForceVital gf = guardianForces[change.Id];
            ushort maximum = vitals.Definitions.GuardianForceMaximum(change.Id, gf);
            if (gf.HitPoints != change.HitPointsBefore || change.HitPointsAfter > Math.Max(gf.HitPoints, maximum) || (gf.Flags & 1) == 0)
            {
                throw new InvalidDataException("Battle GF HP change disagrees with its canonical saved owner.");
            }
            guardianForces[change.Id] = gf with { HitPoints = change.HitPointsAfter };
        }
        ApplyNativeGuardianForceCounters(result, guardianForces);
        vitals = vitals with { GuardianForces = guardianForces };
        NativeCharacterVitals rewardSourceVitals = vitals;
        BattleExperienceAwards experience = new(new Dictionary<byte, ushort>(), new Dictionary<byte, ushort>());
        BattleLootOwners loot = new(economy with { Items = items }, ApplyNativeCardChange(result, sourceCards), [], []);
        if (result.Outcome is BattleOutcome.Victory or BattleOutcome.Escaped && result.RewardPolicy == BattleRewardPolicy.NativeCombat)
        {
            experience = NativeBattleRewardDistribution.ExperienceForParticipatingParty(result.EnemyDefeats, vitals, currentEnemyRewards, noExperience, result.RemainingEnemyExperience, result.Tuning, party, participatingRows, newGamePlusRewards, result.GuardianForceGrowth, result.SuppressGuardianSharedExperience, result.SuppressCharacterExperience, finalSlots, visitingLevels);
            var residentExperience = experience.Characters.Where(pair => !visitingLevels.ContainsKey(pair.Key)).ToDictionary();
            vitals = vitals.AwardBattleExperience(residentExperience, experience.GuardianForces, experienceDefinition, [.. party, .. experience.ReserveRows], result.Tuning.PermanentStatIncrement);
            loot = NativeBattleRewardDistribution.Loot(result.EnemyDefeats, currentEnemyRewards, loot.Economy, loot.Cards, result.NativeRewardItems, itemOrderAliases, admittedBattle);
            List<byte> grantedCards = [.. loot.CardsGranted];
            foreach (byte id in result.NativeScriptEffects.Cards)
            {
                NativeCardInventory cards = loot.Cards ?? throw new InvalidDataException("Native scripted card acquisition requires its saved inventory owner.");
                NativeCardInventory next = cards.Acquire(id, out int accepted);
                if (accepted == 0)
                {
                    grantedCards.Add(id);
                }
                loot = loot with { Cards = next, Offers = [.. loot.Offers, new BattleRewardOffer(true, id, 1, accepted == 0)] };
            }
            loot = loot with { CardsGranted = grantedCards.ToArray() };
        }
        int[] eligible = result.Outcome is BattleOutcome.Victory or BattleOutcome.Escaped && !result.DebugVictory ? EligibleGuardianForces(vitals, party.Where(row => !visitingLevels.ContainsKey(row)).ToArray(), result.RewardPolicy == BattleRewardPolicy.NativeCombat && result.Tuning.GuardianExperienceBelowOwnerLevel) : [];
        if (!eligible.Order().SequenceEqual(result.RewardEligibleGuardianForceIds.Order()))
        {
            throw new InvalidDataException("Observed GF reward eligibility disagrees with the current canonical junction/HP owners.");
        }
        Dictionary<int, ushort> abilityPoints = [];
        ushort abilityPointsNotice = 0;
        ushort visitingPoints = 0;
        if (eligible.Length > 0 || visitingLevels.Count != 0 && !result.DebugVictory && result.Outcome is (BattleOutcome.Victory or BattleOutcome.Escaped))
        {
            int subtotal = 0;
            foreach (int slot in result.RewardPolicy == BattleRewardPolicy.NativeCombat ? result.EnemyDefeats.Select(defeat => defeat.Slot) : result.DefeatedEnemySlots)
            {
                if (!currentEnemyAbilityPoints.TryGetValue(slot, out int amount) || amount is < 0 or > 255)
                {
                    throw new InvalidDataException("Battle rewards require each defeated enemy's current original AP record.");
                }
                subtotal = newGamePlusRewards is null ? unchecked((ushort)(subtotal + amount)) : checked(subtotal + amount);
            }
            ushort points = newGamePlusRewards?.ScaleAbilityPoints(subtotal) ?? checked((ushort)Math.Min(ushort.MaxValue, (long)subtotal * result.Tuning.ApMultiplier));
            if (visitingLevels.Count != 0)
            {
                visitingPoints = points;
                abilityPointsNotice = points;
            }
            bool nativePoints = newGamePlusRewards is null && result.Tuning.ApMultiplier == 1;
            foreach (int id in eligible)
            {
                NativeGuardianForceVital guardian = vitals.GuardianForces[id];
                GuardianForceGrowthRule? growth = result.GuardianForceGrowth?.AppliesTo(guardian) == true ? result.GuardianForceGrowth : null;
                ushort awarded = growth?.ScaleAbilityPoints(points, nativePoints) ?? points;
                if (awarded != 0 && vitals.GuardianForceAbilities(id).Any(ability => !ability.Learned && ability.Ability == guardian.Learning))
                {
                    abilityPointsNotice = nativePoints ? growth?.DisplayNativeAbilityPoints(points, awarded) ?? unchecked((byte)points) : points;
                }
                vitals = vitals.AwardGuardianForceAbilityPoints(id, awarded);
                abilityPoints[id] = awarded;
            }
        }
        if (vitals.MagicSystem.RequiresMemoriaFormat)
        {
            vitals = MagicJunctionPolicy.Reconcile(vitals, out _);
        }
        if (result.Outcome == BattleOutcome.Victory && !result.DebugVictory)
        {
            vitals = MagicCastingService.RecoverVictory(vitals, result.Encounter.OccurrenceId);
        }
        if (visitingLevels.Count != 0)
        {
            NativeCharacterVital[] settled = vitals.Records.ToArray();
            foreach (byte row in visitingLevels.Keys)
            {
                settled[row] = sourceVitals.Records[row];
            }
            vitals = vitals with { Records = settled };
        }
        BattleGuardianForceRewardPresentation[] guardianGrowth = NativeBattleResultPresentation.BuildGuardianForces(rewardSourceVitals, vitals);
        NativeRefinementUnlockRule? unlockRule = admittedBattle?.RefinementUnlockNotification;
        BattleRefinementUnlock[] refinementUnlocks = unlockRule is not null && guardianGrowth.Any(growth => growth.FinalLevel > growth.PreviousLevel)
            ? (refinement ?? throw new InvalidDataException("Refinement results require the selected recipe definitions.")).BattleUnlocks(rewardSourceVitals, vitals, unlockRule)
            : [];
        BattleRewardSummary rewards = new(experience.Characters, experience.GuardianForces, abilityPoints, loot.ItemsGranted, loot.CardsGranted)
        {
            AbilityPointsNotice = abilityPointsNotice,
            VisitorAbilityPoints = visitingPoints,
            LootOffers = NativeBattleResultPresentation.GroupLootOffers(loot.Offers),
            ReserveExperienceRows = experience.ReserveRows,
            CharacterGrowth = NativeBattleResultPresentation.BuildCharacters(rewardSourceVitals, vitals, [.. party.Where(row => !visitingLevels.ContainsKey(row)), .. experience.ReserveRows]),
            GuardianForceGrowth = guardianGrowth,
            RefinementUnlocks = refinementUnlocks,
            RefinementUnlockTemplate = refinementUnlocks.Length == 0 ? null : unlockRule!.Template
        };
        return new BattleResultOwners(vitals.RebuildParty(), loot.Economy, loot.Cards, rewards) { GrantedDrops = loot.GrantedDrops };
    }

    public static int[] EligibleGuardianForces(NativeCharacterVitals vitals, IReadOnlyList<byte>? battleRows = null, bool includeDefeatedGuardians = false)
    {
        // Native494D40 includes an active actor when KO is clear OR Petrify is clear. Each living junctioned GF gets full AP.
        return (battleRows ?? vitals.CombatParty).Where(row => row != 255 && ((vitals.Records[row].Status & 1) == 0 || (vitals.Records[row].Status & 4) == 0)).SelectMany(row => vitals.Records[row].Junction.GuardianForceAssignments).Distinct().Where(id => vitals.IsGuardianAvailable(id) && (includeDefeatedGuardians || vitals.GuardianForces[id].HitPoints > 0)).Order().ToArray();
    }
}
