using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private CrossoverMixedBattle? mixedCombat;
    private readonly string guestEffectCacheDirectory;
    private CrossoverEffectResourceCache guestEffectResources;
    private CrossoverMixedBattleResources? mixedBattleResources;
    private CrossoverGuestCapabilityPreparation? guestCapabilityPreparation;
    private CrossoverGuestFieldVitals? mixedFieldVitals;
    private CrossoverGuestBalance? guestStatProjection;
    private CrossoverSuspendedGuestState? settlingGuestState;
    private Ff7BattleSession? nativeOnlyBattle;
    private PreparedOpeningBattle? preparedOpeningBattle;
    private GameResourceHost? sharedOriginGameplayResources;
    private OriginGameplayProfile? originGameplayProfile;
    internal Func<BattleDifficulty, GameResourceHost>? OpenOriginGameplayResources { get; set; }
    internal GameResourceHost? OriginGameplayResources => originGameplayProfile?.Resources;
    public event Action<CombinedSessionSave>? MixedCombatSettled;
    public event Action<CombinedSessionSave>? MixedOriginResumeRequested;
    internal NativeVibrationProcessState? VibrationProcess =>
        !userPaused && !focusPaused && !debugMenu && error is null && displayedEnemyScan is null && unavailableBattleCommand is null && !IsBattleEntryTransitionActive &&
        mixedCombat is { Host: { Outcome: Ff7BattleOutcome.Fighting } host } mixed && ReferenceEquals(Session?.Battle, host) ? mixed.VibrationProcess : null;
    internal bool MixedCombatEnabled => envelope.GetMixedCombatBindings().Count > 0;
    internal bool MixedTriggerWindowOpen => mixedCombat?.ActiveGuest is { } guest && (guest.RenzokukenTrigger?.TriggerWindowOpen ?? guest.Attack.TriggerWindowOpen);
    internal bool CanResumeMixedOrigin => IsTitle && CrossoverSaveAdapter.HasSettledFf7GameOver(envelope) && suspendedGuests.HasPayload;

    internal static BattleDifficulty? ReadOriginGameplayDifficulty(CombinedSessionSave save)
    {
        if (save.Ff8Payload is not { Length: > 0 } || save.Ff8GuestsInFf7.Length == 0 && save.GetMixedCombatBindings().Count == 0)
        {
            return null;
        }
        return CrossoverSaveAdapter.ReadFf8(save).Progression?.Rules.Preferences.Difficulty ?? BattleDifficulty.Normal;
    }

    internal void UseSharedOriginGameplayResources(GameResourceHost resources)
    {
        if (!ReferenceEquals(sharedOriginGameplayResources, resources))
        {
            ReplaceGuestEffectResources();
        }
        sharedOriginGameplayResources = resources;
        OpenOriginGameplayResources = resources.OpenIndependentGameplayProfile;
        PrepareGuestEffectResources();
    }

    private OriginGameplayProfile? PrepareOriginGameplayProfile(CombinedSessionSave metadata, GameplaySaveComponentDocument? document)
    {
        if (document is null || metadata.Ff8GuestsInFf7.Length == 0 && metadata.GetMixedCombatBindings().Count == 0)
        {
            return null;
        }
        BattleDifficulty difficulty = document.Progression?.Rules.Preferences.Difficulty ?? BattleDifficulty.Normal;
        if (originGameplayProfile is { } current && current.Resources.HasStableGameplayDifficulty(difficulty))
        {
            return current;
        }
        if (sharedOriginGameplayResources is { } shared && shared.HasStableGameplayDifficulty(difficulty))
        {
            return new(shared, OwnsResources: false);
        }
        // A save from another campaign can require a different profile from the suspended host.
        GameResourceHost resources = (OpenOriginGameplayResources ?? throw new InvalidOperationException("Mixed combat requires the FFVIII gameplay resource provider."))(difficulty);
        return new(resources, OwnsResources: true);
    }

    private void ReplaceOriginGameplayProfile(OriginGameplayProfile? prepared)
    {
        if (prepared is null)
        {
            ReleaseMixedBattleResources();
        }
        if (!ReferenceEquals(prepared, originGameplayProfile))
        {
            OriginGameplayProfile? previous = originGameplayProfile;
            ReleaseGuestAssets();
            ReplaceGuestEffectResources();
            originGameplayProfile = prepared;
            previous?.Dispose();
            PrepareGuestEffectResources();
        }
    }

    private void ReplaceGuestEffectResources()
    {
        ReleaseMixedBattleResources();
        DisposeGuestCapabilityPreparation();
        guestEffectResources.Dispose();
        guestEffectResources = new(guestEffectCacheDirectory);
    }

    private void ReleaseMixedBattleResources()
    {
        DiscardOpeningBattle();
        mixedBattleResources?.Dispose();
        mixedBattleResources = null;
    }

    private void PrepareGuestEffectResources()
    {
        if (originGameplayProfile is not null && identityFf8Directory is { } directory)
        {
            guestEffectResources.PrepareColdTemplate(directory, sharedOriginGameplayResources?.CaptureOriginalClassicReader(directory));
        }
    }

    private ImmutableArray<StatusStatModifier> ReadOriginStatusStatModifiers(BattleDifficulty difficulty)
    {
        OriginGameplayProfile profile = originGameplayProfile ?? throw new InvalidOperationException("Mixed combat requires prepared FFVIII gameplay resources.");
        if (profile.Resources.HasStableGameplayDifficulty(difficulty))
        {
            profile.Resources.Pump();
        }
        return profile.Resources.ReadStatusStatModifiers(difficulty);
    }

    private sealed record OriginGameplayProfile(GameResourceHost Resources, bool OwnsResources) : IDisposable
    {
        public void Dispose()
        {
            if (OwnsResources)
            {
                Resources.Dispose();
            }
        }
    }

    private void ResumeMixedOrigin()
    {
        if (CanResumeMixedOrigin)
        {
            noticeWindow.Clear();
            MixedOriginResumeRequested?.Invoke(CaptureTransferState());
        }
    }

    private void ApplyMappedCombat(Ff7Session session)
    {
        if (session.Battle?.GuestVitalsBindings is not { Count: > 0 })
        {
            bool visitors = envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).Length > 0;
            if (visitors || envelope.Ff8Payload is { Length: > 0 } && envelope.Ff8GuestsInFf7.Length > 0 && !MixedCombatEnabled && envelope.EnemyIntegration?.EnteredFromFf8 != true)
            {
                session.SetFullCombatEnabled(true);
            }
            SetMappedCombat(ResolveMappedCombat(session));
        }
        AttachMixedFieldVitals();
    }

    private Ff7MixedCombatBinding[] ResolveMappedCombat(Ff7Session session, bool requireUnique = false)
    {
        return ResolveMappedCombat(session.Progress.Party, suspendedGuests, envelope.Ff8GuestsInFf7, requireUnique);
    }

    private static Ff7MixedCombatBinding[] ResolveMappedCombat(IReadOnlyList<int> party, CrossoverSuspendedGuestState owner, CharacterAppearanceMapping[] mappings, bool requireUnique)
    {
        if (!owner.HasPayload || mappings.Length == 0)
        {
            return [];
        }
        GameplaySaveCharacters characters = owner.Read().Characters;
        Ff7MixedCombatBinding[] active = mappings.Where(mapping => party.Contains(mapping.StoryCharacter) && CrossoverGuestRecord.FindOriginalRow(characters.Records, characters.ExtendedRosterEnabled, mapping.AppearanceCharacter) >= 0).OrderBy(mapping => mapping.StoryCharacter).Select(mapping => new Ff7MixedCombatBinding(mapping.StoryCharacter, mapping.AppearanceCharacter)).ToArray();
        if (active.Select(binding => binding.OriginCharacter).Distinct().Count() != active.Length)
        {
            if (requireUnique)
            {
                throw new NotSupportedException("The same FFVIII character is mapped to more than one occupied FFVII party slot.");
            }
            return [];
        }
        return active;
    }

    private void SetMappedCombat(Ff7MixedCombatBinding[] bindings)
    {
        bool required = RequiresGuestBalance;
        envelope = envelope with
        {
            MixedCombat = bindings.Length == 1 ? bindings[0] : null,
            MixedCombatBindings = bindings.Length > 1 ? bindings : null
        };
        if (required != RequiresGuestBalance)
        {
            UpdateEnemyIntegrationBridge();
        }
        ApplyEnemyIntegration();
    }

    private void RefreshMappedFieldCombat(Ff7Session session)
    {
        Ff7MixedCombatBinding[] mapped = ResolveMappedCombat(session);
        if (!mapped.SequenceEqual(envelope.GetMixedCombatBindings()))
        {
            SetMappedCombat(mapped);
            AttachMixedFieldVitals();
        }
        else if (envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).Length > 0)
        {
            AttachMixedFieldVitals();
        }
    }

    internal void PrepareMappedCombatForSwitch()
    {
        if (IsTitle || envelope.MappingsFor(SessionGame.Ff7).Length == 0)
        {
            return;
        }
        Ff7Session session = Session ?? throw new InvalidOperationException("Mixed combat requires the destination FFVII session.");
        ResolveMappedCombat(session, requireUnique: true);
        session.SetFullCombatEnabled(true);
    }

    private IReadOnlyList<Ff7BattleGuestSlotState> PrepareOpeningBattleGuests()
    {
        DiscardOpeningBattle();
        Ff7Session session = Session ?? throw new InvalidOperationException("A mixed encounter requires its native FFVII session.");
        Ff7MixedCombatBinding[] mapped = ResolveMappedCombat(session, requireUnique: true);
        SetMappedCombat(mapped);
        if (mapped.Length == 0)
        {
            return [];
        }

        string directory = identityFf8Directory ?? throw new InvalidOperationException("Select the FFVIII installation before entering mixed combat.");
        mixedBattleResources ??= new(directory, sharedOriginGameplayResources?.CaptureOriginalClassicReader(directory), OriginGameplayResources);
        CrossoverMixedBattleResources.Lease resources = mixedBattleResources.Acquire();
        try
        {
            GameplaySaveComponentDocument document = suspendedGuests.Read();
            CrossoverMixedBattleProfile profile = new() { EquipmentStatBonuses = OriginGameplayResources?.GameplayPolicy.EquipmentStatBonuses, StatPolicies = guestStatProjection!.Resolve(mapped) };
            NativeCharacterVitals origin = document.RestoreCharacterVitals(profile.ReadInstalled(resources.Game));
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(suspendedGuests.Capture(envelope).Ff8Payload!));
            CrossoverBattleBinding[] bindings = mapped.Select(binding => new CrossoverBattleBinding(Array.IndexOf(session.Progress.Party, binding.StoryCharacter), binding.StoryCharacter, binding.OriginCharacter)).OrderBy(binding => binding.HostSlot).ToArray();
            var guests = CrossoverBattleVitalsSettlement.PrepareBindings(Guid.NewGuid(), bindings, hash, document, origin, resources.Battle);
            Ff7BattleGuestSlotState[] slots = guests.Select(guest => new Ff7BattleGuestSlotState(guest.Binding, CrossoverGuestHostActions.Projection(guest.Kit), CrossoverGuestHostActions.ProjectSpeed(guest.Kit.Stats.Speed))).ToArray();
            preparedOpeningBattle = new(resources, guests);
            return slots;
        }
        catch
        {
            resources.Dispose();
            throw;
        }
    }

    private sealed record PreparedOpeningBattle(CrossoverMixedBattleResources.Lease Resources, (Ff7BattleGuestVitalsBinding Binding, CrossoverFf8BattleKit Kit)[] Guests);

    private void DiscardOpeningBattle()
    {
        PreparedOpeningBattle? opening = preparedOpeningBattle;
        preparedOpeningBattle = null;
        opening?.Resources.Dispose();
    }

    private void EnsureMixedBattle(Ff7BattleSession battle)
    {
        if (ReferenceEquals(mixedCombat?.Host, battle) || ReferenceEquals(nativeOnlyBattle, battle))
        {
            return;
        }
        Ff7Session session = Session ?? throw new InvalidOperationException("A mixed encounter requires its native FFVII session.");
        if (battle.GuestVitalsBindings.Count == 0)
        {
            SetMappedCombat(ResolveMappedCombat(session, requireUnique: true));
        }
        if (!MixedCombatEnabled)
        {
            DiscardOpeningBattle();
            nativeOnlyBattle = battle;
            return;
        }
        CrossoverMixedBattle? previousFormation = mixedCombat is { } previous && previous.Precedes(battle) ? previous : null;
        nativeOnlyBattle = null;
        PreparedOpeningBattle? opening = preparedOpeningBattle;
        preparedOpeningBattle = null;
        if (opening is not null && (previousFormation is not null || !opening.Guests.Select(guest => guest.Binding).SequenceEqual(battle.GuestVitalsBindings)))
        {
            opening.Resources.Dispose();
            opening = null;
        }
        CrossoverMixedBattle? mixed = null;
        try
        {
            if (previousFormation is null)
            {
                ResetMixedCombat();
            }
            else
            {
                DeliverGuestBattleSounds();
            }
            CombinedSessionSave source = CaptureNativeSession();
            string directory = identityFf8Directory ?? throw new InvalidOperationException("Select the FFVIII installation before entering mixed combat.");
            GameplaySaveComponentDocument document = suspendedGuests.Read();
            mixedBattleResources ??= new(directory, sharedOriginGameplayResources?.CaptureOriginalClassicReader(directory), OriginGameplayResources);
            mixed = new(opening?.Resources ?? mixedBattleResources.Acquire(), source, battle, ReadOriginStatusStatModifiers, previousFormation, tuning => OriginGameplayResources?.GameplayPolicy.Apply(tuning) ?? tuning, originDocument: document, publishTargetScan: session.RecordTargetScan, preparedOpeningGuests: opening?.Guests, statPolicies: guestStatProjection!.Resolve(source.GetMixedCombatBindings()), experienceCurve: guestBalance!.ExperienceCurve, guardianExperienceCurve: guestBalance.GuardianExperienceCurve);
            mixed.BindForeignGeometry(slot =>
            {
                if (mixed.GuestAt(slot) is { } guest)
                {
                    return CrossoverFf8BattleActorRenderer.CaptureActorPoseGeometry(guest.Visual ?? throw new InvalidDataException("The mapped ally has no loaded battle pose."));
                }
                Ff7BattleActorState actor = battle.Actors.Single(actor => actor.Actor.Slot == slot);
                return BattleRenderer(battle).CaptureActorPoseGeometry(BattleActorVisual(battle, actor));
            });
            mixed.BindArena(() => BattleRenderer(battle).CaptureArenaGeometry(), material =>
            {
                _ = BattleRenderer(battle);
                return arenaSurfaceCapture!.Resolve(material);
            });
            guestCapabilityPreparation ??= mixed.OpenCapabilityPreparation(directory);
            mixed.EnableCapabilityPreparation(guestCapabilityPreparation, guestEffectResources);
            previousFormation?.Dispose();
        }
        catch
        {
            if (mixed is not null)
            {
                mixed.Dispose();
            }
            else
            {
                opening?.Resources.Dispose();
            }
            throw;
        }
        mixedCombat = mixed;
        RestoreOpenedGuestEnemyScan(battle, mixed.GuestScan);
    }

    private CombinedSessionSave CaptureMixedCombat(CombinedSessionSave saved)
    {
        return saved with { MixedBattlePayload = mixedCombat?.Capture() ?? (Session?.Battle?.GuestVitalsBindings is { Count: > 0 } ? saved.MixedBattlePayload : null) };
    }

    private void ReadMixedTrigger()
    {
        if (sharedInput.GunbladeTriggerRequested)
        {
            mixedCombat?.ActiveGuest?.PressTrigger();
        }
    }

    private bool IsMixedBattleSlot(int slot) => mixedCombat?.GuestAt(slot) is not null;

    private IReadOnlyList<CrossoverFf8BattleActorVisual> MixedBattleVisuals(Ff7BattleSession battle)
    {
        EnsureMixedBattle(battle);
        return mixedCombat is { } mixed
            ? mixed.Guests.Where(guest => battle.IsActorPresentationReady(guest.ActorSlot) && mixed.ActiveGuest?.SuppressForeignActor(guest.ActorSlot) != true).Select(guest =>
            {
                CrossoverFf8BattleActorVisual? visual = guest.Visual;
                if (visual is not null && (battle.RenderActorAttachment(guest.ActorSlot) ?? mixed.ActiveGuest?.ReadForeignPlacement(guest.ActorSlot)) is { } placement)
                {
                    visual = visual with { OriginToHost = visual.OriginToHost * placement, ShadowSuppressed = mixed.ActiveGuest?.SuppressForeignShadow(guest.ActorSlot) == true, NativeColor = mixed.ActiveGuest?.ReadForeignColor(guest.ActorSlot) };
                }
                return visual is null ? null : visual with { HostSlot = guest.ActorSlot };
            }).OfType<CrossoverFf8BattleActorVisual>().ToArray()
            : [];
    }

    private bool TrySettleMixedBattle(Ff7BattleSession battle)
    {
        if (mixedCombat is not { } mixed)
        {
            return SettleVisitors(battle);
        }
        DeliverGuestBattleSounds();
        bool gameOver = battle.Outcome == Ff7BattleOutcome.Defeat && !battle.ReturnsAfterDefeat;
        Ff7Session live = Session ?? throw new InvalidOperationException("Mixed settlement requires its live FFVII session.");
        if (!ReferenceEquals(live.Battle, battle) || !ReferenceEquals(mixed.Host, battle))
        {
            throw new InvalidOperationException("Mixed settlement requires its exact live native battle owner.");
        }
        CombinedSessionSave source = WithSettledVisitors(CaptureNativeSession(), battle);
        long revision = suspendedGuests.Revision;
        CrossoverBattleVitalsSettlementResult settled;
        settlingVisitorPayload = source.Ff9Payload;
        try
        {
            settled = mixed.Settle(source, installation, new(live, suspendedGuests.Read(), (document, prepared) =>
            {
                var edit = suspendedGuests.Prepare(revision, document, prepared.Ff8Payload);
                settlingGuestState = edit.State;
                return () =>
                {
                    edit.Commit();
                    envelope = prepared with { Ff9Payload = settlingVisitorPayload };
                    mixedCombat = null;
                };
            }, () => suspendedGuests.RequireRevision(revision)));
        }
        finally
        {
            settlingGuestState = null;
            settlingVisitorPayload = null;
            if (mixedCombat is null)
            {
                mixed.Dispose();
            }
        }
        envelope = suspendedGuests.Capture(envelope with { Ff7 = settled.Save.Ff7 });
        if (gameOver)
        {
            Attach(null, envelope, suspendedGuests, retainedBattleAtbMode, originGameplayProfile);
        }
        else
        {
            ResetMixedCombat();
            AttachMixedFieldVitals();
        }
        MixedCombatSettled?.Invoke(envelope);
        return true;
    }

    private void ResetMixedCombat()
    {
        DiscardOpeningBattle();
        DeliverGuestBattleSounds();
        mixedCombat?.Dispose();
        mixedCombat = null;
        guestCapabilityPreparation?.SetInterest(null);
        mixedFieldVitals = null;
        if (Session is { } session)
        {
            session.GuestFieldVitals = null;
            session.PrepareOpeningBattleGuests = null;
            session.CancelOpeningBattleGuests = null;
        }
    }

    private void DisposeGuestCapabilityPreparation()
    {
        guestCapabilityPreparation?.Dispose();
        guestCapabilityPreparation = null;
    }

    private void AttachMixedFieldVitals()
    {
        mixedFieldVitals = null;
        if (Session is not { } session)
        {
            return;
        }
        session.GuestFieldVitals = null;
        session.PrepareOpeningBattleGuests = suspendedGuests.HasPayload && envelope.Ff8GuestsInFf7.Length != 0 ? PrepareOpeningBattleGuests : null;
        session.CancelOpeningBattleGuests = session.PrepareOpeningBattleGuests is null ? null : DiscardOpeningBattle;
        session.BeginGuestFieldEntry = session.PrepareOpeningBattleGuests is not null || envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).Length > 0 ? BeginFieldEntry : null;
        session.ReadGuestRosterLevel = session.BeginGuestFieldEntry is null ? null : ReadGuestRosterLevel;
        if (session.Battle?.GuestVitalsBindings is not { Count: > 0 })
        {
            envelope = envelope with { MixedBattlePayload = null };
        }
        if (MixedCombatEnabled)
        {
            mixedFieldVitals = new(suspendedGuests, envelope.GetMixedCombatBindings(), ReadInstalledGuestFieldVitals, EnsureGuestAssets, guestStatProjection);
        }
        session.GuestFieldVitals = FieldVisitors(session.Progress.Party, mixedFieldVitals, ReadVisitorPayload, PublishVisitorPayload);
    }

    private IFf7GuestFieldEntry BeginFieldEntry()
    {
        GuestFieldEntry? eight = suspendedGuests.HasPayload && envelope.Ff8GuestsInFf7.Length != 0
            ? new((settlingGuestState ?? suspendedGuests).Fork(), envelope.Ff8GuestsInFf7.ToArray(), ReadInstalledGuestFieldVitals, EnsureGuestAssets, guestStatProjection!) : null;
        return envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).Length > 0 ? new VisitorFieldEntry(this, eight, ReadVisitorPayload()) : eight!;
    }

    private int? ReadGuestRosterLevel(int story)
    {
        if (envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).SingleOrDefault(mapping => mapping.StoryCharacter == story) is { } visitor)
        {
            if (Session?.GuestFieldVitals is CrossoverFieldVisitors active && active.Profile(story) is { } profile)
            {
                return profile.Level;
            }
            using CrossoverFf9Guest visitors = new(Ff9GameDirectory, ReadVisitorPayload());
            return visitors.Member(visitor.AppearanceCharacter).Level;
        }
        foreach (CharacterAppearanceMapping mapping in envelope.Ff8GuestsInFf7)
        {
            if (mapping.StoryCharacter == story)
            {
                NativeCharacterVitals vitals = suspendedGuests.ReadFieldVitals(ReadInstalledGuestFieldVitals, EnsureGuestAssets());
                int row = CrossoverGuestRecord.FindOriginalRow(vitals, mapping.AppearanceCharacter);
                if (row < 0)
                {
                    return null;
                }
                int level = NativeStatDefinitions.Level(vitals.Records[row].Experience, vitals.Definitions.Characters[mapping.AppearanceCharacter], vitals.MaximumCharacterLevel);
                return Math.Min(level, guestStatProjection!.Resolve([new(story, mapping.AppearanceCharacter)])[0].LevelCap);
            }
        }
        return null;
    }

    private NativeCharacterVitals ReadInstalledGuestFieldVitals()
    {
        return EnsureGuestAssets().ReadNewGameCharacterVitals();
    }

    private sealed class GuestFieldEntry(CrossoverSuspendedGuestState.PreparedEdit edit, CharacterAppearanceMapping[] mappings, Func<NativeCharacterVitals> readInstalled, Func<GameAssets> readAssets, CrossoverGuestBalance projection) : IFf7GuestFieldEntry
    {
        private int[]? projectedParty;
        private CrossoverGuestFieldVitals? projectedVitals;

        public IFf7GuestFieldVitals? ForParty(IReadOnlyList<int> party)
        {
            if (projectedParty is null || !projectedParty.SequenceEqual(party))
            {
                Ff7MixedCombatBinding[] bindings = ResolveMappedCombat(party, edit.State, mappings, requireUnique: true);
                projectedParty = party.ToArray();
                projectedVitals = bindings.Length == 0 ? null : new(edit.State, bindings, readInstalled, readAssets, projection);
            }
            return projectedVitals;
        }

        public void Commit()
        {
            edit.Commit();
        }
    }
}
