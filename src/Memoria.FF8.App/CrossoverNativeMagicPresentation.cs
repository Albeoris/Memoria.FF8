using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class CrossoverUnsupportedContactException(string message) : NotSupportedException(message);

internal sealed record CrossoverNativeMagicParticipant(int HostSlot, BattleModelOwner Owner, NativeBattleModelSlot? Alias)
{
    internal static ImmutableArray<CrossoverNativeMagicParticipant> Bind(IEnumerable<int> slots, Func<int, BattleModelOwner> readOwner)
    {
        byte nextParty = 1;
        byte nextEnemy = 3;
        var participants = ImmutableArray.CreateBuilder<CrossoverNativeMagicParticipant>();
        foreach (int slot in slots.Distinct())
        {
            BattleModelOwner owner = readOwner(slot);
            NativeBattleModelSlot? alias = owner.Side == BattleSide.Allies
                ? nextParty < 3 ? NativeBattleModelSlot.Decode(nextParty++) : null
                : nextEnemy < 7 ? NativeBattleModelSlot.Decode(nextEnemy++) : null;
            participants.Add(new(slot, owner, alias));
        }
        return participants.ToImmutable();
    }
}

internal sealed record CrossoverNativeMagicTarget(int HostSlot, NativeBattleContactHalf Contact);

internal sealed record CrossoverNativeMagicPresentationState(CrossoverNativeCastState Cast, NativeBattleAuxiliaryState Auxiliary, NativeBattleModuleState Modules, NativeBattleEffectTextureState Textures, NativeBattleModelTextureBinding BodyTextures, ImmutableArray<byte> TextureAnimations, NativeCrtRandomState Random, int HostTarget, NativeBattleContactHalf Contact)
{
    public ImmutableArray<CrossoverNativeMagicTarget> Targets { get; init; } = [];
    public ImmutableArray<CrossoverNativeMagicTarget> Contacts { get; init; } = [];
    public ImmutableArray<CrossoverNativeMagicTarget> BoundTargets => Targets.IsEmpty ? [new(HostTarget, Contact)] : Targets;
    public ImmutableArray<CrossoverNativeMagicTarget> BoundContacts => Contacts.IsEmpty ? BoundTargets : Contacts;
    public int PublishedContacts { get; init; }
    public ImmutableArray<int> PublishedContactOrdinals { get; init; } = [];
    public ushort Ability { get; init; }
    public byte Command { get; init; }
    public BattleNativeAction? Action { get; init; }
    public BattleLimitFamily? SourceLimitFamily { get; init; }
    public NativeGlobalRandomState? GlobalRandom { get; init; }
    public NativeBattleCameraPose? InitialHostCamera { get; init; }
    [JsonIgnore]
    public bool HostedScan { get; init; }
    [JsonIgnore]
    public NativeBattleCameraPose? RenderCamera { get; init; }
    [JsonIgnore]
    public NativeBattleCameraProjection? RenderProjection { get; init; }
    public NativeBattleSequenceProcessGlobals? InheritedSequenceGlobals { get; init; }
    [JsonIgnore]
    public NativeBattleEffectPresentation? Effect { get; init; }
    [JsonIgnore]
    public NativeBattleArenaHost? Arena { get; init; }
    public ImmutableArray<NativeBattleModuleDraw> Draws { get; init; } = [];
    public bool ContinueBackground { get; init; }
    public bool ReinvokePending { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestGuardianBoost? GuardianBoost { get; init; }
    public bool Complete => !ContinueBackground && Cast.Complete && Effect?.GuardianCameraBusy != true && (Cast.RetainsProcess || Auxiliary.Head is null && Modules.Head is null) && EffectComplete;
    public bool EffectComplete => !ReinvokePending && (Cast.Phase >= 7 || Effect is { Invoked: true } effect && (Cast.RetainsProcess || Cast.ImmediateInvocation ? effect.ServiceComplete : effect.Complete));
    [JsonIgnore]
    public NativeBattleLogicalOrdering? Ordering => Effect?.Graphics.PrimitiveFrame?.Pending;
    [JsonIgnore]
    public NativeBattleEffectMemory? Memory => Effect?.Memory;
    public NativeBattleStageColor StageColor => Effect?.StageColor ?? default;
    public short StageDepth => StageColor.Depth;
    public short ViewTranslationY => Effect?.ViewTranslationY ?? 0;
    public ImmutableArray<CrossoverNativeMagicParticipant> ParticipantBindings { get; init; } = [];
    public ImmutableArray<CrossoverNativeMagicParticipant> BoundParticipants => ParticipantBindings;
    public ImmutableArray<int> SuppressedForeignSlots => Effect is { } effect ? BoundParticipants.Where(participant => (effect.Graphics.ActorModels.Get(participant.Owner).Flags0 & 4) != 0).Select(participant => participant.HostSlot).ToImmutableArray() : [];
    [JsonIgnore]
    public NativeBattleModelAliases? Aliases { get; init; }
    [JsonIgnore]
    public BattleModelRoster? Roster { get; init; }
}

// Only a mixed cast uses foreign actor keys. Other battle snapshot formats own their own model references.
internal sealed class CrossoverNativeMagicSnapshotConverter : JsonConverter<CrossoverNativeMagicPresentationState>
{
    private sealed record SavedOwner(BattleSide Side, BattleForeignPresentationKey? Presentation);

    private sealed class OwnerConverter : JsonConverter<BattleModelOwner>
    {
        public override BattleModelOwner? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            SavedOwner owner = JsonSerializer.Deserialize<SavedOwner>(ref reader, options) ?? throw new JsonException("Missing mixed model owner.");
            // Earlier snapshots wrote Side alone. Restore rebinds those recipients and participants by host slot.
            if (owner.Presentation is null)
            {
                return null;
            }
            return owner.Side switch
            {
                BattleSide.Allies => new BattleForeignPartyModel(owner.Presentation),
                BattleSide.Enemies => new BattleForeignEnemyModel(owner.Presentation),
                _ => throw new JsonException("Invalid mixed model side.")
            };
        }

