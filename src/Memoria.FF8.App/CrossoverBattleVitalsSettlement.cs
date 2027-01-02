using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using System.Collections.Immutable;

namespace Memoria.FF8;

internal sealed record CrossoverBattleSettlementHost(Ff7Session Session, GameplaySaveComponentDocument Origin, Func<GameplaySaveComponentDocument, CombinedSessionSave, Action> PrepareGuest, Action ValidateGuest);
internal sealed record CrossoverBattleVitalsSettlementResult(CombinedSessionSave Save, Ff7GuestBattleSettlementReceipt Receipt);
internal sealed record CrossoverGuestItemSettlement(Guid EncounterId, CrossoverGuestItemInventory Inventory, NativeCrtRandomState? OriginCrtRandom, NativeCrtRandomState CrtRandom);
internal sealed record CrossoverGuestMagicSettlement(CrossoverBattleRoster Roster, CrossoverBattleStockSnapshot Stock, NativeCrtRandomState? OriginCrtRandom, NativeCrtRandomState CrtRandom, ImmutableArray<CrossoverGuestCommittedSpell> Costs, bool LegacyBattleMaskContinuation = false, CrossoverGuestDrawPolicy? DrawPolicy = null);
internal sealed record CrossoverGuestCrtSettlement(NativeCrtRandomState? Origin, NativeCrtRandomState Current);

/// <summary>Prepares source progression and commits it with one native encounter result.</summary>
internal static class CrossoverBattleVitalsSettlement
{
    internal static GameplaySaveComponentDocument ApplyLimitLearning(GameplaySaveComponentDocument original, GameplaySaveComponentDocument updated, CrossoverGuestLimitLearningSettlement limits, Guid encounter, IReadOnlyCollection<int> characters)
    {
        if (!limits.HasChanges)
        {
            return updated;
        }
        limits.Validate(encounter);
        if (limits.ShotSetMask != 0 && (!HasAssignedFamily(BattleLimitFamily.Shot) || original.Progression?.Collections.ShotAvailability != limits.ShotBefore) || limits.SlotsSetMask != 0 && (!HasAssignedFamily(BattleLimitFamily.Slot) || original.Limits.SpecialMagicFlags != limits.SlotsBefore))
        {
            throw new InvalidDataException("Source Limit learning settlement contradicts its original save or the admitted Limit families.");
        }
        if (limits.ShotSetMask != 0)
        {
            updated = updated with { Progression = updated.Progression! with { Collections = updated.Progression!.Collections with { ShotAvailability = (byte)(limits.ShotBefore!.Value | limits.ShotSetMask) } } };
        }
        if (limits.SlotsSetMask != 0)
        {
            updated = updated with { Limits = updated.Limits with { SpecialMagicFlags = (byte)(limits.SlotsBefore!.Value | limits.SlotsSetMask) } };
        }
        return updated;

        bool HasAssignedFamily(BattleLimitFamily family)
        {
            return characters.Any(character => BattleLimitFamilyRules.HasAssignment(original.BattleLoadouts, character, family));
        }
    }

    internal static GameplaySaveComponentDocument ApplyDrawDiscoveries(GameplaySaveComponentDocument source, ImmutableArray<byte> spells)
    {
        if (spells.IsDefaultOrEmpty || source.Progression is not { Collections.KnownMagic: { } known } progression)
        {
            return source;
        }
        NativeKnownMagic discoveries = new(NativeInputConfiguration.OriginalInitHash, known);
        foreach (byte spell in spells)
        {
            discoveries = discoveries.Add(spell);
        }
        return source with { Progression = progression with { Collections = progression.Collections with { KnownMagic = discoveries.Words } } };
    }

    public static Ff7BattleGuestVitalsBinding ReadBinding(CombinedSessionSave source, CrossoverBattleRoster roster, NativeCharacterVitals installed, BattleAssets assets)
    {
        ValidateOpeningBinding(source, roster);
        GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(source);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(installed);
        return PrepareBindings(roster, Hash(source.Ff8Payload!), document, vitals, assets).Single().Binding;
    }

