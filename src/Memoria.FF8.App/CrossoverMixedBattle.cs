using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class CrossoverMixedBattle : IDisposable
{
    private readonly GameAssets game;
    private readonly BattleAssets assets;
    private readonly CrossoverMixedBattleResources.Lease resources;
    private readonly CrossoverBattleRoster roster;
    private readonly Ff7BattleGuestVitalsBinding[] vitals;
    private readonly CrossoverGuestEncounter encounter;
    private readonly GameplaySaveComponentDocument originDocument;
    private readonly CrossoverMixedBattleProfile profile;
    private readonly ImmutableDictionary<int, decimal>? experienceRemainders;
    private readonly ImmutableDictionary<int, decimal>? guardianExperienceRemainders;
    private readonly ImmutableDictionary<string, decimal>? additionalGuardianExperienceRemainders;
    private CrossoverGuestCapabilityPreparation? capabilityPreparation;
    private bool ownsCapabilityPreparation;

    public Ff7BattleSession Host { get; }
    internal NativeVibrationProcessState? VibrationProcess => encounter.VibrationProcess;

    internal void PublishVibration(long previousTick)
    {
        encounter.PublishVibration(previousTick, Host);
    }
    internal CrossoverGuestScanWindow? GuestScan { get; private set; }
    public IReadOnlyList<CrossoverGuestHostActions> Guests { get; }
    public CrossoverGuestHostActions Actions => Guests.Single();
    public CrossoverGunbladeHostAttack Attack => Actions.Attack;
    public CrossoverGuestHostActions? ActiveGuest => Guests.SingleOrDefault(guest => guest.Invocation is not null) ?? Guests.FirstOrDefault(guest => guest.HasProcessBackground);

    public CrossoverMixedBattle(string directory, CombinedSessionSave source, Ff7BattleSession host, Func<BattleDifficulty, ImmutableArray<StatusStatModifier>>? readStatusStatModifiers = null, CrossoverMixedBattle? previousFormation = null, Func<IResourceSource>? openOriginalReader = null, Func<GameplayTuning, GameplayTuning>? applyGameplayTuning = null, IModelOverrideSource? originModelOverrides = null, GameplaySaveComponentDocument? originDocument = null, Action<Ff7TargetScan>? publishTargetScan = null)
        : this(OpenStandaloneResources(directory, openOriginalReader, originModelOverrides), source, host, readStatusStatModifiers, previousFormation, applyGameplayTuning, originDocument, publishTargetScan)
    {
    }

    internal CrossoverMixedBattle(CrossoverMixedBattleResources.Lease resources, CombinedSessionSave source, Ff7BattleSession host, Func<BattleDifficulty, ImmutableArray<StatusStatModifier>>? readStatusStatModifiers = null, CrossoverMixedBattle? previousFormation = null, Func<GameplayTuning, GameplayTuning>? applyGameplayTuning = null, GameplaySaveComponentDocument? originDocument = null, Action<Ff7TargetScan>? publishTargetScan = null, (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit)[]? preparedOpeningGuests = null, ImmutableArray<NativeCharacterStatPolicy> statPolicies = default, Ff7GuestExperienceCurve? experienceCurve = null, Ff7GuardianExperienceCurve? guardianExperienceCurve = null)
    {
        this.resources = resources;
        try
        {
            game = resources.Game;
            assets = resources.Battle;
            Host = host;
            experienceRemainders = source.GuestExperienceRemainders;
            guardianExperienceRemainders = source.GuardianExperienceRemainders;
            additionalGuardianExperienceRemainders = source.AdditionalGuardianExperienceRemainders;
            IReadOnlyList<Ff7MixedCombatBinding> bindings = source.GetMixedCombatBindings();
            if (bindings.Count == 0)
            {
                throw new InvalidOperationException("Select a guest combat binding before entering a mixed encounter.");
            }

            GameplaySaveComponentDocument document = originDocument ?? CrossoverSaveAdapter.ReadFf8(source);
            this.originDocument = document;
            bool hasSavedPayload = source.MixedBattlePayload is { Length: > 0 };
            CrossoverMixedBattleSnapshotMetadata? savedSnapshot = previousFormation is null && hasSavedPayload ? CrossoverMixedBattleSnapshotMetadata.Read(source.MixedBattlePayload!) : null;
            bool opening = previousFormation is null && savedSnapshot is null;
            GameResourceHost? modelResources = resources.ModelOverrides as GameResourceHost;
            ImmutableArray<StatusStatModifier>? openingStatus = opening ? readStatusStatModifiers?.Invoke(document.Progression?.Rules.Preferences.Difficulty ?? BattleDifficulty.Normal) : null;
            var sourcePolicy = modelResources?.GameplayPolicy;
            CrossoverMixedBattleProfile captured = previousFormation?.profile ?? savedSnapshot?.Copy() ?? new()
            {
                StatusStatModifiers = openingStatus,
                StatPolicies = statPolicies,
                ExperienceCurve = experienceCurve,
                GuardianExperienceCurve = guardianExperienceCurve,
                EquipmentStatBonuses = sourcePolicy?.EquipmentStatBonuses,
                GuardianTiming = sourcePolicy?.StatusTimingPolicy?.Summon,
                CardImmunityMask = sourcePolicy?.StatusTimingPolicy?.CardImmunityMask,
                DevourImmunityMask = sourcePolicy?.StatusTimingPolicy?.DevourImmunityMask,
                GuardianDamageLimits = modelResources?.GuardianRules is { } guardianRules && (guardianRules.DefaultSummonDamageLimit is not null || guardianRules.SummonDamageLimits.Count != 0)
                    ? new(guardianRules.DefaultSummonDamageLimit, guardianRules.SummonDamageLimits.ToImmutableDictionary())
                    : null,
                AutoPotionHighMissingHpItems = sourcePolicy?.StatusTimingPolicy?.AutoPotionHighMissingHpItems is { IsDefaultOrEmpty: false } autoPotionItems ? autoPotionItems : null,
                InclusiveLowHitPointThreshold = sourcePolicy?.StatusTimingPolicy?.InclusiveLowHitPointThreshold ?? false,
                GuardianOncePerBattle = modelResources?.GuardianRules.OncePerBattle ?? false,
                AngelWingRules = sourcePolicy is { } policy && (policy.AngelWingPolicy is not null || policy.AngelWingWeaponPolicy is not null)
                    ? new(policy.AngelWingPolicy, policy.AngelWingWeaponPolicy)
                    : null
            };
            if (hasSavedPayload && captured.StatusStatModifiers is null)
            {
                document.Progression?.Rules.Preferences.Tuning.RequireCurrentBattleStatusRules();
            }
            GameplayTuning savedTuning = document.Progression?.Rules.Preferences.Tuning ?? new();
            GameplayTuning rewardTuning = captured.RewardTuning ?? applyGameplayTuning?.Invoke(savedTuning) ?? savedTuning;
            CrossoverMixedBattleGuardianGrowth rewardGrowth = captured.RewardGrowth ?? new(modelResources?.GuardianRules.GrowthBonus);
            ImmutableArray<StatusStatModifier> statusStats = StatusStatRules.Resolve(captured.StatusStatModifiers ?? []);
            profile = captured with { StatusStatModifiers = statusStats, RewardTuning = rewardTuning, RewardGrowth = rewardGrowth };
            rewardTuning.Validate();
            rewardGrowth.Rule?.Validate();
            profile.ExperienceCurve?.Validate();
            profile.GuardianExperienceCurve?.Validate();
            profile.AngelWingRules?.Validate();
            GuestScan = savedSnapshot?.GuestScan;
            NativeCharacterVitals origin = document.RestoreCharacterVitals(profile.ReadInstalled(game));
            NativeGlobalRandomState originRandom = document.Progression?.Clocks.GlobalRandom ?? throw new NotSupportedException("Mixed combat requires the suspended FFVIII global RNG owner.");
            CrossoverGuestEncounterSnapshot? shared = null;
            (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit)[]? openingGuests = null;
            Dictionary<int, (CrossoverGunbladeHostSnapshot Attack, CrossoverGuestActorSnapshot? Actions)> savedActors = [];
            NativeGlobalRandomState currentRandom = originRandom;
            if (savedSnapshot is CrossoverMixedBattleSnapshot single)
            {
                roster = single.Roster;
                vitals = [single.Vitals];
                savedActors.Add(single.Vitals.HostSlot, (single.Attack, single.Actions?.ActorState()));
                shared = single.Actions?.EncounterState();
                currentRandom = single.Attack.GlobalRandom;
                ValidateRestoredRoster(bindings);
            }
            else if (savedSnapshot is CrossoverMixedBattlePartySnapshot party)
            {
                roster = party.Roster;
                vitals = party.Guests.Select(guest => guest.Vitals).OrderBy(binding => binding.HostSlot).ToArray();
                shared = party.SharedActions;
                currentRandom = party.Guests[0].Attack.GlobalRandom;
                foreach (CrossoverMixedBattleGuestSnapshot guest in party.Guests)
                {
                    if (guest.Attack.GlobalRandom != currentRandom)
                    {
                        throw new InvalidDataException("Saved guests disagree about the shared FFVIII global RNG.");
                    }
                    savedActors.Add(guest.Vitals.HostSlot, (guest.Attack, guest.Actions));
                }
                ValidateRestoredRoster(bindings);
            }
            else
            {
                CrossoverBattleBinding[] combat = bindings.Select(binding => new CrossoverBattleBinding(host.Actors.Single(actor => actor.Actor.Slot < 3 && actor.Identity == binding.StoryCharacter).Actor.Slot, binding.StoryCharacter, binding.OriginCharacter)).ToArray();
                CharacterAppearanceMapping[] appearances = bindings.Select(binding => new CharacterAppearanceMapping(SessionGame.Ff7, binding.StoryCharacter, SessionGame.Ff8, binding.OriginCharacter, "native-battle")).ToArray();
                roster = CrossoverBattleRoster.Create(previousFormation?.roster.EncounterId ?? host.GuestVitalsBindings.FirstOrDefault()?.EncounterId ?? Guid.NewGuid(), host.Capture(), combat, appearances);
                if (previousFormation is null)
                {
                    openingGuests = preparedOpeningGuests ?? CrossoverBattleVitalsSettlement.PrepareBindings(source, roster, document, origin, assets);
                    vitals = openingGuests.Select(guest => guest.Binding).ToArray();
                }
                else
                {
                    vitals = previousFormation.vitals;
                }
                if (previousFormation is not null)
                {
                    if (!previousFormation.Precedes(host))
                    {
                        throw new InvalidDataException("The mixed encounter can only continue into its native successor formation.");
                    }
                    ValidateRestoredRoster(bindings);
                    foreach (CrossoverGuestHostActions guest in previousFormation.Guests)
                    {
                        guest.CancelAtTerminal();
                        CrossoverGunbladeHostSnapshot standing = previousFormation.CaptureAttack(guest) with { HostTick = host.Tick, Placement = null, Presentation = null, Auxiliary = NativeBattleAuxiliaryState.Clear(), ReactionTick = null, IdleTextures = null };
                        savedActors.Add(guest.ActorSlot, (standing, guest.CaptureActor()));
                    }
                    shared = previousFormation.encounter.Capture() with { ConsumedDrawSources = null };
                    currentRandom = previousFormation.encounter.GlobalRandom;
                }
            }

            if (host.Actors.Any(actor => actor.ParameterStatus is { DefenseReductionPercent: not StatusStatRules.MaximumPercent } or { MagicDefenseReductionPercent: not StatusStatRules.MaximumPercent }))
            {
                throw new InvalidDataException("The saved mixed battle has source-specific status stat values. Migrate the checkpoint before resuming it.");
            }
            GuestScan?.Validate(host);
            host.BindOriginStatusStats(stats => CrossoverStatusStatProjection.Apply(statusStats, stats));
            CrossoverGuestDrawPolicy? openingDrawPolicy = openingGuests is null ? null : new(sourcePolicy?.DrawPolicy, rewardTuning.DrawBonus);
            encounter = new(roster, origin, host, currentRandom, document.Progression?.Clocks.CrtRandom, document.Economy, shared, document.Progression?.Rules.Preferences, openingDrawPolicy, document.Progression?.Collections.ChocoboRewards)
            {
                VibrationProfiles = modelResources?.Resources.ReadOptionalEncoded(GameAssets.VibrationProfilesKey) is { } vibration ? VibrationProfileCatalog.Read(vibration) : game.ReadVibrationProfiles(),
                OriginBattleSpeed = document.Progression?.Rules.Input?.BattleSpeed,
                OriginCards = document.Progression?.Collections.Cards,
                WeaponRecipeBits = document.Progression?.Collections.Recipes?.Discovered,
                HasCompleteSavedBattleFlags = document.Progression?.Story.BattleFlags is { KnownMask: null },
                CardImmunityMask = profile.CardImmunityMask,
                DevourImmunityMask = profile.DevourImmunityMask,
                Tuning = rewardTuning,
                AngelWingRules = profile.AngelWingRules,
                GuardianTiming = profile.GuardianTiming,
                GuardianDamageLimits = profile.GuardianDamageLimits,
                AutoPotionHighMissingHpItems = profile.AutoPotionHighMissingHpItems,
                InclusiveLowHitPointThreshold = profile.InclusiveLowHitPointThreshold,
                GuardianOncePerBattle = profile.GuardianOncePerBattle,
                ReadGuardianName = ReadGuardianName,
                PocketStation = document.Progression?.Collections.PocketStation is { } pocket ? new(NativeInputConfiguration.OriginalInitHash, pocket.Values) { ChocoboName = pocket.ChocoboName } : null,
                OriginKnownMagic = document.Progression?.Collections.KnownMagic is { } known ? new(NativeInputConfiguration.OriginalInitHash, known) : null
            };
            encounter.Working = CrossoverGuestMonsterSettlement.ApplyMealGrowth(encounter.Working, host.GuestMonsterDefeats, vitals, assets.ReadNativeDevourEffects, rewardTuning);
            if (previousFormation is not null)
            {
                encounter.LimitLearning = previousFormation.encounter.LimitLearning;
            }
            else if (openingGuests is not null)
            {
                encounter.DiscoverOccupiedMagicStocks(vitals.Select(binding => binding.OriginRow));
            }
            NativeBattleUiRandomState limitUiRandom = (document.Progression?.Clocks.Playtime ?? NativePlaytimeState.FromColdProcess()).CreateBattleUiRandom();
            GameplaySaveBattleFlags? supportFlags = document.Progression?.Story.BattleFlags;
            List<CrossoverGuestHostActions> guests = [];
            for (int index = 0; index < vitals.Length; index++)
            {
                Ff7BattleGuestVitalsBinding binding = vitals[index];
                host.BindGuestVitals(binding);
                savedActors.TryGetValue(binding.HostSlot, out var saved);
                CrossoverFf8BattleKit kit = openingGuests?[index].Kit ?? CrossoverFf8BattleKit.Read(origin, assets, binding.OriginCharacter, binding.OriginRow, document, saved.Attack, binding.MaximumHpWeapon);
                CrossoverGunbladeHostAttack attack = new(roster, kit, assets, game, originRandom, () => host.RenderCameraOutput, position => ReadPhysicalSoundPan(host.RenderCameraOutput, position), saved.Attack, host.GuestEffectTargetAnchor, host.GuestEffectTargetBone) { GunbladeMode = encounter.Preferences.GunbladeMode };
                attack.GlobalRandom = encounter.GlobalRandom;
                attack.PrepareStanding(host.VisualPlacement(binding.HostSlot));
                if (previousFormation is not null)
                {
                    attack.GlobalRandom = currentRandom;
                }
                encounter.GlobalRandom = attack.GlobalRandom;
                ushort? limitOptions = document.Limits.Options ?? game.ReadNewGameLimitProgress().Options978;
                CrossoverGuestHostActions actions = new(roster, kit, attack, host, game, assets, encounter, saved.Actions, limitOptions, limitUiRandom, useOpeningKit: openingGuests is not null) { PublishTargetScan = CommitScan };
                actions.BindLimitProgress(document.Limits);
                actions.BindLimitProcessOwners(document.Progression?.Collections.ShotAvailability, supportFlags?.Value ?? game.ReadNewGameSavedBattleFlags().Value);
                actions.BindAutomaticSupportFlags(supportFlags?.KnownMask ?? byte.MaxValue);
                host.BindGuestAttack(actions);
                guests.Add(actions);
            }
            Guests = guests;
            host.BindGuestAutomaticSupport(guests.OrderBy(guest => guest.ActorSlot).First());

            void CommitScan(Ff7TargetScan scan)
            {
                publishTargetScan?.Invoke(scan);
                GuestScan = new(scan, CrossoverGuestScanPhase.Dismissed);
            }
        }
        catch
        {
            resources.Dispose();
            throw;
        }
    }

    private static CrossoverMixedBattleResources.Lease OpenStandaloneResources(string directory, Func<IResourceSource>? openOriginalReader, IModelOverrideSource? modelOverrides)
    {
        using CrossoverMixedBattleResources resources = new(directory, openOriginalReader, modelOverrides);
        return resources.Acquire();
    }

    internal bool Precedes(Ff7BattleSession battle) => Host.Outcome == Ff7BattleOutcome.Victory && Host.RequestId == battle.RequestId && Host.Formation.NextBattleId == battle.Formation.FormationId;

    internal CrossoverGuestCapabilityPreparation OpenCapabilityPreparation(string installation)
    {
        return new(installation, game.Resources.GetSource<ClassicGameDataSource>()?.CaptureIndependentReaderFactory());
    }

    internal void EnableCapabilityPreparation(string installation)
    {
        EnableCapabilityPreparation(OpenCapabilityPreparation(installation));
        ownsCapabilityPreparation = true;
    }

    internal void EnableCapabilityPreparation(CrossoverGuestCapabilityPreparation preparation, CrossoverEffectResourceCache? effectResources = null)
    {
        capabilityPreparation = preparation;
        foreach (CrossoverGuestHostActions guest in Guests)
        {
            guest.EnableCapabilityPreparation(preparation, effectResources);
        }
    }

    internal void SetMenuInterest(CrossoverMenuInterest? interest)
    {
        capabilityPreparation?.SetInterest(interest);
    }

    internal void PrepareCommandCapabilities()
    {
        bool processActive = Guests.Any(guest => guest.OwnsProcessInput);
        int? ready = Host.Action is null && !processActive ? Host.ReadyPlayer : null;
        int? reserved = Host.GuestDispatchPreparationSlot;
        foreach (CrossoverGuestHostActions guest in Guests)
        {
            if (Host.Outcome == Ff7BattleOutcome.Fighting && (guest.ProcessActive || ready == guest.ActorSlot || reserved == guest.ActorSlot))
            {
                guest.PrepareCommandCapabilities(prioritizedOnly: !guest.ProcessActive && reserved.HasValue);
            }
            else
            {
                guest.StopCapabilityPreparation();
                if (Host.Outcome != Ff7BattleOutcome.Fighting)
                {
                    guest.StopDispatchPreparation();
                }
            }
        }
    }

    private void ValidateRestoredRoster(IReadOnlyList<Ff7MixedCombatBinding> bindings)
    {
        roster.Validate();
        if (roster.HostRequestId != Host.RequestId || roster.HostFormationId != Host.Formation.FormationId ||
            !vitals.SequenceEqual(Host.GuestVitalsBindings.OrderBy(binding => binding.HostSlot)) || vitals.Length != bindings.Count || roster.Guests.Count() != vitals.Length ||
            vitals.Any(binding => binding.EncounterId != roster.EncounterId || !bindings.Any(source => source.StoryCharacter == binding.StoryCharacter && source.OriginCharacter == binding.OriginCharacter) ||
                !roster.Guests.Any(actor => actor.HostSlot == binding.HostSlot && actor.Story.NativeId == binding.StoryCharacter && actor.Combat.NativeId == binding.OriginCharacter)) ||
            !roster.Participants.Select(actor => (actor.HostSlot, actor.Story.NativeId)).OrderBy(actor => actor.HostSlot).SequenceEqual(Host.Actors.Select(actor => (actor.Actor.Slot, actor.Identity)).OrderBy(actor => actor.Slot)))
        {
            throw new InvalidDataException("The saved mixed encounter does not match its native host.");
        }
    }

    public CrossoverGuestHostActions? GuestAt(int slot) => Guests.SingleOrDefault(guest => guest.ActorSlot == slot);

    public void BindForeignGeometry(Func<int, Ff7BattleActorGeometry> geometry)
    {
        foreach (CrossoverGuestHostActions guest in Guests)
        {
            guest.BindForeignGeometry(geometry);
        }
    }

    public void BindArena(Func<Ff7BattleArenaGeometry> geometry, Func<INativeBattleForeignMaterial, NativeBattleForeignRenderMaterial>? materialResolver = null)
    {
        foreach (CrossoverGuestHostActions guest in Guests)
        {
            guest.BindArena(geometry, materialResolver);
        }
    }

    public IReadOnlyList<CrossoverGuestAudioReceipt> PeekSoundRequests() => encounter.Audio.Pending;
    public void AcknowledgeSoundRequests(long throughOrdinal) => encounter.Audio = encounter.Audio.Acknowledge(throughOrdinal);

    public byte[] Capture()
    {
        if (Guests is [var guest])
        {
            return JsonSerializer.SerializeToUtf8Bytes(new CrossoverMixedBattleSnapshot(1, roster, vitals[0], CaptureAttack(guest), profile) { Actions = guest.Capture(), GuestScan = GuestScan });
        }

        CrossoverMixedBattleGuestSnapshot[] captured = vitals.Select((binding, index) => new CrossoverMixedBattleGuestSnapshot(binding, CaptureAttack(Guests[index]), Guests[index].CaptureActor())).ToArray();
        return JsonSerializer.SerializeToUtf8Bytes(new CrossoverMixedBattlePartySnapshot(2, roster, captured, encounter.Capture(), profile) { GuestScan = GuestScan });
    }

    internal void SetGuestScanPhase(CrossoverGuestScanPhase phase)
    {
        if (GuestScan is not { Phase: not CrossoverGuestScanPhase.Dismissed } scan || scan.Phase == phase)
        {
            return;
        }
        GuestScan = scan with { Phase = phase };
    }

    internal void UpdateGuestScanView(double yaw, double pitch, double idleDelay)
    {
        if (GuestScan is { Phase: CrossoverGuestScanPhase.Opened } scan && (scan.Yaw != yaw || scan.Pitch != pitch || scan.IdleDelay != idleDelay))
        {
            GuestScan = scan with { Yaw = yaw, Pitch = pitch, IdleDelay = idleDelay };
        }
    }

    internal static byte ReadPhysicalSoundPan(SceneCameraPlacement camera, Vector3 position)
    {
        // FFVIII's audio dispatcher shifts the projected pan byte right before playback.
        return (byte)(Ff7NativeBattleSound.ProjectPointPan(camera, position) << 1);
    }

    private CrossoverGunbladeHostSnapshot CaptureAttack(CrossoverGuestHostActions guest) => guest.Attack.Capture() with { GlobalRandom = encounter.GlobalRandom };

    internal CrossoverGuestBattleRewardPreview PreviewRewards(Ff7BattleReward reward)
    {
        NativeCharacterVitals working = encounter.GuardianProgress.Apply(encounter.Working, vitals.Select(binding => binding.OriginRow).ToArray());
        NativeCharacterVital[] records = working.Records.ToArray();
        foreach (Ff7BattleGuestVitalsBinding guest in vitals)
        {
            NativeCharacterVital record = records[guest.OriginRow];
            records[guest.OriginRow] = record with { Status = Host.GetGuestOriginSavedStatuses(guest.HostSlot) };
        }
        NativeCharacterVitals before = working with { Records = records };
        byte[] guestRows = vitals.Select(guest => checked((byte)guest.OriginRow)).ToArray();
        GameplayTuning tuning = profile.RewardTuning!;
        CrossoverGuestExperience? conversion = CrossoverGuestExperience.Create(profile.ExperienceCurve, Host, experienceRemainders);
        CrossoverGuardianExperience? guardians = CrossoverGuardianExperience.Create(profile.GuardianExperienceCurve, Host, guardianExperienceRemainders, additionalGuardianExperienceRemainders);
        CrossoverGuestBattleRewards projected = CrossoverGuestBattleRewards.Project(reward, Host.RewardsSuppressed, originDocument, tuning, before, guestRows, profile.RewardGrowth!.Rule, conversion, guardians);
        NativeCharacterVitals after = projected.Apply(before, game, guestRows, tuning.PermanentStatIncrement);
        CrossoverGuestBattleRewardPreview result = projected.Preview(before, after, vitals, ReadGuardianName);
        if (encounter.OriginCards is { } inventory && (reward.CapturedCardEnemyIds is { Length: > 0 } || reward.DroppedMonsterCards is { Length: > 0 }))
        {
            CrossoverGuestMonsterSettlement.ReceiveCards(inventory, Host.GuestMonsterDefeats, reward.DroppedMonsterCards, out Ff7MonsterCardReward[] received);
            string[] cards = received.GroupBy(card => card.EnemyId).Select(group => $"{group.First().Card.Name} card ×{group.Count()}").ToArray();
            result = result with { CharacterRows = [.. result.CharacterRows, .. cards] };
        }
        return result;
    }

    internal string ReadGuardianName(int id)
    {
        if (encounter.Working.GuardianForces[id].CustomName is { } chosen)
        {
            return chosen;
        }
        if (encounter.Working.GetGuardianDefinition(id)?.Name is { } name)
        {
            return name;
        }
        int subject = GameNames.GuardianForceSubject(id);
        return originDocument.Progression?.SceneFacts?.Names.GetValueOrDefault(subject) ?? originDocument.Progression?.OriginalResidue?.Names.GetValueOrDefault(subject) ?? game.ReadNameDefault(subject);
    }

    public CrossoverBattleVitalsSettlementResult Settle(CombinedSessionSave source, Ff7Installation installation, CrossoverBattleSettlementHost? live = null)
    {
        foreach (CrossoverGuestHostActions guest in Guests)
        {
            guest.CancelAtTerminal();
        }
        CrossoverGuestEncounterSnapshot actions = encounter.Capture();
        CrossoverGuestMagicSettlement? magic = actions.NextOrdinal > 1 ? new(roster, actions.Stock, actions.OriginCrtRandom, actions.CrtRandom, actions.CommittedSpells!.Value, actions.LegacyBattleMaskContinuation, encounter.DrawPolicy) : null;
        CrossoverGuestItemSettlement? items = actions.Items is { HasSettledChanges: true } inventory ? new(roster.EncounterId, inventory, actions.OriginCrtRandom, actions.CrtRandom) : null;
        CrossoverGuestCrtSettlement? crt = magic is null && items is null && actions.CrtRandom != (actions.OriginCrtRandom ?? NativeCrtRandomState.FromColdProcess()) ? new(actions.OriginCrtRandom, actions.CrtRandom) : null;
        byte[]? retainedAction = Host.Outcome == Ff7BattleOutcome.Defeat && !Host.ReturnsAfterDefeat ? Capture() : null;
        return CrossoverBattleVitalsSettlement.PrepareResult(source with { MixedBattlePayload = retainedAction }, installation, game, presentations: Guests.Select(CaptureAttack).ToArray(), magic: magic, items: items, crt: crt, limits: encounter.LimitLearning.HasChanges ? encounter.LimitLearning : null, live: live, knownDrawMagic: encounter.KnownDrawMagic, profile: profile, guardians: actions.GuardianProgress, miniMogGil: actions.MiniMogGil);
    }

    public void Dispose()
    {
        encounter.StopVibration();
        try
        {
            foreach (CrossoverGuestHostActions guest in Guests)
            {
                guest.StopCapabilityPreparation();
                guest.StopDispatchPreparation();
            }
            if (ownsCapabilityPreparation)
            {
                capabilityPreparation?.Dispose();
            }
        }
        finally
        {
            resources.Dispose();
        }
    }
}