        public override void Write(Utf8JsonWriter writer, BattleModelOwner value, JsonSerializerOptions options)
        {
            BattleForeignPresentationKey key = value switch
            {
                BattleForeignPartyModel party => party.Presentation,
                BattleForeignEnemyModel enemy => enemy.Presentation,
                _ => throw new JsonException("Mixed presentation requires a foreign model owner.")
            };
            JsonSerializer.Serialize(writer, new SavedOwner(value.Side, key), options);
        }
    }

    private static readonly OwnerConverter Owners = new();

    public override CrossoverNativeMagicPresentationState Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return JsonSerializer.Deserialize<CrossoverNativeMagicPresentationState>(ref reader, new JsonSerializerOptions(options) { Converters = { Owners } }) ?? throw new JsonException("Missing mixed presentation.");
    }

    public override void Write(Utf8JsonWriter writer, CrossoverNativeMagicPresentationState value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value, new JsonSerializerOptions(options) { Converters = { Owners } });
    }
}

internal sealed record CrossoverNativeMagicPresentationStep(CrossoverNativeMagicPresentationState State, bool Contact, ImmutableArray<NativeBattleModuleDraw> Sounds)
{
    public bool OperationContact { get; init; }
    public NativeVibrationProcessState? VibrationProcess { get; init; }
    public ImmutableArray<int> ContactTargets { get; init; } = [];
    public ImmutableArray<int> ContactOrdinals { get; init; } = [];
    public ImmutableArray<NativeBattleModuleSound> EffectSounds { get; init; } = [];
    public ImmutableArray<NativeBattleForeignSequenceRequest> Sequences { get; init; } = [];
}

internal sealed class CrossoverNativePreflightParticipants
{
    private readonly Dictionary<(int Slot, BattleModelOwner Owner), NativeBattleForeignActor> actors = [];

    internal static NativeBattleForeignActor Read(CrossoverNativePreflightParticipants? snapshot, int slot, BattleModelOwner owner, Func<NativeBattleForeignActor> read)
    {
        if (snapshot is null)
        {
            return read();
        }
        if (!snapshot.actors.TryGetValue((slot, owner), out NativeBattleForeignActor? actor))
        {
            actor = read().MaterializeGeometry();
            snapshot.actors.Add((slot, owner), actor);
        }
        return actor;
    }
}

/// <summary>Original command casting and the shared FFVIII effect dispatcher on the host presentation clock.</summary>
internal sealed class CrossoverNativeMagicPresentation(GameAssets game, NativeBattleGraphicsResource resource, Func<NativeBattlePrimitiveTables> readPrimitiveTables, Func<NativeSoftwarePrimitiveTable> readSoftwareTable, CrossoverNativeMagicPresentation.StandingInputs? standing, int sourceSlot, Func<int, BattleModelOwner> readOwner, Func<ImmutableArray<int>>? readParticipants, Func<int, BattleModelOwner, NativeBattleForeignActor>? readParticipantGeometry, Func<NativeBattleEffectSceneContext>? readSceneContext, Func<int>? readPartyActorCount, ImmutableArray<BattleNativeRenzokukenResource> sourcePrograms)
{
    private const int MaximumProbeCallbacks = 4096;
    internal sealed record StandingInputs(NativeBattleGraphicsRules Rules, NativeBattlePrimitiveTables PrimitiveTables, ImmutableArray<byte> Sequences, ImmutableArray<NativeBattleModuleResource> Sprites, ImmutableArray<BattleNativeRenzokukenResource> SourcePrograms, CrossoverEffectResourceCache? SharedPreparationCache)
    {
        public Func<BattleNativeAction, BattleLimitFamily?, NativeBattleGraphicsResource>? ResolveActionResource { get; init; }
    }
    private readonly ImmutableArray<NativeBattleModuleResource> sprites = standing?.Sprites ?? game.ReadNativeBattleModuleResources();
    private StandingInputs? capturedStanding;
    internal Func<BattleNativeAction, BattleLimitFamily?, NativeBattleGraphicsResource>? ResolveActionResource { private get; set; } = standing?.ResolveActionResource;
    private CrossoverEffectResourceCache? sharedPreparationCache = standing?.SharedPreparationCache;

    internal CrossoverNativeMagicPresentation(GameAssets game, NativeBattleGraphicsResource resource, BattleAssets battle, int sourceSlot, Func<int, BattleModelOwner> readOwner, Func<ImmutableArray<int>>? readParticipants = null, Func<int, BattleModelOwner, NativeBattleForeignActor>? readParticipantGeometry = null, Func<NativeBattleEffectSceneContext>? readSceneContext = null, Func<int>? readPartyActorCount = null, ImmutableArray<BattleNativeRenzokukenResource> sourcePrograms = default)
        : this(game, resource, battle.ReadNativePrimitiveTables, battle.ReadNativeSoftwarePrimitiveTable, null, sourceSlot, readOwner, readParticipants, readParticipantGeometry, readSceneContext, readPartyActorCount, sourcePrograms)
    {
    }

    internal CrossoverNativeMagicPresentation(GameAssets game, NativeBattleGraphicsResource resource, StandingInputs standing, int sourceSlot, Func<int, BattleModelOwner> readOwner, Func<ImmutableArray<int>>? readParticipants = null, Func<int, BattleModelOwner, NativeBattleForeignActor>? readParticipantGeometry = null, Func<NativeBattleEffectSceneContext>? readSceneContext = null, Func<int>? readPartyActorCount = null)
        : this(game, resource, () => standing.PrimitiveTables, game.ReadNativeSoftwarePrimitiveTable, standing, sourceSlot, readOwner, readParticipants, readParticipantGeometry, readSceneContext, readPartyActorCount, standing.SourcePrograms)
    {
    }

    internal StandingInputs CaptureStandingInputs() => standing ?? (capturedStanding ??= new(ReadGraphicsRules(), readPrimitiveTables(), ReadSequences(), sprites, sourcePrograms, sharedPreparationCache) { ResolveActionResource = ResolveActionResource });

