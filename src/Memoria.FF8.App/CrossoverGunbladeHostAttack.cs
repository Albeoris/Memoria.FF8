using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGunbladeHostPlacement(Ff7BattlePosition Anchor, int Yaw)
{
    // Standing body bounds in the first original Cloud and Squall clips.
    public const float OriginToHostScale = Ff7BattleSession.OriginActorToHostScale;
    private const float ActorFootAlignment = OriginToHostScale + 2.0688171f;
    [JsonIgnore]
    public Matrix4x4 Matrix => Matrix4x4.CreateTranslation(0, 0, -2200) * Matrix4x4.CreateScale(OriginToHostScale)
        * Matrix4x4.CreateRotationY(Yaw * MathF.Tau / 4096) * Matrix4x4.CreateTranslation(Anchor.ToVector());

    // Standing animation bounds calibrate the imported actor mesh, not the common scene's ground plane.
    [JsonIgnore]
    public Matrix4x4 ActorMatrix => Matrix * Matrix4x4.CreateTranslation(0, ActorFootAlignment, 0);

    public (NativeBattleVector Target, short Yaw, short TargetScale, int Distance) ResolveContact(Ff7BattlePlacement target, int collisionRadius)
    {
        NativeBattleVector source = new(0, 0, 2200);
        NativeBattleVector nativeTarget = ResolvePosition(target.Position) with { Y = 0 };
        short yaw = checked((short)NativeWorldScriptedPathMath.NativeAngle(source.X - nativeTarget.X, source.Z - nativeTarget.Z));
        //50D300 uses 2000 * modelScale38 / 4096 as the native contact clearance.
        short scale = checked((short)MathF.Round(collisionRadius / OriginToHostScale * 4096 / 2000));
        int distance = NativeBattleActionGeometryRules.ContactDistance(NativeBattleActionGeometryRules.DistanceScale(source, nativeTarget), 4096, scale);
        return (nativeTarget, yaw, scale, distance);
    }

    public Matrix4x4 ResolvePresentationTransform(NativeBattleActionMatrix delta)
    {
        if (delta == NativeBattleForeignModelGeometry.Identity)
        {
            return Matrix4x4.Identity;
        }
        if (!Matrix4x4.Invert(Matrix, out Matrix4x4 hostToOrigin))
        {
            throw new InvalidDataException("The guest model has a singular origin-to-host placement.");
        }
        delta.Validate();
        var r = delta.Rotation;
        Matrix4x4 native = new(r[0] / 4096f, r[3] / 4096f, r[6] / 4096f, 0, r[1] / 4096f, r[4] / 4096f, r[7] / 4096f, 0, r[2] / 4096f, r[5] / 4096f, r[8] / 4096f, 0, delta.X, delta.Y, delta.Z, 1);
        return hostToOrigin * native * Matrix;
    }

    public NativeBattleVector ResolvePosition(Vector3 position)
    {
        if (!Matrix4x4.Invert(Matrix, out Matrix4x4 hostToOrigin))
        {
            throw new InvalidDataException("The guest model has a singular origin-to-host placement.");
        }
        Vector3 native = Vector3.Transform(position, hostToOrigin);
        return new(checked((short)MathF.Round(native.X)), checked((short)MathF.Round(native.Y)), checked((short)MathF.Round(native.Z)));
    }
}