    internal static (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit)[] PrepareBindings(CombinedSessionSave source, CrossoverBattleRoster roster, GameplaySaveComponentDocument document, NativeCharacterVitals vitals, BattleAssets assets)
    {
        ValidateOpeningBinding(source, roster);
        return PrepareBindings(roster, Hash(source.Ff8Payload!), document, vitals, assets);
    }

    private static void ValidateOpeningBinding(CombinedSessionSave source, CrossoverBattleRoster roster)
    {
        source.Validate();
        roster.Validate();
        if (source is not { ActiveGame: SessionGame.Ff7, Ff7.Battle: { } host } || host.RequestId != roster.HostRequestId || host.FormationId != roster.HostFormationId)
        {
            throw new InvalidDataException("Guest vitals require the exact suspended FFVIII payload and matching host battle occurrence.");
        }
    }

    private static (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit)[] PrepareBindings(CrossoverBattleRoster roster, string sourceHash, GameplaySaveComponentDocument document, NativeCharacterVitals vitals, BattleAssets assets)
    {
        return PrepareBindings(roster.EncounterId, roster.Guests.OrderBy(guest => guest.HostSlot).Select(guest => new CrossoverBattleBinding(guest.HostSlot, guest.Story.NativeId, guest.Combat.NativeId)), sourceHash, document, vitals, assets);
    }

    internal static (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit)[] PrepareBindings(Guid encounter, IEnumerable<CrossoverBattleBinding> guests, string sourceHash, GameplaySaveComponentDocument document, NativeCharacterVitals vitals, BattleAssets assets)
    {
        return guests.Select(guest => ReadBinding(encounter, guest, sourceHash, document, vitals, assets)).ToArray();
    }

    private static (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit) ReadBinding(Guid encounter, CrossoverBattleBinding guest, string sourceHash, GameplaySaveComponentDocument document, NativeCharacterVitals vitals, BattleAssets assets)
    {
        int character = guest.GuestCharacter;
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(vitals, assets, character, source: document);
        Ff7BattleGuestProjection projection = CrossoverGuestHostActions.Projection(kit);
        ushort initialHp = Math.Min(kit.HitPoints, projection.MaximumHp);
        Ff7BattleGuestVitalsBinding binding = new(encounter, sourceHash, guest.HostSlot, guest.StoryCharacter, character, kit.RecordRow, initialHp, projection.MaximumHp, projection.Level, projection.Luck, projection.Defense, projection.MagicDefense)
        {
            OriginStatuses = kit.Statuses.Saved,
            OriginBattleStatuses = kit.Statuses.Battle,
            ChronoGuard = vitals.HasActiveGuardianGuard(EngineGuardianAbilities.ChronoGuard),
            DeathGuard = vitals.HasActiveGuardianGuard(EngineGuardianAbilities.DeathGuard),
            AutoRegen = vitals.HasEquippedPassive(kit.RecordRow, EngineGuardianAbilities.AutoRegen),
            AutoRevive = vitals.HasEquippedPassive(kit.RecordRow, EngineGuardianAbilities.AutoRevive),
            MaximumHpWeapon = kit.MaximumHpWeapon,
            OriginName = CrossoverGuestFieldVitals.ReadGuestName(document, character)
        };
        return (binding, kit);
    }

    public static CrossoverBattleVitalsSettlementResult PrepareVictory(CombinedSessionSave source, Ff7Installation installation, GameAssets game, Ff7GuestBattleSettlementReceipt? completed = null, CrossoverGunbladeHostSnapshot? presentation = null)
    {
        if (source.Ff7?.Battle is { Outcome: not Ff7BattleOutcome.Victory })
        {
            throw new InvalidOperationException("Victory settlement requires a victory result.");
        }
        return PrepareResult(source, installation, game, completed, presentation);
    }