    internal void UseSharedPreparationCache(CrossoverEffectResourceCache? cache)
    {
        sharedPreparationCache = cache;
        capturedStanding = null;
    }
    private NativeBattleGraphicsRules ReadGraphicsRules() => standing?.Rules ?? game.ReadNativeBattleGraphicsRules();
    private ImmutableArray<byte> ReadSequences() => standing?.Sequences ?? game.ReadNativeBattleCommandSequences();
    internal byte ReadPlayerCommandSequence(byte command) => NativeBattleActionGraphics.ResolvePlayerSequence(command, 0, 0, ReadSequences());

    internal static NativeBattleActionHeaderSlot CastHeader(BattleNativeAction action, BattleModelOwner owner, int contacts, ImmutableArray<byte> sequences)
    {
        BattleNativePresentationInvocation invocation = action.ReadPresentationInvocation();
        byte sequence = invocation.SourceSequence ?? NativeBattleActionGraphics.ResolvePlayerSequence(invocation.Command, 0, invocation.Argument, sequences);
        return new(owner, invocation.Command, sequence, -1, invocation.Argument, action.MagicId, default, null, contacts, 0)
        {
            PresentationData = action.SplitOnDefeat ? new(action.Element, action.StatusAttack, action.Statuses1, invocation.Command) { SplitOnDefeat = true, SummonEffect = action.SummonEffect } : null
        };
    }

    public CrossoverNativeMagicPresentationState Begin(NativeBattleGraphicsModel source, int hostTarget, NativeCrtRandomState random, NativeBattleContactHalf contact, BattleNativeAction action, NativeGlobalRandomState? globalRandom = null, NativeBattleArenaHost? arena = null, NativeBattleEffectPresentation? retained = null, ImmutableArray<CrossoverNativeMagicParticipant> participantBindings = default, CrossoverNativeMagicPresentationState? processState = null, NativeBattleEffectTextureState? sourceTextures = null, NativeBattleEffectMemory? sourceMemory = null, ImmutableArray<CrossoverNativeMagicTarget> targets = default, ImmutableArray<CrossoverNativeMagicTarget> contacts = default, NativeBattleCameraPose? hostCameraPose = null, BattleLimitFamily? sourceLimitFamily = null)
    {
        if (CrossoverBattleCamera.IsSummon(action) && hostCameraPose is null)
        {
            throw new InvalidDataException("A guardian summon requires its initial host camera.");
        }
        targets = targets.IsDefaultOrEmpty ? [new(hostTarget, contact)] : targets;
        contacts = contacts.IsDefaultOrEmpty ? targets : contacts;
        BattleModelOwner sourceOwner = readOwner(sourceSlot);
        ImmutableArray<CrossoverNativeMagicParticipant> participants = participantBindings.IsDefaultOrEmpty && retained is null
            ? CrossoverNativeMagicParticipant.Bind(targets.Select(target => target.HostSlot).Concat(readParticipants?.Invoke() ?? []).Where(slot => slot != sourceSlot), readOwner)
            : participantBindings.IsDefault ? [] : participantBindings;
        if (participants.Any(participant => participant.HostSlot == sourceSlot || participant.Owner != readOwner(participant.HostSlot)) ||
            targets.Concat(contacts).Any(target => target.Contact.Recipient != (target.HostSlot == sourceSlot ? sourceOwner : participants.SingleOrDefault(participant => participant.HostSlot == target.HostSlot)?.Owner)))
        {
            throw new InvalidDataException("The original presentation target does not belong to its captured host binding.");
        }
        (BattleModelRoster roster, NativeBattleModelAliases aliases) = CreateBindings(sourceOwner, participants);
        NativeBattleGraphicsResource currentResource = retained?.SourceResource ?? ResolveActionResource?.Invoke(action, sourceLimitFamily) ?? resource;
        if (retained is not null)
        {
            source = retained.Source;
        }
        NativeBattleActionHeaderSlot header = CastHeader(action, sourceOwner, contacts.Length, ReadSequences());
        byte command = header.Command;
        uint service = NativeBattleActionGraphics.SelectService(header).Callback;
        NativeBattleEffectTextureState textures;
        if (sourceTextures is not null)
        {
            textures = sourceTextures;
        }
        else if (retained is null)
        {
            (source, textures) = NativeEffectActorTextures.Allocate(source, currentResource);
        }
        else
        {
            textures = retained.Memory.Textures ?? throw new InvalidDataException("The native Limit process lost its texture owner.");
        }
        source = NativeBattlePoseMatrices.PublishShadowBounds5086F0(source, currentResource.PoseSource ?? throw new NotSupportedException("Native source presentation requires its posed skeleton."));
        NativeBattleSummonColors colors = ReadGraphicsRules().SummonColors!;
        source = source with { Color40 = source.Color40 ?? colors.Transition, Color44 = source.Color44 ?? colors.Normal };
        if (retained is null && sourceTextures is null)
        {
            NativeBattleEffectInitializerAsset common = game.ReadNativeCommonEffectTexture();
            (textures, _) = textures.EnqueueTim505E30(new(common.Name, common.Data));
            textures = textures.Drain505D20().State;
        }
        CrossoverNativeCastState cast = CrossoverNativeCastPresentation.Begin(source, currentResource, ReadSequences(), command, header.Action, service, header.Sequence);
        return new(cast, processState?.Auxiliary ?? NativeBattleAuxiliaryState.Clear(), processState?.Modules ?? NativeBattleModuleState.Clear(), textures, source.BodyTextureSlots!, currentResource.TextureAnimations ?? throw new InvalidDataException("Native casting requires the source texture animation table."), random, hostTarget, contact) { InitialHostCamera = hostCameraPose, Ability = action.ActionId, Command = command, Action = action, SourceLimitFamily = sourceLimitFamily, GlobalRandom = globalRandom, Arena = retained?.Arena ?? arena, Effect = retained, ReinvokePending = retained is not null, ParticipantBindings = participants, Targets = targets, Contacts = contacts, Roster = roster, Aliases = aliases, InheritedSequenceGlobals = sourceMemory is null ? null : new(sourceMemory.SequenceSine, sourceMemory.SequenceCosine) };
    }

