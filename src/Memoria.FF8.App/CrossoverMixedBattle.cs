using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverMixedBattleGuardianGrowth(GuardianForceGrowthRule? Rule);

internal sealed record CrossoverMixedBattleSnapshot(int Version, CrossoverBattleRoster Roster, Ff7BattleGuestVitalsBinding Vitals, CrossoverGunbladeHostSnapshot Attack)
{
    public CrossoverGuestHostActionsSnapshot? Actions { get; init; }
    public ImmutableArray<StatusStatModifier>? StatusStatModifiers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeEquipmentStatBonuses? EquipmentStatBonuses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplayTuning? RewardTuning { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverMixedBattleGuardianGrowth? RewardGrowth { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverAngelWingRules? AngelWingRules { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestScanWindow? GuestScan { get; init; }
}

internal sealed record CrossoverMixedBattleGuestSnapshot(Ff7BattleGuestVitalsBinding Vitals, CrossoverGunbladeHostSnapshot Attack, CrossoverGuestActorSnapshot Actions);
internal sealed record CrossoverMixedBattlePartySnapshot(int Version, CrossoverBattleRoster Roster, CrossoverMixedBattleGuestSnapshot[] Guests, CrossoverGuestEncounterSnapshot SharedActions)
{
    public ImmutableArray<StatusStatModifier>? StatusStatModifiers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeEquipmentStatBonuses? EquipmentStatBonuses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplayTuning? RewardTuning { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverMixedBattleGuardianGrowth? RewardGrowth { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverAngelWingRules? AngelWingRules { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestScanWindow? GuestScan { get; init; }
}

internal sealed class CrossoverMixedBattle : IDisposable
{
    private readonly GameAssets game;
    private readonly BattleAssets assets;
    private readonly CrossoverMixedBattleResources.Lease resources;
    private readonly CrossoverBattleRoster roster;
    private readonly Ff7BattleGuestVitalsBinding[] vitals;
    private readonly CrossoverGuestEncounter encounter;
    private readonly GameplaySaveComponentDocument originDocument;
    private readonly ImmutableArray<StatusStatModifier> statusStatModifiers;
    private readonly NativeEquipmentStatBonuses? equipmentStatBonuses;
    private readonly GameplayTuning rewardTuning;
    private readonly CrossoverMixedBattleGuardianGrowth rewardGrowth;
    private CrossoverGuestCapabilityPreparation? capabilityPreparation;
    private bool ownsCapabilityPreparation;

    public Ff7BattleSession Host { get; }
    internal CrossoverGuestScanWindow? GuestScan { get; private set; }
    public IReadOnlyList<CrossoverGuestHostActions> Guests { get; }
    public CrossoverGuestHostActions Actions => Guests.Single();
    public CrossoverGunbladeHostAttack Attack => Actions.Attack;
    public CrossoverGuestHostActions? ActiveGuest => Guests.SingleOrDefault(guest => guest.Invocation is not null) ?? Guests.FirstOrDefault(guest => guest.HasProcessBackground);

    public CrossoverMixedBattle(string directory, CombinedSessionSave source, Ff7BattleSession host, Func<BattleDifficulty, ImmutableArray<StatusStatModifier>>? readStatusStatModifiers = null, CrossoverMixedBattle? previousFormation = null, Func<IResourceSource>? openOriginalReader = null, Func<GameplayTuning, GameplayTuning>? applyGameplayTuning = null, IModelOverrideSource? originModelOverrides = null, GameplaySaveComponentDocument? originDocument = null, Action<Ff7TargetScan>? publishTargetScan = null)
        : this(OpenStandaloneResources(directory, openOriginalReader, originModelOverrides), source, host, readStatusStatModifiers, previousFormation, applyGameplayTuning, originDocument, publishTargetScan)
    {
    }

    internal CrossoverMixedBattle(CrossoverMixedBattleResources.Lease resources, CombinedSessionSave source, Ff7BattleSession host, Func<BattleDifficulty, ImmutableArray<StatusStatModifier>>? readStatusStatModifiers = null, CrossoverMixedBattle? previousFormation = null, Func<GameplayTuning, GameplayTuning>? applyGameplayTuning = null, GameplaySaveComponentDocument? originDocument = null, Action<Ff7TargetScan>? publishTargetScan = null)
    {
        this.resources = resources;
        try
        {
            game = resources.Game;
            assets = resources.OpenBattleAssets();
            Host = host;
            IReadOnlyList<Ff7MixedCombatBinding> bindings = source.GetMixedCombatBindings();
            if (bindings.Count == 0)
            {
                throw new InvalidOperationException("Select a guest combat binding before entering a mixed encounter.");
            }

            GameplaySaveComponentDocument document = originDocument ?? CrossoverSaveAdapter.ReadFf8(source);
            this.originDocument = document;
            GameplayTuning savedTuning = document.Progression?.Rules.Preferences.Tuning ?? new();
            GameplayTuning? capturedRewardTuning = previousFormation?.rewardTuning;
            CrossoverMixedBattleGuardianGrowth? capturedRewardGrowth = previousFormation?.rewardGrowth;
            CrossoverAngelWingRules? capturedAngelWing = previousFormation?.encounter.AngelWingRules;
            NativeCharacterVitals? origin = null;
            NativeGlobalRandomState originRandom = document.Progression?.Clocks.GlobalRandom ?? throw new NotSupportedException("Mixed combat requires the suspended FFVIII global RNG owner.");
            CrossoverGuestEncounterSnapshot? shared = null;
            (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit)[]? openingGuests = null;
            Dictionary<int, (CrossoverGunbladeHostSnapshot Attack, CrossoverGuestActorSnapshot? Actions)> savedActors = [];
            NativeGlobalRandomState currentRandom = originRandom;
            ImmutableArray<StatusStatModifier>? capturedStatusStats = null;
            if (previousFormation is null && source.MixedBattlePayload is { Length: > 0 } payload)
            {
                using JsonDocument json = JsonDocument.Parse(payload);
                JsonElement root = json.RootElement;
                if (!root.TryGetProperty(nameof(CrossoverMixedBattleSnapshot.Version), out JsonElement version) || !version.TryGetInt32(out int format))
                {
                    throw new InvalidDataException("The saved mixed encounter lacks an execution version.");
                }
                if (format == 1)
                {
                    CrossoverMixedBattleSnapshot saved = root.Deserialize<CrossoverMixedBattleSnapshot>() ?? throw new InvalidDataException("The saved mixed encounter is empty.");
                    roster = saved.Roster;
                    vitals = [saved.Vitals];
                    savedActors.Add(saved.Vitals.HostSlot, (saved.Attack, saved.Actions?.ActorState()));
                    shared = saved.Actions?.EncounterState();
                    currentRandom = saved.Attack.GlobalRandom;
                    capturedStatusStats = saved.StatusStatModifiers;
                    equipmentStatBonuses = saved.EquipmentStatBonuses;
                    capturedRewardTuning = saved.RewardTuning;
                    capturedRewardGrowth = saved.RewardGrowth;
                    capturedAngelWing = saved.AngelWingRules;
                    GuestScan = saved.GuestScan;
                }
                else if (format == 2)
                {
                    CrossoverMixedBattlePartySnapshot saved = root.Deserialize<CrossoverMixedBattlePartySnapshot>() ?? throw new InvalidDataException("The saved mixed encounter is empty.");
                    if (saved.Guests is not { Length: >= 2 and <= 3 } || saved.Guests.Any(guest => guest is null || guest.Vitals is null || guest.Attack is null || guest.Actions is null) || saved.Guests.Select(guest => guest.Vitals.HostSlot).Distinct().Count() != saved.Guests.Length || saved.SharedActions is null)
                    {
                        throw new InvalidDataException("The saved mixed encounter lacks its guest owners or shared state.");
                    }
                    roster = saved.Roster;
                    vitals = saved.Guests.Select(guest => guest.Vitals).OrderBy(binding => binding.HostSlot).ToArray();
                    shared = saved.SharedActions;
                    currentRandom = saved.Guests[0].Attack.GlobalRandom;
                    capturedStatusStats = saved.StatusStatModifiers;
                    equipmentStatBonuses = saved.EquipmentStatBonuses;
                    capturedRewardTuning = saved.RewardTuning;
                    capturedRewardGrowth = saved.RewardGrowth;
                    capturedAngelWing = saved.AngelWingRules;
                    GuestScan = saved.GuestScan;
                    foreach (CrossoverMixedBattleGuestSnapshot guest in saved.Guests)
                    {
                        if (guest.Attack.GlobalRandom != currentRandom)
                        {
                            throw new InvalidDataException("Saved guests disagree about the shared FFVIII global RNG.");
                        }
                        savedActors.Add(guest.Vitals.HostSlot, (guest.Attack, guest.Actions));
                    }
                }
                else
                {
                    throw new InvalidDataException($"Mixed encounter snapshot version {format} is unsupported.");
                }
                ValidateRestoredRoster(bindings);
            }
            else
            {
                CrossoverBattleBinding[] combat = bindings.Select(binding => new CrossoverBattleBinding(host.Actors.Single(actor => actor.Actor.Slot < 3 && actor.Identity == binding.StoryCharacter).Actor.Slot, binding.StoryCharacter, binding.OriginCharacter)).ToArray();
                CharacterAppearanceMapping[] appearances = bindings.Select(binding => new CharacterAppearanceMapping(SessionGame.Ff7, binding.StoryCharacter, SessionGame.Ff8, binding.OriginCharacter, "native-battle")).ToArray();
                roster = CrossoverBattleRoster.Create(previousFormation?.roster.EncounterId ?? Guid.NewGuid(), host.Capture(), combat, appearances);
                capturedStatusStats = previousFormation?.statusStatModifiers ?? readStatusStatModifiers?.Invoke(document.Progression?.Rules.Preferences.Difficulty ?? BattleDifficulty.Normal);
                if (previousFormation is null)
                {
                    equipmentStatBonuses = (resources.ModelOverrides as GameResourceHost)?.GameplayPolicy.EquipmentStatBonuses;
                    origin = ReadOrigin();
                    openingGuests = CrossoverBattleVitalsSettlement.PrepareBindings(source, roster, document, origin, assets);
                    vitals = openingGuests.Select(guest => guest.Binding).ToArray();
                }
                else
                {
                    equipmentStatBonuses = previousFormation.equipmentStatBonuses;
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

            if (source.MixedBattlePayload is { Length: > 0 } && capturedStatusStats is null)
            {
                document.Progression?.Rules.Preferences.Tuning.RequireCurrentBattleStatusRules();
            }
            if (host.Actors.Any(actor => actor.ParameterStatus is { DefenseReductionPercent: not StatusStatRules.MaximumPercent } or { MagicDefenseReductionPercent: not StatusStatRules.MaximumPercent }))
            {
                throw new InvalidDataException("The saved mixed battle has source-specific status stat values. Migrate the checkpoint before resuming it.");
            }
            statusStatModifiers = StatusStatRules.Resolve(capturedStatusStats ?? []);
            rewardTuning = capturedRewardTuning ?? applyGameplayTuning?.Invoke(savedTuning) ?? savedTuning;
            rewardTuning.Validate();
            rewardGrowth = capturedRewardGrowth ?? new((resources.ModelOverrides as GameResourceHost)?.GuardianRules.GrowthBonus);
            rewardGrowth.Rule?.Validate();
            GuestScan?.Validate(host);
            host.BindOriginStatusStats(stats => CrossoverStatusStatProjection.Apply(statusStatModifiers, stats));
            var sourcePolicy = (resources.ModelOverrides as GameResourceHost)?.GameplayPolicy;
            CrossoverGuestDrawPolicy? openingDrawPolicy = openingGuests is null ? null : new(sourcePolicy?.DrawPolicy, rewardTuning.DrawBonus);
            if (openingGuests is not null && sourcePolicy is { } policy &&
                (policy.AngelWingPolicy is not null || policy.AngelWingWeaponPolicy is not null))
            {
                capturedAngelWing = new(policy.AngelWingPolicy, policy.AngelWingWeaponPolicy);
            }
            capturedAngelWing?.Validate();
            origin ??= ReadOrigin();
            encounter = new(roster, origin, host, currentRandom, document.Progression?.Clocks.CrtRandom, document.Economy, shared, document.Progression?.Rules.Preferences, openingDrawPolicy)
            {
                OriginBattleSpeed = document.Progression?.Rules.Input?.BattleSpeed,
                Tuning = rewardTuning,
                AngelWingRules = capturedAngelWing,
                OriginKnownMagic = document.Progression?.Collections.KnownMagic is { } known ? new(NativeInputConfiguration.OriginalInitHash, known) : null
            };
            if (previousFormation is not null)
            {
                encounter.LimitLearning = previousFormation.encounter.LimitLearning;
            }
            NativeBattleUiRandomState limitUiRandom = (document.Progression?.Clocks.Playtime ?? NativePlaytimeState.FromColdProcess()).CreateBattleUiRandom();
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
                actions.BindLimitProcessOwners(document.Progression?.Collections.ShotAvailability, document.Progression?.Story.BattleFlags?.Value ?? game.ReadNewGameSavedBattleFlags().Value);
                host.BindGuestAttack(actions);
                guests.Add(actions);
            }
            Guests = guests;

            NativeCharacterVitals ReadOrigin()
            {
                equipmentStatBonuses?.Validate();
                NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
                return document.RestoreCharacterVitals(installed with { Definitions = installed.Definitions with { EquipmentStatBonuses = equipmentStatBonuses } });
            }

            void CommitScan(Ff7TargetScan scan)
            {
                publishTargetScan?.Invoke(scan);
                GuestScan = new(scan);
            }
        }
        catch
        {
            assets?.Dispose();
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
        bool processActive = Guests.Any(guest => guest.ProcessActive);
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
            return JsonSerializer.SerializeToUtf8Bytes(new CrossoverMixedBattleSnapshot(1, roster, vitals[0], CaptureAttack(guest)) { Actions = guest.Capture(), StatusStatModifiers = statusStatModifiers, EquipmentStatBonuses = equipmentStatBonuses, RewardTuning = rewardTuning, RewardGrowth = rewardGrowth, GuestScan = GuestScan, AngelWingRules = encounter.AngelWingRules });
        }

        CrossoverMixedBattleGuestSnapshot[] captured = vitals.Select((binding, index) => new CrossoverMixedBattleGuestSnapshot(binding, CaptureAttack(Guests[index]), Guests[index].CaptureActor())).ToArray();
        return JsonSerializer.SerializeToUtf8Bytes(new CrossoverMixedBattlePartySnapshot(2, roster, captured, encounter.Capture()) { StatusStatModifiers = statusStatModifiers, EquipmentStatBonuses = equipmentStatBonuses, RewardTuning = rewardTuning, RewardGrowth = rewardGrowth, GuestScan = GuestScan, AngelWingRules = encounter.AngelWingRules });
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

    internal (ushort AbilityPoints, string[] ExperienceRows) PreviewRewards(Ff7BattleReward reward)
    {
        NativeCharacterVitals working = encounter.Working;
        NativeCharacterVital[] records = working.Records.ToArray();
        foreach (Ff7BattleGuestVitalsBinding guest in vitals)
        {
            NativeCharacterVital record = records[guest.OriginRow];
            records[guest.OriginRow] = record with { Status = Host.GetGuestOriginSavedStatuses(guest.HostSlot) };
        }
        CrossoverGuestBattleRewards projected = CrossoverGuestBattleRewards.Project(reward, Host.RewardsSuppressed, originDocument, rewardTuning, working with { Records = records }, vitals.Select(guest => checked((byte)guest.OriginRow)).ToArray(), rewardGrowth.Rule);
        IEnumerable<string> bonusAp = projected.GuardianAbilityPoints.Where(entry => entry.Value != projected.AbilityPoints).OrderBy(entry => entry.Key).Select(entry => $"{GuardianName(entry.Key)}   +{entry.Value} AP");
        return (projected.AbilityPoints, projected.ExperienceRows(vitals, GuardianName).Concat(bonusAp).ToArray());

        string GuardianName(int id)
        {
            int subject = GameNames.GuardianForceSubject(id);
            return originDocument.Progression?.SceneFacts?.Names.GetValueOrDefault(subject) ?? originDocument.Progression?.OriginalResidue?.Names.GetValueOrDefault(subject) ?? game.ReadNameDefault(subject);
        }
    }

    public CrossoverBattleVitalsSettlementResult Settle(CombinedSessionSave source, Ff7Installation installation, CrossoverBattleSettlementHost? live = null)
    {
        foreach (CrossoverGuestHostActions guest in Guests)
        {
            guest.CancelAtTerminal();
        }
        CrossoverGuestEncounterSnapshot actions = encounter.Capture();
        CrossoverGuestMagicSettlement? magic = actions.NextOrdinal > 1 ? new(roster, actions.Stock, actions.OriginCrtRandom, actions.CrtRandom, actions.CommittedSpells!.Value, actions.LegacyBattleMaskContinuation, encounter.DrawPolicy) : null;
        CrossoverGuestItemSettlement? items = actions.Items is { Ledger.IsEmpty: false } inventory ? new(roster.EncounterId, inventory, actions.OriginCrtRandom, actions.CrtRandom) : null;
        CrossoverGuestCrtSettlement? crt = magic is null && items is null && actions.CrtRandom != (actions.OriginCrtRandom ?? NativeCrtRandomState.FromColdProcess()) ? new(actions.OriginCrtRandom, actions.CrtRandom) : null;
        byte[]? retainedAction = Host.Outcome == Ff7BattleOutcome.Defeat && !Host.ReturnsAfterDefeat ? Capture() : null;
        return CrossoverBattleVitalsSettlement.PrepareResult(source with { MixedBattlePayload = retainedAction }, installation, game, presentations: Guests.Select(CaptureAttack).ToArray(), magic: magic, items: items, crt: crt, limits: encounter.LimitLearning.HasChanges ? encounter.LimitLearning : null, rewardTuning: rewardTuning, live: live, knownDrawMagic: encounter.KnownDrawMagic, guardianGrowth: rewardGrowth.Rule, equipmentStatBonuses: equipmentStatBonuses);
    }

    public void Dispose()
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
        assets.Dispose();
        resources.Dispose();
    }
}