    public static CrossoverBattleVitalsSettlementResult PrepareResult(CombinedSessionSave source, Ff7Installation installation, GameAssets game, Ff7GuestBattleSettlementReceipt? completed = null, CrossoverGunbladeHostSnapshot? presentation = null, CrossoverGuestMagicSettlement? magic = null, CrossoverGuestItemSettlement? items = null, CrossoverGuestCrtSettlement? crt = null, CrossoverGuestLimitLearningSettlement? limits = null)
        => PrepareResult(source, installation, game, presentation is null ? [] : [presentation], completed, magic, items, crt, limits);

    public static CrossoverBattleVitalsSettlementResult PrepareResult(CombinedSessionSave source, Ff7Installation installation, GameAssets game, IReadOnlyList<CrossoverGunbladeHostSnapshot> presentations, Ff7GuestBattleSettlementReceipt? completed = null, CrossoverGuestMagicSettlement? magic = null, CrossoverGuestItemSettlement? items = null, CrossoverGuestCrtSettlement? crt = null, CrossoverGuestLimitLearningSettlement? limits = null, CrossoverBattleSettlementHost? live = null, ImmutableArray<byte> knownDrawMagic = default, CrossoverMixedBattleProfile? profile = null, CrossoverGuestGuardianProgress? guardians = null, NativeBattleGil? miniMogGil = null)
    {
        source.Validate();
        if (source is not { ActiveGame: SessionGame.Ff7, Ff7: { } host, Ff8Payload: { Length: > 0 } payload })
        {
            throw new InvalidDataException("Guest settlement requires the complete active FFVII and suspended FFVIII save payloads.");
        }
        IReadOnlyList<Ff7BattleGuestSlotState> slots = host.Battle?.GetGuestSlotStates() ?? [];
        Ff7BattleGuestVitalsBinding[] bindings = slots.Select(slot => slot.Binding).ToArray();
        Ff7BattleGuestVitalsBinding? first = bindings.FirstOrDefault();
        string sourceHash = Hash(payload);
        completed ??= host.Battle is null ? source.GuestBattleSettlements?.LastOrDefault() : source.GuestBattleSettlements?.SingleOrDefault(receipt => receipt.EncounterId == first?.EncounterId);
        if (completed is not null)
        {
            if (host.Battle is not null && (completed.Outcome != Ff7BattleOutcome.Defeat || completed.EncounterId != first?.EncounterId)
                || source.GuestBattleSettlements?.Any(receipt => SameReceipt(receipt, completed)) != true || sourceHash != completed.SettledFf8Hash
                || completed.GetGuests().Any(guest => CharacterHash(host.Progress, guest.StoryCharacter) != guest.DormantCharacterHash))
            {
                throw new InvalidDataException("The completed guest settlement receipt does not belong to this combined continuation.");
            }
            return new(source, completed);
        }
        if (host.Battle is not { Outcome: not Ff7BattleOutcome.Fighting } battle || first is null || bindings.Any(binding => binding.EncounterId != first.EncounterId || binding.SourcePayloadSha256 != sourceHash)
            || source.GuestBattleSettlements?.Any(receipt => receipt.EncounterId == first.EncounterId) == true || host.Progress.CompletedBattles.Any(receipt => receipt.FieldGeneration == host.FieldGeneration && receipt.RequestId == battle.RequestId))
        {
            throw new InvalidOperationException("Guest settlement requires the unsettled terminal host and its exact suspended source payload.");
        }
        GameplaySaveComponentDocument document = live?.Origin ?? CrossoverSaveAdapter.ReadFf8(source);
        if ((battle.GuestAttackUsed || battle.GuestPresentationAttached) != (presentations.Count > 0) || presentations.Count > 0 && presentations.Count != bindings.Length)
        {
            throw new InvalidDataException("Guest settlement requires the native presentation result exactly when the host executed a guest attack.");
        }
        NativeCharacterVitals installed = profile?.ReadInstalled(game) ?? game.ReadNewGameCharacterVitals();
        NativeCharacterVitals original = document.RestoreCharacterVitals(installed);
        foreach (Ff7BattleGuestVitalsBinding binding in bindings)
        {
            ValidateOrigin(original, binding, document.BattleLoadouts);
        }
        NativeCharacterVitals finalStock = original;
        if (magic is not null)
        {
            if (magic.Roster.EncounterId != first.EncounterId || magic.Roster.HostRequestId != battle.RequestId || magic.Roster.HostFormationId != battle.FormationId || magic.Roster.Guests.Count() != bindings.Length
                || bindings.Any(binding => !magic.Roster.Guests.Any(guest => guest.HostSlot == binding.HostSlot && guest.Story.NativeId == binding.StoryCharacter && guest.Combat.NativeId == binding.OriginCharacter))
                || document.Progression?.Clocks.CrtRandom != magic.OriginCrtRandom)
            {
                throw new InvalidDataException("Guest magic settlement has a different encounter or original visual RNG owner.");
            }
            NativeBattleExperienceDefinition? passives = magic.DrawPolicy?.Rules is { StockPreservingPassiveMask: not 0 } ? game.ReadNativeBattleExperienceDefinition() : null;
            finalStock = RestoreCommittedStock(magic, original, bindings.Select(binding => binding.OriginRow).ToArray(), passives);
        }
        if (guardians is not null)
        {
            finalStock = guardians.Apply(finalStock, bindings.Select(binding => binding.OriginRow).ToArray());
        }
        GameplayTuning monsterTuning = profile?.RewardTuning ?? document.Progression?.Rules.Preferences.Tuning ?? new();
        NativeCharacterVitals grown = CrossoverGuestMonsterSettlement.ApplyMealGrowth(finalStock, battle.GuestMonsterDefeats ?? [], bindings, () => BattleAssets.ReadNativeDevourEffects(game.Resources), monsterTuning);
        GameplaySaveCharacters characters = document.Characters;
        if (magic is not null || guardians is not null || !ReferenceEquals(grown, finalStock))
        {
            finalStock = grown;
            GameplaySaveCharacters projected = GameplaySaveCharacters.Capture(finalStock);
            characters = characters with
            {
                Records = projected.Records,
                Magic = magic is null ? characters.Magic : projected.Magic,
                GuardianForces = guardians is null ? characters.GuardianForces : projected.GuardianForces,
                AdditionalGuardianForces = projected.AdditionalGuardianForces
            };
        }
        NativeCharacterVital[] rows = (NativeCharacterVital[])characters.Records.Clone();
        List<Ff7GuestBattleSettlementCharacter> guests = [];
        foreach (Ff7BattleGuestSlotState slot in slots)
        {
            Ff7BattleGuestVitalsBinding binding = slot.Binding;
            int row = binding.OriginRow;
            Ff7BattleActorState participant = battle.Actors.Single(actor => actor.Actor.Slot == binding.HostSlot && actor.Identity == binding.StoryCharacter);
            Ff7BattleActorState actor = Ff7BattleSession.SettledActor(battle, participant);
            Ff7BattleAiActor projected = actor.Actor;
            ushort maximumHp = CrossoverGuestRecord.MaximumHitPoints(finalStock, row, binding.OriginCharacter, binding.MaximumHpWeapon);
            ushort hp = checked((ushort)projected.HitPoints);
            if (maximumHp != (slot.Projection?.MaximumHp ?? binding.MaximumHp) || projected.MaxHitPoints != maximumHp || hp > maximumHp || (projected.Statuses & ~Ff7GuestBattleStatuses.SupportedBattleStatuses) != 0 || (hp == 0) != ((projected.Statuses & 1) != 0))
            {
                throw new InvalidDataException("Guest settlement requires consistent HP and supported battle statuses for every admitted slot.");
            }
            NativeCharacterVital character = rows[row];
            rows[row] = character with
            {
                HitPoints = new(hp, hp),
                Status = Ff7BattleSession.ProjectOriginSavedStatuses(actor, binding.OriginStatuses),
                KillCount = unchecked((ushort)(character.KillCount + slot.KillsObserved)),
                DeathCount = character.DeathCount is ushort deaths ? unchecked((ushort)(deaths + slot.DeathsObserved)) : null
            };
            Ff7CharacterState storyCharacter = host.Progress.Characters.Single(character => character.Id == binding.StoryCharacter);
            string dormantHash = ExpectedCharacterHash(storyCharacter, projected, publishHostVitals: !actor.RemovedFromParty && (battle.Outcome != Ff7BattleOutcome.Defeat || battle.RequestMode != 0));
            guests.Add(new(binding.StoryCharacter, row, hp, dormantHash));
        }
        GameplaySaveComponentDocument updated = ApplyDrawDiscoveries(document with { Characters = characters with { Records = rows } }, knownDrawMagic);
        if (magic is not null)
        {
            updated = updated with { Progression = updated.Progression! with { Clocks = updated.Progression!.Clocks with { CrtRandom = magic.CrtRandom } } };
        }
        if (items is not null)
        {
            if (items.EncounterId != first.EncounterId || document.Progression?.Clocks.CrtRandom != items.OriginCrtRandom || magic is not null && magic.CrtRandom != items.CrtRandom)
            {
                throw new InvalidDataException("Guest item settlement has a different encounter or original visual RNG owner.");
            }
            CrossoverGuestItemInventory inventory = items.Inventory.Restore(document.Economy, battle.RequestId, bindings.Select(binding => binding.HostSlot).ToArray(), battle.Tick, document.Progression?.Collections.ChocoboRewards);
            if (inventory.AllPending.Any())
            {
                throw new InvalidDataException("Guest item settlement requires every reservation to be spent or refunded.");
            }
            updated = updated with { Economy = document.Economy with { Items = inventory.Slots }, Progression = updated.Progression! with { Clocks = updated.Progression!.Clocks with { CrtRandom = items.CrtRandom } } };
            if (inventory.PhoenixUnlockedByPinion)
            {
                GameplaySaveProgression itemProgress = updated.Progression!;
                GameplaySaveBattleFlags flags = itemProgress.Story.BattleFlags is { KnownMask: null } saved ? saved : throw new InvalidDataException("A spent Phoenix Pinion requires the complete saved FFVIII battle flags.");
                byte unlocked = NativeSavedBattleFlags.ApplyBattleEffects(flags.Value, 4, 0);
                updated = updated with { Progression = itemProgress with { Story = itemProgress.Story with { BattleFlags = flags with { Value = unlocked } } } };
            }
            if (inventory.SearchLedger is { } rewards)
            {
                updated = updated with { Progression = updated.Progression! with { Collections = updated.Progression!.Collections with { ChocoboRewards = rewards } } };
            }
        }
        if (miniMogGil is { } gil)
        {
            GameplaySaveEconomy entry = document.Economy;
            if (gil.Gil > entry.Gil || gil.PastGil > entry.PastGil || (original.DreamEnabled ? gil.Gil != entry.Gil : gil.PastGil != entry.PastGil))
            {
                throw new InvalidDataException("Guest MiniMog cannot publish a debit to a different story wallet.");
            }
            updated = updated with { Economy = updated.Economy with { Gil = gil.Gil, PastGil = gil.PastGil } };
        }
        if (presentations.Count > 0)
        {
            NativeGlobalRandomState globalRandom = ReadPresentationRandom(presentations, bindings, battle.Tick, document.Progression?.Clocks.GlobalRandom);
            updated = updated with { Progression = updated.Progression! with { Clocks = updated.Progression!.Clocks with { GlobalRandom = globalRandom } } };
        }
        if (crt is not null)
        {
            if (presentations.Count == 0 || magic is not null || items is not null || document.Progression is not { } progression || progression.Clocks.CrtRandom != crt.Origin)
            {
                throw new InvalidDataException("Guest attack CRT settlement requires its exact source and completed presentation.");
            }
            updated = updated with { Progression = updated.Progression! with { Clocks = updated.Progression!.Clocks with { CrtRandom = crt.Current } } };
        }
        if (limits is not null)
        {
            updated = ApplyLimitLearning(document, updated, limits, first.EncounterId, bindings.Select(binding => binding.OriginCharacter).ToArray());
        }
        using Ff7Session? restored = live is null ? Ff7Session.Restore(installation, host) : null;
        Ff7Session owner = live?.Session ?? restored!;
        if (owner.Battle is not { } native || native.RequestId != battle.RequestId || native.Outcome != battle.Outcome || native.Tick != battle.Tick || !native.GuestVitalsBindings.SequenceEqual(bindings) || live is not null && !ReferenceEquals(live.Session.Progress, host.Progress))
        {
            throw new InvalidOperationException("The terminal encounter or its source progress changed before guest settlement.");
        }
        Ff7Session.PreparedBattleResult nativeResult = owner.PrepareBattleResult(native);
        bool returnsAfterDefeat = native.ReturnsAfterDefeat;
        bool rewardsSuppressed = native.RewardsSuppressed;
        Ff7BattleReward? victoryReward = battle.Outcome == Ff7BattleOutcome.Victory && !rewardsSuppressed
            ? nativeResult.Progress.CompletedBattles.Single(receipt => receipt.FieldGeneration == host.FieldGeneration && receipt.RequestId == battle.RequestId).Reward
            : null;
        if (updated.Progression is { Collections.Cards: { } cards } progress && (victoryReward?.DroppedMonsterCards is { Length: > 0 } || native.GuestMonsterDefeats.Any(defeat => defeat.Card is not null)))
        {
            cards = CrossoverGuestMonsterSettlement.ReceiveCards(cards, native.GuestMonsterDefeats, victoryReward?.DroppedMonsterCards, out _);
            updated = updated with { Progression = progress with { Collections = progress.Collections with { Cards = cards } } };
        }
        if (victoryReward is { } reward)
        {
            NativeCharacterVitals rewarded = updated.RestoreCharacterVitals(installed);
            if (bindings.Any(binding => binding.MaximumHpWeapon.HasValue))
            {
                rewarded = rewarded with { ReadMaximumHpWeapon = ReadEncounterMaximumHpWeapon };
            }
            byte[] guestParty = bindings.Select(binding => checked((byte)binding.OriginRow)).ToArray();
            GameplayTuning tuning = profile?.RewardTuning ?? document.Progression?.Rules.Preferences.Tuning ?? new();
            CrossoverGuestExperience? conversion = CrossoverGuestExperience.Create(profile?.ExperienceCurve, native, source.GuestExperienceRemainders);
            CrossoverGuardianExperience? guardianConversion = CrossoverGuardianExperience.Create(profile?.GuardianExperienceCurve, native, source.GuardianExperienceRemainders, source.AdditionalGuardianExperienceRemainders);
            CrossoverGuestBattleRewards rewards = CrossoverGuestBattleRewards.Project(reward, rewardsSuppressed, document, tuning, rewarded, guestParty, profile?.RewardGrowth?.Rule, conversion, guardianConversion);
            if (rewards.ExperienceRemainders is { } remainders)
            {
                source = source with { GuestExperienceRemainders = remainders.IsEmpty ? null : remainders };
            }
            if (rewards.GuardianExperienceRemainders is { } guardianRemainders)
            {
                source = source with { GuardianExperienceRemainders = guardianRemainders.IsEmpty ? null : guardianRemainders };
            }
            if (rewards.AdditionalGuardianExperienceRemainders is { } additionalRemainders)
            {
                source = source with { AdditionalGuardianExperienceRemainders = additionalRemainders.IsEmpty ? null : additionalRemainders };
            }
            rewarded = rewards.Apply(rewarded, game, guestParty, tuning.PermanentStatIncrement);
            if (rewarded.MagicSystem.HistoriesInitialized)
            {
                rewarded = MagicCastingService.RecoverVictory(rewarded, $"mixed:{first.EncounterId:N}");
            }
            // Native reward helpers rebuild the suspended party, which can include nonparticipants.
            for (int row = 0; row < rewarded.Records.Length; row++)
            {
                NativeHpWord previousHp = updated.Characters.Records[row].HitPoints;
                if (!guestParty.Contains(checked((byte)row)) && rewarded.Records[row].HitPoints != previousHp)
                {
                    rewarded.Records[row] = rewarded.Records[row] with { HitPoints = previousHp };
                }
            }
            updated = updated with { Characters = GameplaySaveCharacters.Capture(rewarded) };
        }
        using MemoryStream ff8 = new();
        GameplaySaveCodec.Write(ff8, updated);
        byte[] settledPayload = ff8.ToArray();
        if (guests.Any(guest => CharacterHash(nativeResult.Progress, guest.StoryCharacter) != guest.DormantCharacterHash))
        {
            throw new InvalidDataException("Guest settlement changed the dormant FFVII story character record.");
        }
        Ff7GuestBattleSettlementCharacter primary = guests[0];
        Ff7GuestBattleSettlementReceipt receipt = new(first.EncounterId, host.FieldGeneration, battle.RequestId, battle.FormationId, primary.StoryCharacter, primary.OriginRow, sourceHash, Hash(settledPayload), primary.SettledHp, primary.DormantCharacterHash)
        {
            Outcome = battle.Outcome,
            AdditionalGuests = guests.Count > 1 ? guests.Skip(1).ToArray() : null
        };
        CombinedSessionSave prepared = source with { Ff8Payload = settledPayload, MixedBattlePayload = battle.Outcome == Ff7BattleOutcome.Defeat && !returnsAfterDefeat ? source.MixedBattlePayload : null, GuestBattleSettlements = [.. source.GuestBattleSettlements ?? [], receipt] };
        Action? publish = live?.PrepareGuest(updated, prepared);
        nativeResult.Commit(publish, live?.ValidateGuest);
        CombinedSessionSave settled = prepared with { Ff7 = owner.Capture() with { AudioPresentation = host.AudioPresentation } };
        settled.Validate();
        return new(settled, receipt);

        byte? ReadEncounterMaximumHpWeapon(int row, byte _)
        {
            foreach (Ff7BattleGuestVitalsBinding binding in bindings)
            {
                if (binding.OriginRow == row)
                {
                    return binding.MaximumHpWeapon;
                }
            }
            return null;
        }
    }