    private static (BattleModelRoster Roster, NativeBattleModelAliases Aliases) CreateBindings(BattleModelOwner source, ImmutableArray<CrossoverNativeMagicParticipant> participants)
    {
        BattleModelRoster roster = new(participants.OrderBy(participant => participant.Alias is null).ThenBy(participant => participant.Alias is not null && participant.Owner.Side == BattleSide.Enemies).Select(participant => participant.Owner).Prepend(source));
        var aliases = participants.Where(participant => participant.Alias.HasValue).Select(participant => (participant.Alias!.Value, participant.Owner)).Prepend((NativeBattleModelSlot.Decode(0), source));
        return (roster, new(roster, aliases));
    }

    internal static ImmutableArray<int> ReadContactOrdinals(IReadOnlyList<CrossoverNativeMagicTarget> contacts, IReadOnlyList<int> published, ImmutableArray<NativeBattleContactPacket> packets)
    {
        HashSet<int> settled = published.ToHashSet();
        if (settled.Count != published.Count || published.Any(ordinal => ordinal < 0 || ordinal >= contacts.Count))
        {
            throw new InvalidDataException("The native presentation lost its published occurrence ownership.");
        }
        Dictionary<BattleContactOccurrence, int> occurrences = Enumerable.Range(0, contacts.Count).ToDictionary(ordinal => new BattleContactOccurrence(ordinal));
        ImmutableArray<int>.Builder ordinals = ImmutableArray.CreateBuilder<int>();
        foreach (NativeBattleContactPacket packet in packets)
        {
            if (packet.Secondary is not null)
            {
                throw new CrossoverUnsupportedContactException("The native presentation requires a secondary contact operation that this host action cannot represent.");
            }
            if (packet.Occurrence is not { } occurrence || !occurrences.TryGetValue(occurrence, out int ordinal) || contacts[ordinal].Contact.Recipient != packet.Primary.Recipient)
            {
                throw new InvalidDataException("The native process published an unowned physical contact occurrence.");
            }
            if (!settled.Add(ordinal))
            {
                throw new InvalidDataException("The native process repeated a physical contact occurrence.");
            }
            ordinals.Add(ordinal);
        }
        return ordinals.ToImmutable();
    }

    public bool TryPreflight(CrossoverNativeMagicPresentationState source, Func<NativeBattleModuleAnchor> readTargetAnchor, Func<NativeBattleModelTransform> readTargetTransform, NativeBattleCameraProjection projection, Func<CrossoverNativeForeignTarget>? readForeign, out string? reason, Func<int, CrossoverNativeForeignTarget>? readGroupForeign = null)
    {
        return TryPreflightCaptured(source, readTargetAnchor, readTargetTransform, projection, readForeign, out reason, readGroupForeign, default);
    }

    internal bool TryPreflightCaptured(CrossoverNativeMagicPresentationState source, Func<NativeBattleModuleAnchor> readTargetAnchor, Func<NativeBattleModelTransform> readTargetTransform, NativeBattleCameraProjection projection, Func<CrossoverNativeForeignTarget>? readForeign, out string? reason, Func<int, CrossoverNativeForeignTarget>? readGroupForeign, CancellationToken cancellation)
    {
        using Preflight probe = BeginPreflight(source, readTargetAnchor, readTargetTransform, projection, readForeign, readGroupForeign);
        reason = probe.Finish(cancellation);
        return reason is null;
    }

    internal CrossoverNativeMagicPresentation WithProbeReaders(Func<int, BattleModelOwner> owner, Func<ImmutableArray<int>> participants, Func<int, BattleModelOwner, NativeBattleForeignActor> actor, Func<NativeBattleEffectSceneContext> scene, Func<int> partyCount)
    {
        return new(game, resource, readPrimitiveTables, readSoftwareTable, standing, sourceSlot, owner, participants, actor, scene, partyCount, sourcePrograms) { sharedPreparationCache = sharedPreparationCache, ResolveActionResource = ResolveActionResource };
    }

    internal Preflight BeginPreflight(CrossoverNativeMagicPresentationState source, Func<NativeBattleModuleAnchor> readTargetAnchor, Func<NativeBattleModelTransform> readTargetTransform, NativeBattleCameraProjection projection, Func<CrossoverNativeForeignTarget>? readForeign, Func<int, CrossoverNativeForeignTarget>? readGroupForeign,
        Func<BattleModelOwner, NativeBattleForeignActor>? readRetainedActor = null, Func<ImmutableArray<NativeBattleModelTransform>>? readOpposingTransforms = null)
    {
        NativeBattleEffectPresentation? retained = readRetainedActor is null ? source.Effect?.Fork() : source.Effect?.ForkWithHostReaders(readRetainedActor, readOpposingTransforms);
        CrossoverNativeMagicPresentationState probe = source with { Cast = retained is null ? source.Cast : source.Cast with { Model = retained.Source }, Auxiliary = retained is null ? source.Auxiliary : NativeBattleEffectComponentStorage.Fork(source.Auxiliary), Modules = retained is null ? source.Modules : NativeBattleEffectComponentStorage.Fork(source.Modules), Effect = retained, Arena = retained?.Arena ?? source.Arena?.Fork(), Textures = retained?.Memory.Textures ?? NativeBattleEffectComponentStorage.Restore(NativeBattleEffectComponentStorage.Capture(source.Textures)) };
        return new(probe, (state, participants) => Advance(state, readTargetAnchor, readTargetTransform, projection, readForeign, readGroupForeign, participants).State);
    }