internal sealed record CrossoverGunbladeHostSnapshot(Guid EncounterId, Ff7BattleGuestInvocation? Invocation, long HostTick, long Subticks, bool HalfSubtick, bool PendingPress, CrossoverGunbladeHostPlacement? Placement, CrossoverGunbladePresentationState? Presentation, NativeGlobalRandomState GlobalRandom, NativeBattleAuxiliaryState Auxiliary, short? Sine, short? Cosine, int AdjustedDistance)
{
    public NativeGlobalRandomState? OriginGlobalRandom { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestEquipment? Equipment { get; init; }
    public bool UsesEffectiveEquipment { get; init; }
    public bool Cancelled { get; init; }
    public long? ReactionTick { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleEffectTextureState? IdleTextures { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleVector? EffectTarget { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverPhysicalHostEffectsState? PhysicalEffects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TargetJointCount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte PreviousParticleBone { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ushort? SourceSavedStatuses { get; init; }
}

/// <summary>Runs the selected FFVIII actor's native Attack presentation in the FFVII host.</summary>
internal sealed partial class CrossoverGunbladeHostAttack : IFf7BattleGuestAttack
{
    private static readonly NativeBattleVector Origin = new(0, 0, 2200);
    private readonly CrossoverBattleRoster roster;
    private readonly BattlePartyModelOwner sourceOwner;
    private readonly BattleModelRoster sourceRoster;
    private readonly NativeBattleModelAliases sourceAliases;
    private CrossoverFf8BattleKit kit;
    private readonly BattleModel body;
    private readonly BattleModel? weapon;
    private readonly GameAssets game;
    private readonly NativeBattleGraphicsResource resource;
    private byte CombatStyle => resource.CombatStyleModelId ?? kit.CharacterId;
    private readonly Lazy<NativeBattleGraphicsResource> entryResource;
    private readonly Lazy<NativeBattleGraphicsResource>? victoryResource;
    private readonly string? victoryBank;
    private readonly ImmutableArray<byte> sequences;
    private readonly uint publicationDuration;
    private readonly NativeBattleGraphicsRules graphicsRules;
    private readonly Func<Vector3, byte> readHostPan;
    private readonly Func<SceneCameraPlacement> readHostCamera;
    private readonly Func<int, Vector3>? readHostImpactAnchor;
    private readonly Func<int, int, Vector3>? readHostTargetBone;
    private CrossoverGunbladeHostSnapshot state;

    public CrossoverGunbladeHostAttack(CrossoverBattleRoster roster, CrossoverFf8BattleKit kit, BattleAssets assets, GameAssets game, NativeGlobalRandomState globalRandom, Func<SceneCameraPlacement> readHostCamera, Func<Vector3, byte> readHostPan, CrossoverGunbladeHostSnapshot? snapshot = null, Func<int, Vector3>? readHostImpactAnchor = null, Func<int, int, Vector3>? readHostTargetBone = null)
    {
        roster.Validate();
        if (kit.OpeningCombatUnavailableReason() is { } reason)
        {
            throw new NotSupportedException(reason);
        }
        this.roster = roster;
        this.kit = kit;
        this.game = game;
        this.readHostCamera = readHostCamera;
        this.readHostPan = readHostPan;
        this.readHostImpactAnchor = readHostImpactAnchor;
        this.readHostTargetBone = readHostTargetBone;
        ActorSlot = (roster.Guests.SingleOrDefault(guest => guest.Combat.NativeId == kit.CharacterId) ?? throw new InvalidDataException("The guest Attack kit does not belong to a bound combat actor.")).HostSlot;
        sourceOwner = roster.ReadModelOwner(ActorSlot) as BattlePartyModelOwner ?? throw new InvalidDataException("The guest Attack requires its original party actor.");
        sourceRoster = new([sourceOwner]);
        sourceAliases = new(sourceRoster, [(NativeBattleModelSlot.Decode(checked((byte)ActorSlot)), sourceOwner)]);
        BattleModel loadedBody = assets.LoadPlayerForWeapon(kit.CharacterId, kit.Costume, kit.Weapon);
        BattleModel? loadedWeapon = assets.ResolvePlayerRenderWeapon(kit.CharacterId, kit.Weapon, loadedBody);
        body = BattleAssets.PrepareEditableRenderModel(loadedBody);
        weapon = loadedWeapon is null ? null : BattleAssets.PrepareEditableRenderModel(loadedWeapon);
        resource = assets.ReadNativeGraphicsResource(new() { IsPlayer = true, ModelId = kit.CharacterId, Costume = kit.Costume, WeaponId = kit.Weapon, WeaponProfile = kit.WeaponProfile });
        sequences = game.ReadNativeBattleCommandSequences();
        graphicsRules = game.ReadNativeBattleGraphicsRules();
        // Native model completion keeps the combat bank when the recipient borrows another style.
        entryResource = new(() => CombatStyle == kit.CharacterId ? resource.BindPartyEntryAnimationBank() : resource);
        if (graphicsRules.VictoryModelSections is { } sections && NativeBattleVictoryResources.Section(sections, CombatStyle) is { } victory)
        {
            victoryBank = NativeBattleVictoryResources.Bank(victory.Section);
            victoryResource = new(() => NativeBattleVictoryResources.ReadAnimationBank(assets.ReadNativeBattleFile(NativeBattleVictoryResources.FileId), resource, victory.Section));
        }
        publicationDuration = kit.HasGunblade ? graphicsRules.UiPublicationDuration ?? throw new NotSupportedException("The original guest trigger requires its executable UI publication period.") : 0;
        state = snapshot ?? new(roster.EncounterId, null, 0, 0, false, false, null, null, globalRandom, NativeBattleAuxiliaryState.Clear(), null, null, 0);
        state = state with { OriginGlobalRandom = state.OriginGlobalRandom ?? globalRandom, IdleTextures = state.IdleTextures is { } savedTextures ? NativeBattleEffectComponentStorage.Restore(savedTextures) : null };
        if (snapshot?.Auxiliary.Head is not null)
        {
            NativeBattleAuxiliaryTask RestoreSource(NativeBattleAuxiliaryTask task)
            {
                if ((task.Flags & 1) == 0 || task.Kind is not (NativeBattleAuxiliaryKind.TextureAnimation5057D0 or NativeBattleAuxiliaryKind.SoundParticle50F830))
                {
                    return task;
                }
                if (task.ModelOwner != null && task.ModelOwner != sourceOwner)
                {
                    throw new InvalidDataException("A saved weapon task belongs to another actor.");
                }
                return task with { ModelOwner = sourceOwner };
            }

            state = state with { Auxiliary = state.Auxiliary with { Slots = state.Auxiliary.Slots.Select(RestoreSource).ToImmutableArray() } };
        }
        if (state.EncounterId != roster.EncounterId || state.Invocation is { } active && (active.RequestId != roster.HostRequestId || active.FormationId != roster.HostFormationId || active.ActorSlot != ActorSlot || state.Presentation is null || state.Placement is null || state.HostTick < active.StartedAt))
        {
            throw new InvalidDataException("Saved guest Attack state contradicts its host encounter or pending native presentation.");
        }
        if (state.Invocation is null && (state.EffectTarget is not null || state.PhysicalEffects is not null) || state.PhysicalEffects is not null && state.EffectTarget is null)
        {
            throw new InvalidDataException("Saved physical effects contradict the selected guest action occurrence.");
        }
        if (state.Invocation is { } pending && state.EffectTarget is null && state.Placement is { } savedPlacement && readHostImpactAnchor is not null)
        {
            state = state with { EffectTarget = savedPlacement.ResolvePosition(readHostImpactAnchor(pending.TargetSlot)) };
        }
        if (state.Presentation is { Model: { } savedModel } savedPresentation)
        {
            if (savedModel.ModelId4 != kit.CharacterId || savedModel.FileSelector128 is byte savedWeapon && savedWeapon != resource.LinkedFileSelector128 || savedModel.FileSelector129 is byte savedBody && savedBody != resource.BodyFileSelector129)
            {
                throw new InvalidDataException("Saved guest Attack model contradicts its selected character or equipment.");
            }
            state = state with { Presentation = savedPresentation with { Model = savedModel with { FileSelector128 = resource.LinkedFileSelector128, FileSelector129 = resource.BodyFileSelector129 } } };
        }
    }

    public int ActorSlot { get; }
    internal NativeBattleGraphicsResource StandingResource => resource;
    public Guid EncounterId => roster.EncounterId;
    public Ff7BattleGuestInvocation? Invocation => state.Invocation;
    public long HostTick => state.HostTick;
    public bool ContactPublished => Invocation is not null && state.Presentation?.ContactPublished == true;
    public bool TriggerWindowOpen => GunbladeMode == BattleGunbladeMode.Manual && Invocation is not null && state.Presentation?.TriggerWindowOpen == true;
    public BattleGunbladeMode GunbladeMode { get; init; }
    internal Action<byte>? RequestTriggerVibration { get; set; }
    public CrossoverFf8BattleActorVisual? Visual => state.Placement is { } placement && state.Presentation is { } presentation ? new(body, weapon, PresentModel(presentation.Model), placement.ActorMatrix)
    {
        AnimationBank = presentation.Model.UsesEntryAnimationBank || victoryBank is not null && presentation.Model.ActiveAnimationBank == victoryBank ? IdlePoseResource(presentation.Model) : null,
        BodyTextures = state.IdleTextures is null ? null : presentation.Model.BodyTextureSlots,
        Textures = state.IdleTextures,
        DetachedWeapon = state.PhysicalEffects?.WeaponMatrix,
        ShadowSource = graphicsRules.ShadowSource
    } : null;

    private NativeBattleGraphicsModel PresentModel(NativeBattleGraphicsModel model)
    {
        NativeBattleSummonColors colors = graphicsRules.SummonColors ?? throw new NotSupportedException("Guest presentation requires its selected graphics colors.");
        return PresentModel(model, colors);
    }

    internal static NativeBattleGraphicsModel PresentModel(NativeBattleGraphicsModel model, NativeBattleSummonColors colors)
    {
        return model with { Color40 = model.Color40 ?? colors.Transition, Color44 = model.Color44 ?? (colors.Normal & 0xFFFFFFu) | 0x32000000u, Alpha7 = model.Alpha7 ?? (model.Kind5 == 0 ? (byte?)0 : null) };
    }

    public CrossoverGunbladeHostSnapshot Capture() => state with
    {
        Equipment = kit.Equipment,
        UsesEffectiveEquipment = kit.UsesEffectiveEquipment,
        IdleTextures = state.IdleTextures is { } textures ? NativeBattleEffectComponentStorage.Capture(textures) : null,
        PhysicalEffects = state.PhysicalEffects is { } effects ? CapturePhysicalEffects(effects) : null
    };
    public void ReprojectKit(CrossoverFf8BattleKit current)
    {
        if (current.CharacterId != kit.CharacterId || current.RecordRow != kit.RecordRow || current.Weapon != kit.Weapon || current.Costume != kit.Costume || current.Attack.AttackType != kit.Attack.AttackType)
        {
            throw new InvalidDataException("The updated guest kit contradicts the loaded character or weapon.");
        }
        if (current.OpeningCombatUnavailableReason() is { } reason)
        {
            throw new NotSupportedException(reason);
        }
        kit = current;
    }
    public void ResumeStandingFromCast(NativeBattleGraphicsModel model, long hostTick, long subticks, bool halfSubtick, bool completed = true)
    {
        if (state.Invocation is not null || state.Presentation is null || model.ModelId4 != kit.CharacterId || hostTick < state.HostTick)
        {
            throw new InvalidDataException("The native casting source cannot replace an active Gunblade owner.");
        }
        // The returned pose uses the standing atlas, whose palette slots belong to the previous model.
        NativeBattleGraphicsModel standing = state.Presentation.Model;
        model = model with
        {
            BodyTextureSlots = standing.BodyTextureSlots,
            LinkedTextureSlots = standing.LinkedTextureSlots,
            TextureAllocationMask = standing.TextureAllocationMask,
            TextureResourceIndex = standing.TextureResourceIndex,
            LinkedTextureResourceIndex = standing.LinkedTextureResourceIndex
        };
        state = state with { HostTick = hostTick, Subticks = subticks, HalfSubtick = halfSubtick, Cancelled = !completed, Presentation = state.Presentation with { Model = model, ReturnedToStanding = completed } };
    }
    public bool LastTriggerSound { get; private set; }
    public ImmutableArray<NativeBattleAuxiliaryEmission> LastAuxiliaryEmissions { get; private set; } = [];
    public ImmutableArray<NativeBattleModuleSound> LastModuleSounds { get; private set; } = [];
    public NativeBattleSequenceParticle? LastContactEffect { get; private set; }
    public NativeCrtRandomState? AttackCrtRandom { get; set; }
    public NativeGlobalRandomState GlobalRandom
    {
        get => state.GlobalRandom;
        set => state = state with { GlobalRandom = value };
    }

    public void PrepareStanding(Ff7BattlePlacement source)
    {
        if (state.Presentation is not null)
        {
            return;
        }
        NativeGlobalRandomState random = state.GlobalRandom;
        NativeBattleGraphicsModel model = LoadStanding(ref random);
        // The host placement already turns the source rig into the formation's orientation.
        model = model with { Rotation14 = 0, Flags2 = (ushort)(model.Flags2!.Value & ~4) };
        model = model with { GeometryWorldMatrix = NativeBattlePoseMatrices.PublishGeometryWorldMatrix502AB0(model, resource.PoseSource!) };
        state = state with { Placement = new(Ff7BattlePosition.FromVector(source.Position), source.Yaw), Presentation = new(model, NativeBattleUiServices.Initialize(), null) { ReturnedToStanding = true }, GlobalRandom = random };
    }

    public void AdvanceIdle(long hostTick, uint statuses, long? reactionTick)
    {
        AdvanceIdle(hostTick, statuses, reactionTick, beginEntry: false, victoryPlacement: null);
    }

    public void AdvanceEntry(long hostTick, uint statuses, bool firstVisibleFrame)
    {
        AdvanceIdle(hostTick, statuses, null, firstVisibleFrame, victoryPlacement: null);
    }

    public void AdvanceVictory(long hostTick, uint statuses, Ff7BattlePlacement placement)
    {
        AdvanceIdle(hostTick, statuses, null, beginEntry: false, victoryPlacement: placement);
    }

    private void AdvanceIdle(long hostTick, uint statuses, long? reactionTick, bool beginEntry, Ff7BattlePlacement? victoryPlacement)
    {
        if (state.Presentation is not { } presentation || state.Invocation is not null)
        {
            return;
        }
        BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(state.Subticks, state.HalfSubtick, TimeSpan.FromTicks(HostTime(hostTick) - HostTime(state.HostTick)));
        NativeBattleGraphicsModel model = presentation.Model;
        ushort saved = Ff7GuestBattleStatuses.ToOrigin(statuses);
        uint transient = Ff7GuestBattleStatuses.ToOriginBattle(statuses);
        uint previousFlags = model.Flags8!.Value;
        uint flags = graphicsRules.Project(saved, transient);
        model = model with { Flags8 = flags };
        CrossoverGunbladeHostPlacement? placement = state.Placement;
        NativeBattleAuxiliaryState auxiliary = state.Auxiliary;
        if (victoryPlacement is { } victory)
        {
            if ((flags & 0x1A) != 0)
            {
                return;
            }
            if (model.ActiveAnimationBank is null && model.Sequence != NativeBattleVictoryResources.ResidentSequence)
            {
                placement = new(Ff7BattlePosition.FromVector(victory.Position), victory.Yaw);
                model = model with { Flags8 = flags & 0x400, Rotation14 = 0 };
                if (victoryResource is not null)
                {
                    model = NativeBattleVictoryResources.UseAnimationBank(model) with { ActiveAnimationBank = victoryBank };
                }
                model = NativeBattleSequenceSelections.SelectResource505BC0(model, IdlePoseResource(model), victoryResource is null ? NativeBattleVictoryResources.ResidentSequence : NativeBattleVictoryResources.AlternateSequence);
                presentation = new(model, NativeBattleUiServices.Initialize(), null) { ReturnedToStanding = true };
                clock = clock with { Callbacks = 1 };
                auxiliary = NativeBattleAuxiliaryState.Clear();
            }
            else
            {
                model = model with { Flags8 = flags & 0x400 };
            }
        }
        else if (beginEntry && (flags & 0x1A) == 0)
        {
            NativeBattleGraphicsResource entry = entryResource.Value;
            byte standing = NativeBattleGraphicsModels.PlayerStandingSequence(flags);
            model = NativeBattleSequenceSelections.SelectResource505BC0(model, entry, 8) with
            {
                UsesEntryAnimationBank = !ReferenceEquals(entry, resource),
                Rotation14 = 0,
                SequenceState = model.SequenceState!.InitializeControl5027D0(standing, standing)
            };
            clock = clock with { Callbacks = 1 };
        }
        else if ((flags & 2) != 0)
        {
            if (model.Sequence != 3)
            {
                model = NativeBattleGraphicsModels.SelectSequence(model, 3, overrideStatus: true);
            }
        }
        else if ((previousFlags & 2) != 0)
        {
            (model, byte? immediate) = NativeBattleGraphicsModels.PlanPlayerStanding509C80(model);
            if (immediate is byte standing && (flags & 0x18) == 0)
            {
                model = NativeBattleSequenceSelections.SelectResource505BC0(model, resource, standing);
            }
        }
        else if (reactionTick is not null && reactionTick != state.ReactionTick)
        {
            model = NativeBattleGraphicsModels.SelectSequence(model, 4, overrideStatus: true);
        }
        NativeBattleEffectTextureState? textures = state.IdleTextures;
        if (textures is null && (beginEntry || victoryPlacement is not null || model.Sequence is 3 or 4))
        {
            (model, textures) = NativeEffectActorTextures.Allocate(model, resource);
        }
        for (long callback = 0; callback < clock.Callbacks; callback++)
        {
            if (auxiliary.Head is not null && (victoryPlacement is not null || model.UsesEntryAnimationBank))
            {
                auxiliary = auxiliary.Advance(new()
                {
                    ReadModel = _ => model,
                    ApplyTexture = (_, selector, variant) => CopyTexture(selector, variant),
                    RestoreTextureBlink = _ => model = model with { Flags0 = (ushort)(model.Flags0 | 0x400) }
                }).State;
            }
            NativeBattleGraphicsResource pose = IdlePoseResource(model);
            if (model.Kind5 == 1)
            {
                model = NativeBattleGraphicsModels.AdvanceAppearance(PresentModel(model), false, graphicsRules.SummonColors!);
            }
            model = NativeBattleSequenceMachine.Advance(sourceOwner, model, pose, new(0, 0)
            {
                OriginalResource = resource,
                ApplyTexture = CopyTexture,
                ScheduleTextureAnimation = (program, sequence) => auxiliary = auxiliary.AppendTextureAnimation(sourceOwner, sequence, program, sourceAliases),
                SchedulePendingSequence = (current, sequence) => NativeBattleSequenceSelections.SelectResource505BC0(current, IdlePoseResource(current), sequence)
            }).Model;
            model = model with { GeometryWorldMatrix = NativeBattlePoseMatrices.PublishGeometryWorldMatrix502AB0(model, resource.PoseSource!) };
        }
        if (textures is { Count: > 0 })
        {
            textures = textures.Drain505D20(NativeBattleEffectMemory.FromColdProcess().Arena).State;
        }
        state = state with { HostTick = hostTick, Subticks = clock.Subticks, HalfSubtick = clock.HalfSubtick, ReactionTick = reactionTick, Placement = placement, Presentation = presentation with { Model = model }, Auxiliary = auxiliary, IdleTextures = textures, SourceSavedStatuses = saved };

        void CopyTexture(byte selector, int variant)
        {
            NativeBattleEffectTextureState atlas = textures ?? throw new InvalidOperationException("The guest pose has no allocated source atlas.");
            if (NativeBattleTextureMotion.Plan50C780(resource.TextureAnimations ?? throw new InvalidDataException("The source model has no original texture animation table."), model.TextureAllocationMask, selector, variant) is { } copy)
            {
                textures = atlas.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY);
            }
        }
    }

    private NativeBattleGraphicsResource IdlePoseResource(NativeBattleGraphicsModel model)
    {
        if (model.UsesEntryAnimationBank)
        {
            return entryResource.Value;
        }
        return model.ActiveAnimationBank is null ? resource : victoryResource?.Value ?? throw new InvalidDataException("The guest victory pose has no selected animation bank.");
    }

    public void CancelAtTerminal()
    {
        if (state.Invocation is not null)
        {
            state = state with { Invocation = null, PendingPress = false, Cancelled = true, PhysicalEffects = null, EffectTarget = null };
        }
    }

    public bool Supports(Ff7BattleGuestAttackTarget target)
    {
        if (target.CollisionRadius == 0 || CombatStyle == 8 && target.JointCount is not (> 1 and <= 256))
        {
            return false;
        }
        return roster.Participants.Any(actor => actor.HostSlot == target.Slot && (target.Native is { } native
            ? actor.Combat.Origin == SessionGame.Ff7 && actor.Combat.Kind == CrossoverBattleActorKind.Enemy && actor.Combat.NativeId == native.Placement.EnemyId
            : actor.Combat.Kind == CrossoverBattleActorKind.Character && target.Slot < 3));
    }

    public void PressTrigger()
    {
        if (GunbladeMode == BattleGunbladeMode.Manual && Invocation is not null && state.Presentation?.Widget is { ClosingPhase: 0, Input.TriggerTiming: 0 })
        {
            state = state with { PendingPress = true };
        }
    }

    public void Begin(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target)
    {
        if (state.Invocation is not null || invocation.RequestId != roster.HostRequestId || invocation.FormationId != roster.HostFormationId || invocation.ActorSlot != ActorSlot || invocation.TargetSlot != target.Slot || !Supports(target))
        {
            throw new InvalidOperationException("Guest Attack requires one free action slot and an admitted original FFVII target occurrence.");
        }
        CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(source.Position), source.Yaw);
        (_, short yaw, _, int distance) = placement.ResolveContact(target.Placement, target.CollisionRadius);
        NativeGlobalRandomState global = state.GlobalRandom;
        NativeBattleGraphicsModel model;
        if (state.Presentation is { Complete: true } previous)
        {
            model = previous.Model;
        }
        else
        {
            model = LoadStanding(ref global);
        }
        model = model with { Rotation14 = yaw, Flags2 = (ushort)(model.Flags2!.Value & ~4) };
        model = model with { GeometryWorldMatrix = NativeBattlePoseMatrices.PublishGeometryWorldMatrix502AB0(model, resource.PoseSource!) };
        CrossoverGunbladePresentationState presentation = CrossoverGunbladePresentation.Begin(sourceOwner, model, resource, sequences, null);
        BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(invocation.StartedAt)));
        state = new(roster.EncounterId, invocation, invocation.StartedAt, clock.Subticks, clock.HalfSubtick, false, placement, presentation, global, state.Auxiliary, state.Sine, state.Cosine, distance)
        {
            OriginGlobalRandom = state.OriginGlobalRandom,
            EffectTarget = placement.ResolvePosition(readHostImpactAnchor?.Invoke(target.Slot) ?? target.Placement.Position),
            TargetJointCount = target.Slot == ActorSlot ? resource.PoseSource!.BoneCount : readNativeTargetGeometry?.Invoke(placement, target.Slot)?.NativeResource?.PoseSource?.BoneCount ?? target.JointCount,
            PreviousParticleBone = state.PreviousParticleBone,
            SourceSavedStatuses = state.SourceSavedStatuses
        };
    }

    public Ff7BattleGuestAttackUpdate Advance(long hostTick)
    {
        if (state.Invocation is not { } invocation || state.Presentation is not { } presentation || state.Placement is not { } placement || hostTick != state.HostTick + 1)
        {
            throw new InvalidOperationException("Guest Attack advances one admitted host tick at a time.");
        }
        BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(state.Subticks, state.HalfSubtick, TimeSpan.FromTicks(HostTime(hostTick) - HostTime(state.HostTick)));
        CrossoverGunbladeHostSnapshot next = state with { HostTick = hostTick, Subticks = clock.Subticks, HalfSubtick = clock.HalfSubtick };
        if (clock.Callbacks == 0)
        {
            state = next;
            LastTriggerSound = false;
            LastAuxiliaryEmissions = [];
            LastModuleSounds = [];
            LastContactEffect = null;
            return new(null, false);
        }
        NativeGlobalRandomState random = state.GlobalRandom;
        short? sine = state.Sine;
        short? cosine = state.Cosine;
        byte previousParticleBone = state.PreviousParticleBone;
        Matrix4x4 originToHost = placement.Matrix;
        NativeBattleAuxiliaryStep tasks = state.Auxiliary.Advance(new()
        {
            ReadBone = (_, selector, fraction) => NativeBattlePoseMatrices.ReadBone(presentation.Model, resource.PoseSource!, selector, fraction),
            ReadPan = position => readHostPan(Vector3.Transform(new(position.X, position.Y, position.Z), originToHost))
        });
        NativeBattleAuxiliaryState auxiliary = tasks.State;
        NativeBattleSequenceParticle? contactEffect = null;
        NativeBattleTriggerReceipt? prepared = presentation.ContactTiming;
        bool blinded = ((state.SourceSavedStatuses ?? kit.Statuses.Saved) & 8) != 0;
        Ff7BattleGuestPhysicalHit? hit = null;
        CrossoverPhysicalHostEffectsState? effects = state.PhysicalEffects;
        ImmutableArray<NativeBattleModuleSound>.Builder sounds = ImmutableArray.CreateBuilder<NativeBattleModuleSound>();
        if (effects is { Complete: false } activeEffects)
        {
            CrossoverPhysicalHostEffectsStep effectStep = AdvancePhysicalHostEffects(activeEffects, presentation.Model, placement);
            effects = effectStep.State;
            AttackCrtRandom = effects.Random;
            sounds.AddRange(effectStep.Sounds);
            if (effectStep.Contact)
            {
                if (presentation.ContactPublished)
                {
                    throw new InvalidDataException("The native projectile already published its contact.");
                }
                hit = ProjectContact(kit, 0);
                presentation = presentation with { ContactPublished = true };
            }
        }
        byte? targetCue = null;
        NativeBattleSequenceInputs inputs = new(0, 0)
        {
            ReadModelExternal = (_, variable) => NativeBattleScriptValue.Scalar(variable switch
            {
                17 => state.AdjustedDistance,
                25 => !blinded && prepared is { Timing: >= 20 } ? 2 : 0,
                46 => 0,
                18 => sine ?? throw new InvalidDataException("The guest Attack read its sine before the native sequence initialized it."),
                19 => cosine ?? throw new InvalidDataException("The guest Attack read its cosine before the native sequence initialized it."),
                _ => throw new NotSupportedException($"The guest Attack profile has no native sequence variable {variable} owner.")
            }),
            WriteExternal = (variable, value) =>
            {
                switch (variable)
                {
                    case 18:
                        sine = unchecked((short)NativeBattleCameraMath.Sine(value));
                        break;
                    case 19:
                        cosine = unchecked((short)NativeBattleCameraMath.Cosine(value));
                        break;
                    default:
                        throw new NotSupportedException($"The guest Attack profile has no writable native sequence variable {variable} owner.");
                }
            },
            ScheduleSoundParticle = (program, two, bone) => (auxiliary, random, _) = auxiliary.AppendSoundParticle(sourceOwner, two, bone, program, random, sourceAliases),
            PlaySound = (current, cue) =>
            {
                NativeBattleSequenceSound source = new(checked((byte)cue.First), cue.Kind == NativeBattleSequenceCueKind.ActorSound, checked((byte)cue.Second), checked((ushort)cue.Third)) { OverrideOnContact4 = cue.OverrideSoundOnContact4 };
                // TODO(TD-025): Supply the mixed contact's flags for the sequence's alternate miss sound.
                NativeBattleModuleSound? sound = NativeBattleSequenceAudio.Resolve505AB0(source, sourceOwner, () => roster.ReadModelOwner(invocation.TargetSlot), _ => resource.SequenceSoundModelId ?? CombatStyle,
                    owner => owner == sourceOwner ? NativeBattlePoseMatrices.ReadBone(current, resource.PoseSource!, 241, 0) : state.EffectTarget ?? throw new InvalidDataException("The guest Attack sound lost its selected host target."),
                    position => readHostPan(Vector3.Transform(new(position.X, position.Y, position.Z), originToHost)), graphicsRules.ActorSounds1120, 0);
                if (sound is not null)
                {
                    sounds.Add(sound);
                }
            },
            SelectModelSequence = (current, opcode, _, selected) =>
            {
                if (opcode != 0xBF || selected != 4)
                {
                    throw new NotSupportedException($"The guest Attack has no native target presentation for opcode {opcode:X2} and sequence {selected}.");
                }
                targetCue = selected;
                return current;
            },
            ApplyActionContacts = current =>
            {
                if (kit.HasGunblade != (prepared is not null))
                {
                    throw new InvalidDataException("The native physical contact timing contradicts the selected weapon's attack type.");
                }
                hit = ProjectContact(kit, blinded ? (short)1 : prepared?.Timing ?? 0);
                return current;
            },
            ScheduleContactEffect = (current, program) =>
            {
                contactEffect = ReadParticle(program, SelectParticleBone);
                QueueParticle(contactEffect, current, true);
                return (current, contactEffect.NextOffset);
            },
            ScheduleModelParticle = (current, program) =>
            {
                NativeBattleSequenceParticle particle = ReadParticle(program);
                QueueParticle(particle, current, false);
                return (current, particle.NextOffset);
            }
        };
        CrossoverGunbladePresentationStep? step = presentation.Complete ? null : CrossoverGunbladePresentation.Advance(presentation, sourceOwner, sourceRoster, resource, inputs, 0, publicationDuration, state.PendingPress, receipt => prepared = receipt, GunbladeMode, RequestTriggerVibration);
        presentation = step?.State ?? presentation;
        bool complete = presentation.Complete && (effects is null or { Complete: true });
        state = next with { Invocation = complete ? null : next.Invocation, PendingPress = false, Presentation = presentation, GlobalRandom = random, Auxiliary = auxiliary, Sine = sine, Cosine = cosine, PhysicalEffects = complete ? null : effects, EffectTarget = complete ? null : next.EffectTarget, PreviousParticleBone = previousParticleBone };
        LastTriggerSound = !blinded && step?.TriggerSound == true;
        LastAuxiliaryEmissions = tasks.Emissions;
        LastModuleSounds = sounds.ToImmutable();
        LastContactEffect = contactEffect;
        return new(hit, complete) { AttackTargetCue = targetCue };

        void QueueParticle(NativeBattleSequenceParticle particle, NativeBattleGraphicsModel model, bool contact)
        {
            if (state.EffectTarget is not { } target)
            {
                if ((byte)particle.PackedParameters == 34)
                {
                    throw new InvalidDataException("The native projectile has no selected host target anchor.");
                }
                return;
            }
            NativeCrtRandomState crt = effects?.Random ?? AttackCrtRandom ?? NativeCrtRandomState.FromColdProcess();
            effects = QueuePhysicalHostParticle(effects, target, invocation.TargetSlot, particle, model, contact, crt);
        }

        NativeBattleSequenceParticle ReadParticle(NativeBattleAuxiliaryProgram program, Func<byte>? selectBone = null)
        {
            SceneCameraPlacement camera = readHostCamera();
            Vector3 direction = Vector3.TransformNormal(camera.Position - camera.Focus, Matrix4x4.CreateRotationY(-placement.Yaw * MathF.Tau / 4096));
            int angle = NativeWorldScriptedPathMath.NativeAngle((int)direction.X, (int)direction.Z);
            return NativeBattleSequenceParticles.Read505900(program, angle, selectBone);
        }

        byte SelectParticleBone()
        {
            if (state.TargetJointCount is < 2 or > 256)
            {
                throw new InvalidDataException("The guest Attack particle needs the selected host model's joint count.");
            }
            random = random.Draw(out ushort draw);
            previousParticleBone = checked((byte)((draw % (state.TargetJointCount - 1) + previousParticleBone + 1) % state.TargetJointCount));
            return previousParticleBone;
        }
    }

    private NativeBattleGraphicsModel LoadStanding(ref NativeGlobalRandomState random)
    {
        NativeBattleGraphicsModel model = new(0)
        {
            Transform = new(Origin, Origin, 0, 0, 4096),
            SequenceState = new() { Locals = NativeBattleSequenceState.ColdProcessLocals() },
            LinkedTransform = resource.LinkedPoseSource is null ? null : new(default, default),
            FileSelector128 = resource.LinkedFileSelector128,
            FileSelector129 = resource.BodyFileSelector129
        };
        model = NativeBattleGraphicsModels.CompleteLoad(model, kit.CharacterId, 0, true, ref random);
        model = NativeBattleGraphicsModels.SelectSequence(model, 1);
        return NativeBattleSequenceMachine.Advance(sourceOwner, model, resource, new(0, 0)).Model;
    }

    internal static Ff7BattleGuestPhysicalHit ProjectContact(CrossoverFf8BattleKit kit, short timing)
    {
        BattleNativeAction native = kit.Attack;
        bool gunblade = kit.HasGunblade;
        byte accuracy = native.Hit ?? 255;
        byte power = Ff8CombatActions.PhysicalPower(native.Power, gunblade ? timing / 20 + 2 : 2);
        Ff7BattleAttack? status = Ff7GuestBattleStatuses.ToHostStatusRecord(native.Statuses0, native.Statuses1, native.StatusAttack);
        ushort originSavedStatuses = native.StatusAttack > 100 ? (ushort)(native.Statuses0 & Ff7OriginSavedStatusRules.Supported) : (ushort)0;
        bool hasStatuses = status is not null || originSavedStatuses != 0;
        Ff7BattleDamageAction action = new(0x11, power, accuracy, CanBeBlinded: !gunblade, UsePhysicalStats: true, HasStatusOperation: hasStatuses, AddsStatuses: hasStatuses)
        {
            SuppressCritical = gunblade,
            AlwaysHits = gunblade || accuracy == 255,
            GuestOriginSavedStatuses = originSavedStatuses,
            GuestOriginStatusAttack = native.StatusAttack,
            GuestHitPointDamageLimit = NativeBattleDamage.HitPointLimit(native.AttackFlags),
            GuestHitPointRecoveryLimit = NativeBattleDamage.HitPointLimit(native.AttackFlags)
        };
        return new(ProjectPhysicalSource(kit) with { CriticalBonus = (byte)(native.Critical.GetValueOrDefault() * 100 / 256) }, action, Ff7GuestBattleStatuses.ToHostElements(native.Element))
        {
            ElementPercent = native.ElementPercent,
            StatusRecord = status
        };
    }

    internal static Ff7BattleGuestPhysicalHit ProjectWeaponCommand(Ff7BattleGuestPhysicalHit hit, byte command)
    {
        int multiplier = Ff8CombatActions.WeaponMultiplier(command);
        return hit with { Attack = hit.Attack with { OriginDamageMultiplier = multiplier } };
    }

    internal static Ff7BattleDamageActor ProjectPhysicalSource(CrossoverFf8BattleKit kit) => new(ProjectLevel(kit.Level), Project(kit.Stats.Strength, 17, 36, 255, 255), 0, 0, Project(kit.Stats.Luck, 16, 14, 255, 255), 0, 0, 0, 0);

    private static long HostTime(long tick) => checked(tick * TimeSpan.TicksPerSecond) / Ff7BattleSession.LogicUpdatesPerSecond;

    internal static ushort ProjectLevel(int level)
    {
        return checked((ushort)(level > GameplayLevelRules.DefaultMaximumLevel ? level : Project(level, 7, 6, 100, 99)));
    }

    private static byte Project(int value, int from, int to, int sourceCap, int targetCap)
        => checked((byte)(value <= from ? value * to / from : to + (value - from) * (targetCap - to) / (sourceCap - from)));
}