    private static string CharacterHash(Ff7Progress progress, int storyCharacter)
        => Hash(JsonSerializer.SerializeToUtf8Bytes(progress.Characters.Single(character => character.Id == storyCharacter)));

    internal static string ExpectedCharacterHash(Ff7CharacterState original, Ff7BattleAiActor actor, bool publishHostVitals = true)
        => Hash(JsonSerializer.SerializeToUtf8Bytes(publishHostVitals ? Ff7NativeBattlePartyRecord.ProjectStatusesAndRow(original, actor) : original));

    private static string Hash(byte[] payload) => Convert.ToHexString(SHA256.HashData(payload));

    private static bool SameReceipt(Ff7GuestBattleSettlementReceipt left, Ff7GuestBattleSettlementReceipt right)
        => left with { AdditionalGuests = null } == right with { AdditionalGuests = null } && left.GetGuests().SequenceEqual(right.GetGuests());

    private static void ValidateOrigin(NativeCharacterVitals original, Ff7BattleGuestVitalsBinding binding, BattleLoadoutOverrides? loadouts)
    {
        int row = binding.OriginRow;
        if (!CrossoverGuestRecord.OwnsBattleRow(original, row, binding.OriginCharacter))
        {
            throw new InvalidDataException("The suspended FFVIII character record no longer belongs to the admitted guest.");
        }
        NativeCharacterVital record = original.Records[row];
        if (record.HitPoints.Minimum != record.HitPoints.Maximum || Math.Min(record.HitPoints.Minimum, binding.MaximumHp) != binding.InitialHp || record.Status != binding.OriginStatuses
            || binding.MaximumHpWeapon is byte weapon && loadouts?.ResolveWeaponId(binding.OriginCharacter) != weapon
            || CrossoverGuestRecord.MaximumHitPoints(original, row, binding.OriginCharacter, binding.MaximumHpWeapon) != binding.MaximumHp)
        {
            throw new InvalidDataException("The suspended FFVIII character record no longer matches the admitted guest vitals.");
        }
    }