    internal sealed class Preflight(CrossoverNativeMagicPresentationState initial, Func<CrossoverNativeMagicPresentationState, CrossoverNativePreflightParticipants, CrossoverNativeMagicPresentationState> step) : IDisposable
    {
        private readonly CrossoverNativePreflightParticipants participants = new();
        private CrossoverNativeMagicPresentationState probe = initial;
        private int callbacks;
        private bool complete;
        public string? Reason { get; private set; }

        internal string? Finish(CancellationToken cancellation = default)
        {
            Advance(MaximumProbeCallbacks, cancellation);
            return Reason;
        }

        internal bool Advance(int budget, CancellationToken cancellation = default)
        {
            try
            {
                for (int count = 0; count < budget && !complete; count++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (probe.Effect is { ScanViewerVisible: true } scan)
                    {
                        scan.PublishScanInput(0x40);
                    }
                    probe = step(probe, participants);
                    if (probe.Complete)
                    {
                        Reason = probe.Action?.PresentationOnly == true || probe.PublishedContacts == probe.BoundContacts.Length ? null : "The native presentation did not publish every planned contact occurrence.";
                        complete = true;
                    }
                    else if (++callbacks == MaximumProbeCallbacks)
                    {
                        Reason = $"The native presentation did not complete within {MaximumProbeCallbacks} callbacks using the available host services.";
                        complete = true;
                    }
                }
            }
            catch (Exception error) when (error is NotSupportedException or InvalidDataException or InvalidOperationException or OverflowException or ArgumentException)
            {
                Reason = error.InnerException is null ? error.Message : $"{error.Message} {error.GetBaseException().Message}";
                complete = true;
            }
            return complete;
        }

        public void Dispose()
        {
            probe.Effect?.Dispose();
            probe.Arena?.ClearPresentation();
        }
    }

    public CrossoverNativeMagicPresentationStep Advance(CrossoverNativeMagicPresentationState source, Func<NativeBattleModuleAnchor> readTargetAnchor, Func<NativeBattleModelTransform> readTargetTransform, NativeBattleCameraProjection? projection = null, Func<CrossoverNativeForeignTarget>? readForeign = null, Func<int, CrossoverNativeForeignTarget>? readGroupForeign = null, NativeVibrationProcessState? hostVibration = null, VibrationProfileCatalog? vibrationProfiles = null)
    {
        return Advance(source, readTargetAnchor, readTargetTransform, projection, readForeign, readGroupForeign, null, hostVibration, vibrationProfiles);
    }

    private CrossoverNativeMagicPresentationStep Advance(CrossoverNativeMagicPresentationState source, Func<NativeBattleModuleAnchor> readTargetAnchor, Func<NativeBattleModelTransform> readTargetTransform, NativeBattleCameraProjection? projection, Func<CrossoverNativeForeignTarget>? readForeign, Func<int, CrossoverNativeForeignTarget>? readGroupForeign, CrossoverNativePreflightParticipants? participants, NativeVibrationProcessState? hostVibration = null, VibrationProfileCatalog? vibrationProfiles = null)
    {
        using IDisposable? nativeDrawArea = source.InitialHostCamera is not null ? BattleSceneVisibleArea.BeginNativeDrawArea() : null;
        if (source.Complete)
        {
            return new(source, false, []);
        }
        BattleNativeAction action = source.Action ?? throw new InvalidDataException("The selected presentation has no original kernel action record.");
        NativeBattleGraphicsResource selectedResource = ResolveActionResource?.Invoke(action, source.SourceLimitFamily) ?? resource;
        BattleModelOwner sourceOwner = readOwner(sourceSlot);
        (BattleModelRoster roster, NativeBattleModelAliases aliases) = source.Roster is { } capturedRoster && source.Aliases is { } capturedAliases
            ? (capturedRoster, capturedAliases)
            : CreateBindings(sourceOwner, source.BoundParticipants);
        CrossoverNativeCastState cast = source.Cast;
        if (cast.ServiceCallback == 0x50BD80)
        {
            // This original control service publishes its retained contacts without allocating an effect.
            CrossoverNativeMagicPresentationState completed = source with { Cast = cast with { Phase = 8, ReturnedToStanding = true }, PublishedContacts = source.BoundContacts.Length, PublishedContactOrdinals = [.. Enumerable.Range(0, source.BoundContacts.Length)] };
            return new(completed, true, []) { ContactTargets = [.. source.BoundContacts.Select(target => target.HostSlot)], ContactOrdinals = completed.PublishedContactOrdinals };
        }
        NativeBattleAuxiliaryState auxiliary = source.Auxiliary;
        NativeBattleModuleState modules = source.Modules;
        NativeBattleEffectTextureState textures = source.Textures;
        NativeCrtRandomState random = source.Random;
        ImmutableArray<byte> motion = source.TextureAnimations;
        NativeBattleEffectPresentation? effect = source.Effect;
        if (hostVibration is not null && effect is not null)
        {
            effect.BindHostVibration(hostVibration);
        }
        CrossoverGuestGuardianBoost? boost = source.GuardianBoost;
        for (int pollIndex = 1; pollIndex < BattlePresentationTiming.NativeUiServicePollsPerCallback && boost?.Widget is not null; pollIndex++)
        {
            boost = boost.Advance();
        }
        if ((cast.GuardianInvocation || cast.ServiceCallback == 0x50A9A0) && effect is null)
        {
            PrepareEffect(true);
        }
        cast = CrossoverNativeCastPresentation.SelectPendingSequence(cast, effect?.SourceResource ?? selectedResource);
        byte precedingPhase = cast.Phase;
        CrossoverNativeCastPoll poll = CrossoverNativeCastPresentation.Poll(cast, modules.PublishedCount != 0 || cast.Phase == 3 && effect?.GuardianCameraBusy == true, source.EffectComplete);
        cast = poll.State;
        if (cast.GuardianInvocation && precedingPhase == 7 && cast.Phase == 8)
        {
            effect!.ResumeGuardianScene();
        }
        if (poll.InvokeEffect)
        {
            boost = boost?.Register(action.ActionId);
            if (effect is null || source.ReinvokePending)
            {
                PrepareEffect(false);
            }
            else
            {
                effect.Invoke(cast.Model, random, textures);
                cast = cast with { Model = effect.Source };
                textures = effect.Memory.Textures!;
                random = effect.Random;
            }
        }
        if (poll.ReloadSourceResources)
        {
            (effect ?? throw new InvalidDataException("Native invocation lost its source resource owner.")).ReloadSourceResources();
            cast = cast with { Model = effect.Source };
            textures = effect.Memory.Textures!;
        }

        auxiliary = auxiliary.Advance(new()
        {
            ReadModel = ReadSource,
            ApplyTexture = (_, selector, variant) => ApplyTexture(selector, variant),
            RestoreTextureBlink = actor => cast = cast with { Model = ReadSource(actor) with { Flags0 = (ushort)(cast.Model.Flags0 | 0x400) } }
        }).State;
        NativeBattleModuleStep shared = modules.Advance(new(0)
        {
            Resources = sprites,
            ModelAliases = aliases,
            CrtRandom = random,
            ReadModelAnchor = actor => NativeBattlePoseMatrices.ReadAnchor(ReadSource(actor), (effect?.SourceResource ?? selectedResource).PoseSource!),
            ReadModelTransform = actor => ReadSource(actor).Transform!,
            ReadModelBone = (actor, bone, fraction) => NativeBattlePoseMatrices.ReadBone(ReadSource(actor), (effect?.SourceResource ?? selectedResource).PoseSource!, bone, fraction),
            TransformModelPosition = (actor, local) => NativeBattlePoseMatrices.TransformModulePosition570CC0(ReadSource(actor), local)
        });
        modules = shared.State;
        random = shared.CrtRandomAfter!;
        ImmutableArray<NativeBattleModuleDraw> draws = shared.Draws.Where(draw => draw.Kind != NativeBattleModuleDrawKind.Sound).ToImmutableArray();
        ImmutableArray<NativeBattleModuleSound> effectSounds = [];
        ImmutableArray<NativeBattleForeignSequenceRequest> sequences = [];
        bool contact = false;
        bool operationContact = false;
        ImmutableArray<int>.Builder contactTargets = ImmutableArray.CreateBuilder<int>();
        ImmutableArray<int>.Builder contactOrdinals = ImmutableArray.CreateBuilder<int>();
        ImmutableArray<int> previousOrdinals = source.PublishedContactOrdinals.IsEmpty && source.PublishedContacts != 0 ? Enumerable.Range(0, source.PublishedContacts).ToImmutableArray() : source.PublishedContactOrdinals;
        if (previousOrdinals.Length != source.PublishedContacts)
        {
            throw new InvalidDataException("The native presentation contact count conflicts with its settled occurrence identities.");
        }
        NativeBattleCameraPose? renderCamera = source.RenderCamera;
        NativeBattleCameraProjection? renderProjection = source.RenderProjection;
        if (source.InitialHostCamera is not null && effect is not null)
        {
            renderCamera = effect.CinematicCamera ?? effect.InitialHostCameraPose;
            renderProjection = effect.Projection;
            effect.AdvanceGuardianScene(!effect.Invoked || effect.Complete);
        }
        if (effect is { Invoked: true, Complete: false })
        {
            CollectNativeStep(effect.Advance(cast.Model, random, projection ?? throw new NotSupportedException("Native effects require the current host camera."), ForeignActors(), textures));
        }
        if (cast.GuardianInvocation)
        {
            NativeBattleSummonColors colors = ReadGraphicsRules().SummonColors!;
            NativeBattleGraphicsModel model = NativeBattleGraphicsModels.AdvanceAppearance(cast.Model, false, colors);
            if (model.Kind5 == 3)
            {
                model = NativeBattleModelFade.Advance50C410(model, false, colors);
            }
            if (model.Kind5 == 4)
            {
                model = NativeBattleModelFade.Advance50C560(model, false, colors);
            }
            cast = cast with { Model = NativeBattleSummonModels.Advance(model, false, colors) };
        }
        NativeBattleGraphicsResource currentResource = effect?.SourceResource ?? selectedResource;
        (cast, _) = CrossoverNativeCastPresentation.AdvanceModel(sourceOwner, cast, currentResource, new(0, 0)
        {
            GlobalRandom = effect is null ? null : () => effect.NextGlobalRandom(),
            ReadModelExternal = effect is null ? null : (current, variable) => effect.ReadSourceVariable(current, variable),
            WriteExternal = effect is null ? null : (variable, value) => effect.WriteSourceVariable(variable, value),
            WriteModelExternal = effect is null ? null : (current, variable, value) => effect.WriteSourceTargetVariable(current, variable, value),
            ScheduleTextureAnimation = (program, sequence) => auxiliary = auxiliary.AppendTextureAnimation(sourceOwner, sequence, program, aliases),
            ApplyTexture = ApplyTexture,
            ScheduleModelEffect = selected => modules = modules.AppendModelEffect(sourceOwner, selected, aliases),
            AdvanceTexture = (_, selector) =>
            {
                NativeBattleTextureMotionStep step = NativeBattleTextureMotion.Advance50C950(motion, cast.Model.TextureAllocationMask, selector, true);
                motion = step.Source;
                foreach (NativeBattleTextureCopy copy in step.Copies)
                {
                    Copy(copy);
                }
            }
        }, selectedResource);
        effect?.PublishSource(sourceOwner, cast.Model);
        if (boost?.Widget is not null)
        {
            uint duration = ReadGraphicsRules().UiPublicationDuration ?? throw new InvalidDataException("Guardian Force Boost requires the original UI publication period.");
            boost = boost.Advance(duration);
        }
        if (cast.GuardianInvocation && cast.Complete && effect is { Invoked: true, Complete: true, GuardianCameraBusy: false })
        {
            CollectNativeStep(effect.CompleteInvocation(), false);
        }
        textures = textures.Drain505D20().State;
        return new(source with { RenderCamera = renderCamera, RenderProjection = renderProjection, Cast = cast, Auxiliary = auxiliary, Modules = modules, Textures = textures, TextureAnimations = motion, Random = random, GlobalRandom = effect?.GlobalRandom ?? source.GlobalRandom, Effect = effect, BodyTextures = cast.Model.BodyTextureSlots ?? source.BodyTextures, Draws = draws, PublishedContacts = source.PublishedContacts + contactOrdinals.Count, PublishedContactOrdinals = previousOrdinals.AddRange(contactOrdinals), ReinvokePending = false, GuardianBoost = boost }, contact, shared.Draws.Where(draw => draw.Kind == NativeBattleModuleDrawKind.Sound).ToImmutableArray()) { EffectSounds = effectSounds, ContactTargets = contactTargets.ToImmutable(), ContactOrdinals = contactOrdinals.ToImmutable(), Sequences = sequences, OperationContact = operationContact, VibrationProcess = hostVibration is not null && !ReferenceEquals(hostVibration, effect?.VibrationProcess) ? effect?.VibrationProcess : null };

        void CollectNativeStep(NativeBattleEffectPresentationStep next, bool advanceSource = true)
        {
            NativeBattleEffectPresentation current = effect ?? throw new InvalidDataException("The native presentation lost its process owner.");
            if (advanceSource)
            {
                cast = cast with { Model = current.Source };
                textures = current.Memory.Textures!;
                random = current.Random;
                if (!current.IsGuardianSummon)
                {
                    draws = draws.AddRange(current.Graphics.ModuleDraws.Where(draw => draw.Kind != NativeBattleModuleDrawKind.Sound));
                }
            }
            contact |= !action.PresentationOnly && !next.Contacts.IsEmpty;
            operationContact |= action.PresentationOnly && action.Command is 7 or 29 && !next.Contacts.IsEmpty;
            foreach (int ordinal in action.PresentationOnly ? [] : ReadContactOrdinals(source.BoundContacts, previousOrdinals.AddRange(contactOrdinals), next.Contacts))
            {
                CrossoverNativeMagicTarget target = source.BoundContacts[ordinal];
                contactTargets.Add(target.HostSlot);
                contactOrdinals.Add(ordinal);
            }
            effectSounds = effectSounds.AddRange(next.Sounds);
            sequences = sequences.AddRange(next.Sequences);
        }

        void PrepareEffect(bool defer)
        {
            NativeBattleActionPacketsState packets = NativeBattleActionPacketsState.Create(roster, NativeBattleRetainedActionPackets.FromColdLoaderStorage(new byte[640], new byte[1176]), aliases);
            NativeBattleActionHeaderSlot castHeader = CastHeader(action, sourceOwner, source.BoundContacts.Length, ReadSequences());
            byte command = castHeader.Command;
            (packets, _) = packets.Prepare(new(sourceOwner, command, castHeader.Sequence, -1, castHeader.Action, castHeader.Effect, null) { PresentationData = castHeader.PresentationData });
            foreach (CrossoverNativeMagicTarget target in source.BoundContacts)
            {
                NativeBattleContactHalf? secondary = action.PresentationSecondarySource ? new(sourceOwner, 0, 1, 0, 0, 0, 0) : null;
                (packets, _) = packets.AppendContact(new(target.Contact, secondary));
            }
            (packets, BattleActionHeaderReference header) = packets.Publish(source.BoundContacts.Length);
            BattleModelTargets targets = BattleModelTargets.From(roster.Owners.Where(owner => source.BoundContacts.Any(target => target.Contact.Recipient == owner)));
            NativeBattleEffectParameters parameters = new(sourceOwner, 0, targets, header, 0, 0) { Parameter80 = command is 11 or 14 ? (byte)0 : null };
            if (effect is not null && source.ReinvokePending)
            {
                effect.ReinvokeDirect(packets, cast.Model, random, textures, parameters, ForeignActors());
                cast = cast with { Model = effect.Source };
                textures = effect.Memory.Textures!;
                random = effect.Random;
                return;
            }
            NativeBattleGraphicsDefinition graphics = new(ReadGraphicsRules(), [new("source", checked((byte)cast.Model.ModelId4!.Value), selectedResource)], []) { PrimitiveTables = readPrimitiveTables(), SoftwarePrimitiveTable = readSoftwareTable(), PrimitiveCapabilities = NativeBattlePrimitiveCapabilities.PrimaryRgba8() };
            NativeBattleColdPresentationTemplate? coldTemplate = sharedPreparationCache?.ReadColdTemplate(game);
            BattleDefinition definition = new() { NativeEffectMeshes = source.InitialHostCamera is null ? [] : game.ReadNativeEffectMeshes(), NativeDefensiveResources = source.InitialHostCamera is null ? [] : game.ReadNativeBattleDefensiveResources(), NativeModuleResources = sprites, NativeEffectCatalog = sharedPreparationCache?.ReadEffectCatalog(game, action.MagicId) ?? game.ReadNativeEffectCatalogForEffects([action.MagicId]), NativeCommonEffectTexture = game.ReadNativeCommonEffectTexture(), NativeCommandSequences = ReadSequences(), NativeGlobalRandom = source.GlobalRandom, NativeRetainedMemory = coldTemplate is null ? game.ReadColdProcessNativeBattleMemory() : null, NativeRenzokukenResources = sourcePrograms.IsDefault ? [] : sourcePrograms, NativeVibrationProcess = hostVibration };
            if (source.HostedScan)
            {
                NativeInputConfiguration input = game.ReadNewGameInputConfiguration();
                definition = definition with { NativeSavedOptions = input.Options, NativeInputButtonMap = input.ButtonMap };
            }
            BattlePresentationResources resources = new(definition, graphics, coldTemplate: coldTemplate) { VibrationProfiles = vibrationProfiles ?? VibrationProfileCatalog.BuiltIn };
            effect = new(new(resources, cast.Model, selectedResource, new NativeBattleEffectInvocation.Combat(packets, parameters), action.MagicId, textures, random, projection ?? throw new NotSupportedException("Native effects require the current host camera."), ForeignActors())
            {
                GuardianSummon = CrossoverBattleCamera.IsSummon(action),
                HostOwnsScanResults = source.HostedScan,
                CameraMode = source.InitialHostCamera is not null ? NativeBattleEffectCameraMode.NativeCinematic : NativeBattleEffectCameraMode.Hold,
                HostCameraPose = source.InitialHostCamera,
                Arena = source.Arena,
                SceneContext = readSceneContext?.Invoke() ?? new(NativeBattleSummonFloorMode.BelowTargetPlane, NativeBattleTargetBoundsMode.AllContacts) { MirroredSurfaceMode = NativeBattleMirroredSurfaceMode.InitialCapture },
                RibbonProjectionPolicy = NativeBattleRibbonProjectionPolicy.IndependentGeometricRuns,
                ModelTransformPolicy = NativeBattleEffectModelTransformPolicy.HostActorRelative,
                DeferInvocation = defer,
                PartyActorCount = readPartyActorCount?.Invoke() ?? (readParticipants is null ? null : source.BoundParticipants.Count(participant => participant.Owner.Side == BattleSide.Allies) + 1),
                InitialMusicGain = 127,
                SequenceGlobals = source.InheritedSequenceGlobals
            });
            cast = cast with { Model = effect.Source };
            textures = effect.Memory.Textures!;
            random = effect.Random;
        }

        ImmutableArray<NativeBattleForeignActor> ForeignActors()
        {
            ImmutableArray<NativeBattleForeignActor>.Builder actors = ImmutableArray.CreateBuilder<NativeBattleForeignActor>();
            foreach (CrossoverNativeMagicTarget target in source.BoundTargets)
            {
                if (target.Contact.Recipient == sourceOwner)
                {
                    continue;
                }
                Func<CrossoverNativeForeignTarget>? geometry = readGroupForeign is not null ? () => readGroupForeign(target.HostSlot) : readForeign;
                if (geometry is not null)
                {
                    actors.Add(CrossoverNativePreflightParticipants.Read(participants, target.HostSlot, target.Contact.Recipient, () =>
                    {
                        CrossoverNativeForeignTarget foreign = geometry();
                        return foreign.ToActor(target.Contact.Recipient) with { ReadGeometry = () => foreign.Anchors };
                    }));
                    continue;
                }
                if (readParticipantGeometry is not null)
                {
                    actors.Add(CrossoverNativePreflightParticipants.Read(participants, target.HostSlot, target.Contact.Recipient, () => readParticipantGeometry(target.HostSlot, target.Contact.Recipient)));
                    continue;
                }
                NativeBattleModuleAnchor anchor = readTargetAnchor();
                NativeBattleModelTransform transform = readTargetTransform();
                actors.Add(new(target.Contact.Recipient, transform, anchor, (selector, fraction) => CrossoverNativeForeignTarget.ReadSemanticBone(selector, fraction, new(anchor.X, anchor.Y, anchor.Z), () => throw new NotSupportedException("The host target has no posed root geometry provider."))));
            }
            foreach (CrossoverNativeMagicParticipant participant in source.BoundParticipants.Where(participant => source.BoundTargets.All(target => target.HostSlot != participant.HostSlot)))
            {
                actors.Add(CrossoverNativePreflightParticipants.Read(participants, participant.HostSlot, participant.Owner, () => (readParticipantGeometry ?? throw new NotSupportedException("The host has no geometry owner for its other presentation participants."))(participant.HostSlot, participant.Owner)));
            }
            return actors.ToImmutable();
        }

        NativeBattleGraphicsModel ReadSource(BattleModelOwner actor) => actor == sourceOwner ? cast.Model : throw new NotSupportedException("The source casting program requested an unbound actor.");

        void ApplyTexture(byte selector, int variant)
        {
            if (NativeBattleTextureMotion.Plan50C780(motion, cast.Model.TextureAllocationMask, selector, variant) is { } copy)
            {
                Copy(copy);
            }
        }

        void Copy(NativeBattleTextureCopy copy)
        {
            textures = textures.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY);
        }
    }

    public static CrossoverNativeMagicPresentationState Capture(CrossoverNativeMagicPresentationState source)
    {
        if (source.Effect is not null || source.HostedScan)
        {
            throw new NotSupportedException("Live crossover battle presentation cannot be saved.");
        }
        return source with { Textures = NativeBattleEffectComponentStorage.Capture(source.Textures) };
    }

    public static CrossoverNativeMagicPresentationState Restore(CrossoverNativeMagicPresentationState source, Func<int, BattleModelOwner> readOwner)
    {
        if (source.Effect is not null || source.Cast.Phase == 6)
        {
            throw new NotSupportedException("This live guest effect uses a previous execution continuation contract. Resume a field or world save instead.");
        }
        BattleModelOwner Bind(int slot, BattleModelOwner? saved)
        {
            BattleModelOwner owner = readOwner(slot);
            if (saved is not null && saved != owner)
            {
                throw new InvalidDataException("The saved cast model no longer belongs to its mixed battle slot.");
            }
            return owner;
        }

        NativeBattleContactHalf BindContact(int slot, NativeBattleContactHalf contact)
        {
            return contact with { Recipient = Bind(slot, contact.Recipient) };
        }

        CrossoverNativeMagicTarget BindTarget(CrossoverNativeMagicTarget target)
        {
            return target with { Contact = BindContact(target.HostSlot, target.Contact) };
        }

        return source with
        {
            Textures = NativeBattleEffectComponentStorage.Restore(source.Textures),
            Contact = BindContact(source.HostTarget, source.Contact),
            Targets = source.Targets.Select(BindTarget).ToImmutableArray(),
            Contacts = source.Contacts.Select(BindTarget).ToImmutableArray(),
            ParticipantBindings = source.ParticipantBindings.Select(participant => participant with { Owner = Bind(participant.HostSlot, participant.Owner) }).ToImmutableArray()
        };
    }
}