    private static NativeGlobalRandomState ReadPresentationRandom(IReadOnlyList<CrossoverGunbladeHostSnapshot> presentations, IReadOnlyList<Ff7BattleGuestVitalsBinding> bindings, long hostTick, NativeGlobalRandomState? originRandom)
    {
        HashSet<int> presentedSlots = [];
        NativeGlobalRandomState finalRandom = presentations[0].GlobalRandom;
        foreach (CrossoverGunbladeHostSnapshot presentation in presentations)
        {
            if (originRandom is null || presentation.OriginGlobalRandom != originRandom || presentation.GlobalRandom != finalRandom || presentation.EncounterId != bindings[0].EncounterId
                || presentation.Invocation is not null || presentation.Presentation is not { Complete: true } && !presentation.Cancelled || presentation.HostTick > hostTick
                || presentation.Presentation is not { Model: { } model } || bindings.Where(binding => binding.OriginCharacter == model.ModelId4).ToArray() is not [var binding]
                || !presentedSlots.Add(binding.HostSlot))
            {
                throw new InvalidDataException("Guest settlement requires each completed native presentation and one exact global RNG owner.");
            }
        }
        return finalRandom;
    }

    internal static NativeCharacterVitals RestoreCommittedStock(CrossoverGuestMagicSettlement magic, NativeCharacterVitals original, IReadOnlyCollection<int> rows, NativeBattleExperienceDefinition? passives = null)
    {
        NativeCharacterVitals actual = magic.Stock.Restore(magic.Roster, original);
        if (actual.MagicSystem.Reservations.Length != 0 || magic.Costs.IsDefault || magic.Costs.IsEmpty)
        {
            throw new InvalidDataException("Guest spell settlement requires completed native stock costs.");
        }
        string encounter = $"mixed:{magic.Roster.EncounterId:N}";
        NativeCharacterVitals expected = magic.LegacyBattleMaskContinuation ? original with { MagicSystem = original.MagicSystem with { EncounterId = encounter } } : MagicCastingService.BeginEncounter(original, encounter);
        CrossoverGuestDrawPolicy draw = magic.DrawPolicy ?? new(null, 0);
        draw.Validate();
        int maximumDraw = draw.MaximumQuantity;
        if (draw.Rules is { StockPreservingPassiveMask: not 0 })
        {
            if (passives is null || !string.Equals(passives.KernelSha256, original.KernelSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Guest spell settlement requires the source character ability flags.");
            }
            passives.Validate();
        }
        for (int index = 0; index < magic.Costs.Length; index++)
        {
            CrossoverGuestCommittedSpell cost = magic.Costs[index];
            if (cost is null || cost.Ordinal != index + 1 || cost.Spell == 0 || cost.Spell >= original.MagicSystem.SharedBattleMasks.Length || cost.DrawQuantity < 0 || cost.DrawQuantity > maximumDraw || cost.DrawQuantity > 0 && cost.Spell > 56 || !rows.Contains(cost.OriginRow))
            {
                throw new InvalidDataException("Guest spell settlement contains a foreign cost occurrence.");
            }
            string action = $"{encounter}:{cost.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            int character = magic.Roster.Guests.Single(guest => CrossoverGuestRecord.OwnsBattleRow(original, cost.OriginRow, guest.Combat.NativeId)).Combat.NativeId;
            bool preservesStock = passives is not null && draw.Rules?.PreservesStock(passives.ReadCharacterAbilityFlags(expected.Records[cost.OriginRow].Junction.Abilities)) == true;
            expected = cost.DrawQuantity > 0
                ? NativeBattleDrawRules.Resolve(expected, cost.OriginRow, cost.Spell, cost.DrawQuantity, false, out _)
                : MagicCastingService.Commit(MagicCastingService.Reserve(expected, cost.OriginRow, cost.Spell, MagicCastContext.Battle, action, characterId: character, preservesStock: preservesStock), action);
        }
        if (!actual.Records.SequenceEqual(expected.Records) || JsonSerializer.Serialize(actual.MagicSystem) != JsonSerializer.Serialize(expected.MagicSystem))
        {
            throw new InvalidDataException("Guest spell stock or junction state differs from its native committed cost projection.");
        }
        return actual;
    }

}
