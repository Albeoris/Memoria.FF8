using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    // Submit the representable eighth-pixel canvas so resizing can reveal existing scene geometry.
    private static readonly NativeBattleGeometryViewport SceneGeometryViewport = new(short.MinValue / 8, short.MinValue / 8, ushort.MaxValue / 8, ushort.MaxValue / 8);
    private static ReadOnlySpan<int> StageTableBases => [4126, 4122, NativeBattleGeometryPackets.MainSceneTableBase, 4382];
    private static ReadOnlySpan<byte> StageDepthShifts => [8, 14, NativeBattleGeometryPackets.MainSceneDepthShift, 16];
    private ImmutableArray<NativeBattlePilotStageGroup> nativePilotStageGroups = [];
    private NativeBattlePrimitiveDrawMode? nativePilotStageDrawMode;
    private NativeBattleBodyPacketCycles? nativeBodyPacketCycles;
    private NativeBattleStageModelPackets? nativeStageModelPackets;
    private BattleVisualGeometry? visualGeometry;
    private (int Id, IReadOnlyList<BattleVisualTriangle>? Triangles)? boundVisualStage;

    private void InitializeNativePrimitiveDepth47CE10()
    {
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native47CE10 requires its retained primitive process owner.");
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native47CE10 requires its retained primitive process owner.");
        NativeBattlePrimitiveDepthState depth = process.Depth ?? throw new NotSupportedException("Native47CE10 requires its retained depth owner.");
        // The mode initialization callback selects the depth blend before47CCB0 enters500870/500400.
        NativeEffectMemory = memory with { PrimitiveProcess = process with { Depth = depth.SetBucketMix460B60(0.8f) } };
    }

    private NativeBattleGraphicsState InitializeNativeGraphicsFrame500400(NativeBattleGraphicsState graphics)
    {
        nativePilotStageGroups = [];
        nativePilotStageDrawMode = null;
        nativeBodyPacketCycles = null;
        graphics = graphics with { ModuleEffects = graphics.ModuleEffects.InitializeRinoaPhysicalHitStorage(graphics.Effects.StorageContract) };
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native500400 requires its retained process primitive owner.");
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native500400 requires observed retained texture-page/buffer state; migrate the named standalone snapshot explicitly.");
        NativeEffectMemory = memory with { PrimitiveProcess = process.Initialize500400() };
        return graphics with { PrimitiveFrame = NativeBattlePrimitiveFrame.Clear() with { SceneReplaySources = nativeRetainedSceneReplaySources } };
    }

    private NativeBattleGraphicsState AppendNativePrimitivePackets(NativeBattleGraphicsState graphics, ImmutableArray<NativeBattleGeometryPrimitive> primitives, int? moduleDraw = null, string? textureSourceOwner = null)
    {
        return AppendNativePrimitiveBatch(graphics, primitives, moduleDraw, textureSourceOwner);
    }

    private NativeBattleGraphicsState AppendNativePrimitiveBatch(NativeBattleGraphicsState graphics, NativeBattleModelPrimitiveBatch primitives, int? moduleDraw = null, string? textureSourceOwner = null)
    {
        NativeBattlePrimitiveFrame frame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native callback primitive submission requires its original initialized OT owner.");
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native callback primitive submission requires its process owner.");
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native callback primitive submission requires its retained native packet bank.");
        (process, NativeBattleLogicalOrdering pending) = AppendNativePrimitiveBatchCore(process, frame.Pending, primitives, moduleDraw, textureSourceOwner);
        NativeEffectMemory = memory with { PrimitiveProcess = process };
        return graphics with { PrimitiveFrame = frame with { Pending = pending } };
    }

    private static (NativeBattlePrimitiveProcess Process, NativeBattleLogicalOrdering Pending) AppendNativePrimitiveBatchCore(NativeBattlePrimitiveProcess process, NativeBattleLogicalOrdering source, NativeBattleModelPrimitiveBatch primitives, int? moduleDraw = null, string? textureSourceOwner = null)
    {
        string bank = process.PacketBank ?? throw new NotSupportedException("Native callback primitive submission has no allocated logical packet bank.");
        int cursor = process.ByteCursor ?? throw new NotSupportedException("Native callback primitive submission has no observed packet cursor.");
        NativeBattlePlacedModelPrimitives? placed = null;
        if (primitives.UsesRawRows && !primitives.IsEmpty)
        {
            ImmutableArray<NativeBattlePrimitiveReference>.Builder placements = ImmutableArray.CreateBuilder<NativeBattlePrimitiveReference>(primitives.Count);
            int offset = cursor;
            for (int index = 0; index < primitives.Count; index++)
            {
                placements.Add(new(bank, process.PacketBuffer, offset));
                offset = checked(offset + primitives.ReadWords(index).Length * sizeof(uint));
            }
            placed = new(primitives, placements.MoveToImmutable(), moduleDraw, textureSourceOwner);
        }
        using NativeBattleLogicalOrdering.Builder ordering = new(source);
        NativeBattleCommonPacketTransaction? transaction = process.CommonTransaction;
        ImmutableArray<NativeBattleCommonPacketStore>.Builder? stores = transaction is null ? ImmutableArray.CreateBuilder<NativeBattleCommonPacketStore>() : null;
        process.ValidateCommonPacketMemory();
        uint[]? rentedHeaders = null;
        Span<uint> headers = transaction is null ? default : primitives.Count <= 128 ? stackalloc uint[primitives.Count] : (rentedHeaders = ArrayPool<uint>.Shared.Rent(primitives.Count)).AsSpan(0, primitives.Count);
        int start = cursor;
        try
        {
            // Validate and provision every ordering row before changing physical COMMON storage.
            for (int index = 0; index < primitives.Count; index++)
            {
                NativeBattleImmutableSlice<uint> words = primitives.ReadWords(index);
                int next = checked(cursor + words.Length * sizeof(uint));
                int capacity = process.CommonPacketWriteCapacity;
                if (next > capacity)
                {
                    throw new NotSupportedException("Native primitive packet cursor reaches its original arena capacity.");
                }
                bool linked = ordering.ProxyCount < NativeBattlePrimitiveOrdering.ProxyCapacity;
                if (!linked)
                {
                    ordering.InvalidatePacketRange(new(bank, process.PacketBuffer, cursor), words.Length * sizeof(uint));
                }
                NativeBattleCommonPacketArena.ValidatePrimitiveStore(process, cursor, words, primitives.ReadPhysicalWriteMask(index), linked);
                if (stores is not null)
                {
                    NativeBattleCommonPacketArena.AppendPrimitiveStores(stores, cursor, words, primitives.ReadPhysicalWriteMask(index), linked);
                }
                if (placed is not null)
                {
                    ordering.PrependPlacedModel(placed, index);
                }
                else
                {
                    ordering.PrependModel(new(bank, process.PacketBuffer, cursor), primitives, index, primitives.ReadVertexPayload4(index).IsEmpty ? (ushort)1 : (ushort)0, moduleDraw, textureSourceOwner);
                }
                if (stores is not null)
                {
                    if (linked)
                    {
                        stores.Add(new(cursor, ImmutableCollectionsMarshal.AsImmutableArray(NativeBattleLogicalOrdering.LinkBytes(ordering.LastHeaderLink)), NativeBattleCommonPacketArena.KnownLinkMask));
                    }
                }
                else
                {
                    headers[index] = linked ? ordering.LastHeaderLink & 0xFFFFFFu : NativeBattleCommonPacketArena.UnlinkedPhysicalHeader;
                }
                cursor = next;
            }
            NativeBattleLogicalOrdering pending = ordering.ToImmutable();
            if (stores is not null)
            {
                process = process.ApplyCommonWrites(stores.ToImmutable());
            }
            else
            {
                int offset = start;
                for (int index = 0; index < primitives.Count; index++)
                {
                    NativeBattleImmutableSlice<uint> words = primitives.ReadWords(index);
                    uint? header = headers[index] == NativeBattleCommonPacketArena.UnlinkedPhysicalHeader ? null : headers[index];
                    NativeBattleCommonPacketArena.StorePrimitiveInTransaction(transaction!, process, offset, words, primitives.ReadPhysicalWriteMask(index), header.HasValue, header);
                    offset = checked(offset + words.Length * sizeof(uint));
                }
            }
            return (process with { ByteCursor = cursor }, pending);
        }
        finally
        {
            if (rentedHeaders is not null)
            {
                ArrayPool<uint>.Shared.Return(rentedHeaders);
            }
        }
    }

    private NativeBattleGraphicsState SubmitNativeStagePackets(NativeBattleGraphicsState graphics, NativeBattleStageState stage)
    {
        ImmutableArray<NativeBattleRawMesh> geometry = RequireNativeStageGeometry();
        NativeBattleCameraProjection projection = NativeCamera?.Projection ?? throw new NotSupportedException("Native500FD0 packet submission requires its prior camera/register owner.");
        bool publishWorldPose = (graphics.Flags & 4) != 0 && stage.ResourceStageId.HasValue;
        if (stage.ResourceStageId is int stageId && stage.MutableGeometry is null && NativeStage?.MutableGeometry is null && NativeBattleSceneCapture.Current is null)
        {
            if (nativeStageModelPackets is null || !nativeStageModelPackets.Owns(stageId, geometry))
            {
                nativeStageModelPackets = new(stageId, geometry);
            }
        }
        else
        {
            nativeStageModelPackets = null;
        }
        ImmutableArray<NativeBattlePilotStageGroup>.Builder? stageGroups = null;
        if (stage.ResourceStageId is int selectedStage && boundVisualStage?.Id != selectedStage)
        {
            IReadOnlyList<BattleVisualTriangle>? attached = selectedStage == resources.NativeStageSource?.ResourceStageId ? resources.NativeStageSource.VisualStage : null;
            boundVisualStage = (selectedStage, attached ?? resources.ReadVisualStage?.Invoke(selectedStage));
        }
        IReadOnlyList<BattleVisualTriangle>? visual = stage.ResourceStageId.HasValue ? boundVisualStage?.Triangles : null;
        bool drewVisual = false;
        ReadOnlySpan<int> bases = StageTableBases;
        ReadOnlySpan<byte> shifts = StageDepthShifts;
        for (int index = 0; index < 4; index++)
        {
            NativeBattleStageGroup group = stage.Groups[index];
            if ((group.Flags & 3) != 3)
            {
                nativeStageModelPackets?.ClearSample(index);
                continue;
            }
            if (!ResetAndEnterNativeModelRenderer5099D0(group.ColorFlags))
            {
                nativeStageModelPackets?.ClearSample(index);
                continue;
            }
            ImmutableArray<NativeBattleRawMesh> meshes = nativeStageModelPackets?.Meshes(index) ?? geometry.Where(mesh => mesh.StageGroup == index).ToImmutableArray();
            NativeBattlePilotVisualIdentity? identity = NativePilotSceneIdentity(NativeBattlePilotStageGroup.StageRenderer, index);
            bool capturePose = identity.HasValue && !meshes.IsEmpty && publishWorldPose && NativeBattlePilotVisualGeometry.CanCaptureWorld(projection);
            NativeBattleSummonColors? colors = this.resources.NativeGraphics!.Rules.SummonColors;
            NativeBattleStageModelPackets.Inputs inputs = new(group.Matrices, projection, group.ColorFlags, group.ColorDepth, bases[index], shifts[index], colors, SceneGeometryViewport, identity, capturePose);
            NativeBattleStageModelPackets.SampledPackets sample = nativeStageModelPackets is { } cached && capturePose
                ? cached.Sample(index, inputs)
                : NativeBattleStageModelPackets.Emit(meshes, inputs);
            if (!capturePose)
            {
                nativeStageModelPackets?.ClearSample(index);
            }
            if (visual is null && sample.Pose is { } pose)
            {
                (stageGroups ??= ImmutableArray.CreateBuilder<NativeBattlePilotStageGroup>()).Add(new(index, pose, group.ColorFlags, group.ColorDepth, bases[index], shifts[index], colors));
            }
            graphics = AppendNativeModelRendererPackets(graphics, sample.Packets, !meshes.IsEmpty, stage.ResourceStageId is int textureStageId ? $"battle/a0stg{textureStageId:000}.x" : null, hideNative: visual is not null);
            if (visual is not null && !drewVisual && (graphics.Flags & 4) != 0)
            {
                NativeBattlePilotVisualIdentity visualIdentity = new(0, NativeBattlePilotStageGroup.StageRenderer, 0, stage.ResourceStageId ?? 0, 0) { ResourceGeneration = NativeBattlePilotVisualLifetimes.EpochFor(visual) };
                (visualGeometry ??= new()).Draw(visual, projection.View!, projection, group.ColorFlags, null, visualIdentity);
                drewVisual = true;
            }
        }
        nativePilotStageGroups = stageGroups?.ToImmutable() ?? [];
        return graphics;
    }

    private NativeBattleGraphicsState SubmitNativeModelPackets502D40(NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleGraphicsModel model, NativeBattleGraphicsResource resource)
    {
        if ((model.Flags0 & 6) != 2 || (model.Flags2!.Value & 0x84) != 0)
        {
            return graphics;
        }
        NativeBattleCameraProjection projection = NativeCamera?.Projection ?? throw new NotSupportedException("Native502D40 requires its prior camera/register owner.");
        NativeBattleModelTextureOwner? material = SelectNativeModelMaterial(graphics, owner);
        string actorId = ReadGraphicsPresentationId(owner);
        graphics = SubmitNativeShadowPackets5088A0(graphics, owner, model, projection, 4121, true);
        NativeBattlePoseSource source = resource.PoseSource ?? throw new NotSupportedException("Native502D40 requires its original body skeleton/animation.");
        ImmutableArray<NativeBattleRawMesh> geometry = resource.Geometry ?? throw new NotSupportedException("Native502D40 requires its original body geometry DTO.");
        NativeBattleModelTextureBinding binding = model.BodyTextureSlots ?? throw new NotSupportedException("Native502D40 requires its executed body507400 relocation.");
        uint color = model.Color40 ?? throw new NotSupportedException("Native502D40 requires its color DWORD40.");
        uint mask = model.SequenceState?.MeshMask124 ?? throw new NotSupportedException("Native502D40 requires its object mask DWORD124.");
        NativeBattleActionMatrix view = projection.View ?? throw new NotSupportedException("Native502D40 requires its actual previously published camera matrix.");
        NativeBattleVector? actualCameraEye = EncounterPresentationCamera?.Eye is { } eye ? new(eye.X, eye.Y, eye.Z) : null;
        ImmutableArray<NativeBattleActionMatrix> localBones = model.CurrentBodyBoneMatrices!.Matrices;
        model = NativeBattlePoseMatrices.ComposeGeometryMatrices502D40(model, source, view, actualCameraEye);
        graphics = graphics with { ActorModels = graphics.ActorModels.Set(owner, model) };
        ImmutableArray<NativeBattleActionMatrix> matrices = NativeBattleBodyBoneMatrices.Require(model, source);
        ImmutableArray<NativeBattleRawMesh> linked = resource.LinkedGeometry ?? throw new NotSupportedException("Native502D40 requires its observed linked geometry presence.");
        bool shared = !linked.IsEmpty && (resource.LinkedGeometryUsesBodySkeleton ?? throw new NotSupportedException("Native linked geometry requires its original507BF0/507E20 resource shape."));
        bool bodyDraw = ResetAndEnterNativeModelRenderer5099D0(color);
        System.Numerics.Matrix4x4? weaponSocket = null;
        if (bodyDraw)
        {
            int weaponObject = shared ? resource.SharedWeaponBodyObjectIndex ?? 1 : -1;
            if (shared && ((uint)weaponObject >= geometry.Length || linked.Length != 1))
            {
                throw new NotSupportedException("Native507E20 shared-skeleton geometry requires its original single weapon object and body directory slot1.");
            }
            NativeBattleBodyPacketCycles.BodySource body = new(geometry, shared ? linked : [], shared || !resource.GeometryRelocated507550 ? binding : null, shared ? model.LinkedTextureSlots : null, weaponObject, color, mask, NativePilotModelIdentity(0x502D40, owner), material, actorId);
            bool selected = body.HasSelectedMesh();
            if (shared && (resource.VisualBody is not null || resource.VisualWeapon is not null))
            {
                for (int part = 0; part < geometry.Length; part++)
                {
                    if ((mask & (1u << (part & 31))) == 0)
                    {
                        continue;
                    }
                    bool weapon = part == weaponObject;
                    NativeBattleBodyPacketCycles.BodySource selectedPart = body with { Slot = new(NativeBattleBodyPacketCycles.DrawKind.SharedMesh, part) };
                    NativeBattleModelPrimitiveBatch native = PrepareNativeBodyPackets(owner, model.SequenceState!, selectedPart, matrices, projection, graphics.Callback);
                    graphics = AppendNativeModelRendererPackets(graphics, native, true, measureModelPlacement: true, hideNative: (weapon ? resource.VisualWeapon : resource.VisualBody) is not null);
                }
            }
            else
            {
                NativeBattleModelPrimitiveBatch bodyPrimitives = PrepareNativeBodyPackets(owner, model.SequenceState!, body, matrices, projection, graphics.Callback);
                graphics = AppendNativeModelRendererPackets(graphics, bodyPrimitives, selected, measureModelPlacement: true, hideNative: resource.VisualBody is not null);
            }
            if (resource.VisualBody is not null)
            {
                bool showBody = shared ? body.HasSelectedMesh(weaponObject) : selected;
                weaponSocket = DrawVisual(resource.VisualBody, localBones, false, 0x502D40, showBody);
            }
            if (shared && (mask & (1u << weaponObject)) != 0)
            {
                DrawVisual(resource.VisualWeapon, localBones, false, 0x507E20);
            }
        }
        if (bodyDraw && (mask & 1) != 0)
        {
            foreach (NativeBattleActorSurface hands in resource.ActorSurfaces)
            {
                var handMaterial = PrepareActorSurfaceMaterial(owner, hands);
                NativeBattleBodyPacketCycles.BodySource surface = new(hands.Geometry, [], handMaterial.Binding, null, -1, color, uint.MaxValue, NativePilotModelIdentity(0x502D40, owner, hands.AuthoredMeshBase), handMaterial.Material, actorId) { Slot = new(NativeBattleBodyPacketCycles.DrawKind.ActorSurface, hands.AuthoredMeshBase) };
                NativeBattleModelPrimitiveBatch handPrimitives = PrepareNativeBodyPackets(owner, model.SequenceState!, surface, matrices, projection, graphics.Callback);
                graphics = AppendNativeModelRendererPackets(graphics, handPrimitives, true, measureModelPlacement: true, hideNative: resource.VisualBody is not null);
            }
        }
        if (!shared && !linked.IsEmpty && (model.Flags0 & 0x200) == 0)
        {
            ImmutableArray<NativeBattleActionMatrix> linkedMatrices = NativeBattlePoseMatrices.LinkedDrawGeometryMatrices502D40(model, resource.LinkedPoseSource ?? throw new NotSupportedException("Native linked geometry requires its original independent skeleton."), view, actualCameraEye);
            if (ResetAndEnterNativeModelRenderer5099D0(color))
            {
                NativeBattleModelTextureBinding linkedBinding = model.LinkedTextureSlots ?? throw new NotSupportedException("Native linked geometry requires its executed507400 material relocation.");
                NativeBattleBodyPacketCycles.BodySource weapon = new(linked, [], linkedBinding, null, -1, color, uint.MaxValue, NativePilotModelIdentity(0x507BF0, owner), material, actorId) { Slot = new(NativeBattleBodyPacketCycles.DrawKind.LinkedWeapon) };
                NativeBattleModelPrimitiveBatch linkedPrimitives = PrepareNativeBodyPackets(owner, model.SequenceState!, weapon, linkedMatrices, projection, graphics.Callback);
                graphics = AppendNativeModelRendererPackets(graphics, linkedPrimitives, true, measureModelPlacement: true, hideNative: resource.VisualWeapon is not null);
                if (resource.VisualWeapon is not null)
                {
                    NativeBattlePoseSource linkedSource = resource.LinkedPoseSource!;
                    NativeBattleDecodedPose linkedPose = NativeBattlePoseMatrices.ReadLinkedDecodedPose(model.SequenceState!, linkedSource);
                    DrawVisual(resource.VisualWeapon, NativeBattlePoseMatrices.StageBoneMatrices(linkedSource, linkedPose), true, 0x507BF0);
                }
            }
        }
        return graphics;

        System.Numerics.Matrix4x4? DrawVisual(BattleVisualPose? pose, ImmutableArray<NativeBattleActionMatrix> bones, bool independent, uint bank, bool visible = true)
        {
            if (pose is null || (graphics.Flags & 4) == 0)
            {
                return null;
            }
            NativeBattleSequenceState sequence = model.SequenceState!;
            NativeBattlePoseProgress? progress = independent ? sequence.LinkedPose : null;
            int slot = progress?.Pose ?? sequence.Pose ?? 0;
            if (!(bank == 0x502D40 ? resource.UsesBodyVisualSlots : resource.UsesWeaponVisualSlots))
            {
                // This external bank has no authored slot bindings. The visual keeps native joint motion or its static pose.
                slot = -1;
            }
            int frame = progress?.Frame ?? sequence.PoseFrame114 ?? 0;
            int count = 1 + (progress?.Limit ?? sequence.PoseLimit115 ?? 0);
            BattleVisualSample sample = pose(bones, slot, frame, count);
            if (!visible)
            {
                return sample.WeaponSocket;
            }
            NativeBattleActionMatrix basis = NativeBattlePoseMatrices.GeometryBasis502D40(model, view, actualCameraEye);
            if (independent && weaponSocket is null)
            {
                basis = NativeBattlePoseMatrices.LinkedVisualBasis(model, basis);
            }
            NativeBattlePilotVisualIdentity visualIdentity = NativeBattlePilotVisualIdentity.ForModel(0, bank, owner) with { ResourceGeneration = NativeBattlePilotVisualLifetimes.EpochFor(pose) };
            (visualGeometry ??= new()).Draw(sample.Triangles, basis, projection, color, actorId, visualIdentity, bank == 0x502D40 ? null : weaponSocket ?? sample.NativeGrip);
            return sample.WeaponSocket;
        }
    }

    private NativeBattleProjectedScratchWriter? actorScratchWriter;

    private NativeBattleModelPrimitiveBatch PrepareNativeBodyPackets(BattleModelOwner owner, NativeBattleSequenceState sequence, NativeBattleBodyPacketCycles.BodySource source, ImmutableArray<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, long callback)
    {
        NativeBattleProjectedScratchWriter publish = actorScratchWriter ??= PublishActorProjectionScratch;
        var clock = source.Clock(sequence);
        if (owner is not (BattlePartyActorModel or BattleEnemyActorModel) || clock.Pose is null || clock.Frame is not byte frame || clock.Limit is not byte last || frame > last || NativeBattleSceneCapture.Current is not null)
        {
            return EmitNativeBodyPackets(source, matrices, projection, publish);
        }
        NativeBattleBodyPacketCycles cycles = nativeBodyPacketCycles ??= new(HostedPlannedModelRoster.Count);
        return PrepareNativeBodyPackets(cycles, owner, sequence, source, matrices, projection, callback, publish);
    }

    internal static NativeBattleModelPrimitiveBatch PrepareNativeBodyPackets(NativeBattleBodyPacketCycles cycles, BattleModelOwner owner, NativeBattleSequenceState sequence, NativeBattleBodyPacketCycles.BodySource source, ImmutableArray<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, long callback, NativeBattleProjectedScratchWriter publish)
    {
        if (cycles.Find(owner, source, projection, sequence, matrices, callback, out bool mayRetain) is { } retained)
        {
            foreach (ImmutableArray<NativeBattleProjectedVertex> scratch in retained.Scratch)
            {
                publish(scratch.AsSpan());
            }
            return retained.Packets;
        }
        if (!mayRetain)
        {
            return EmitNativeBodyPackets(source, matrices, projection, publish);
        }

        return CaptureNativeBodyPackets(cycles, owner, sequence, source, matrices, projection, publish);
    }

    private static NativeBattleModelPrimitiveBatch CaptureNativeBodyPackets(NativeBattleBodyPacketCycles cycles, BattleModelOwner owner, NativeBattleSequenceState sequence, NativeBattleBodyPacketCycles.BodySource source, ImmutableArray<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, NativeBattleProjectedScratchWriter publish)
    {
        ImmutableArray<ImmutableArray<NativeBattleProjectedVertex>>.Builder captures = ImmutableArray.CreateBuilder<ImmutableArray<NativeBattleProjectedVertex>>();
        long scratchBytes = 0;
        NativeBattleModelPrimitiveBatch packets = EmitNativeBodyPackets(source, matrices, projection, vertices =>
        {
            publish(vertices);
            captures.Add(ImmutableArray.Create(vertices));
            scratchBytes += 24L + 8L * vertices.Length;
        });
        // Pilot poses retain every authored vertex of an emitted mesh, including masked geometry.
        long worldVertices = source.Slot.Kind == NativeBattleBodyPacketCycles.DrawKind.SharedMesh
            ? (source.Slot.Index == source.WeaponObject ? source.Linked[0] : source.Geometry[source.Slot.Index]).Vertices.Length
            : source.Geometry.Sum(mesh => (long)mesh.Vertices.Length) + source.Linked.Sum(mesh => (long)mesh.Vertices.Length);
        long bytes = 16 * 1024 + 144L * packets.Count + 12 * worldVertices + scratchBytes + 128L * matrices.Length;
        cycles.Remember(owner, source.Clock(sequence).Frame!.Value, new(matrices, packets, captures.ToImmutable(), bytes), source.Slot);
        return packets;
    }

    private static NativeBattleModelPrimitiveBatch EmitNativeBodyPackets(NativeBattleBodyPacketCycles.BodySource source, ImmutableArray<NativeBattleActionMatrix> matrices, NativeBattleCameraProjection projection, NativeBattleProjectedScratchWriter publish)
    {
        if (source.Slot.Kind == NativeBattleBodyPacketCycles.DrawKind.SharedMesh)
        {
            int part = source.Slot.Index;
            bool weapon = part == source.WeaponObject;
            NativeBattlePilotVisualIdentity? partIdentity = source.Pilot is { } pilot ? pilot with { Primitive = part } : null;
            return NativeBattleRawGeometryPackets.EmitModel5099D0([weapon ? source.Linked[0] : source.Geometry[part]], matrices, projection, source.Color, 1, null, 17, 4, weapon ? source.LinkedBinding : source.Binding, publishProjectedScratch: publish, viewport: SceneGeometryViewport, pilotIdentity: partIdentity, actorId: source.ActorId, material: source.Material);
        }
        if (source.WeaponObject < 0)
        {
            return NativeBattleRawGeometryPackets.EmitModel5099D0(source.Geometry, matrices, projection, source.Color, source.Mask, null, 17, 4, source.Binding, publishProjectedScratch: publish, viewport: SceneGeometryViewport, pilotIdentity: source.Pilot, actorId: source.ActorId, material: source.Material);
        }

        NativeBattleModelPrimitiveBatch.Builder primitives = new();
        for (int index = 0; index < source.Geometry.Length; index++)
        {
            if ((source.Mask & (1u << (index & 31))) == 0)
            {
                continue;
            }
            bool weapon = index == source.WeaponObject;
            NativeBattleRawMesh mesh = weapon ? source.Linked[0] : source.Geometry[index];
            NativeBattleModelTextureBinding? selectedBinding = weapon ? source.LinkedBinding ?? throw new NotSupportedException("Native507E20 requires its executed weapon texture relocation.") : source.Binding;
            NativeBattlePilotVisualIdentity? pilot = source.Pilot is { } identity ? identity with { Primitive = index } : null;
            NativeBattleRawGeometryPackets.AppendModel5099D0(primitives, [mesh], matrices, projection, source.Color, 1, null, 17, 4, selectedBinding, publishProjectedScratch: publish, viewport: SceneGeometryViewport, pilotIdentity: pilot, actorId: source.ActorId, material: source.Material);
        }
        return primitives.Freeze();
    }

    private NativeBattleCameraProjection? nativePilotSourceProjection;
    private NativeBattleCameraPose? nativePilotSourceCamera;

    private NativeBattlePilotVisualIdentity? NativePilotModelIdentity(uint bank, BattleModelOwner owner, int primitive = 0)
    {
        if (NativeGraphics?.OriginalEffect is { } effect && !NativeBattleSmoothPresentation.Supports(effect.Binding.Effect))
        {
            return null;
        }
        return NativeBattlePilotVisualIdentity.ForModel(0, bank, owner, primitive);
    }

    private NativeBattlePilotVisualIdentity? NativePilotSceneIdentity(uint bank, int slot, int primitive = 0)
    {
        if (NativeGraphics?.OriginalEffect is { } effect && !NativeBattleSmoothPresentation.Supports(effect.Binding.Effect))
        {
            return null;
        }
        return new(0, bank, slot, 0, primitive);
    }

    private void PublishActorProjectionScratch(ReadOnlySpan<NativeBattleProjectedVertex> vertices)
    {
        NativeBattleModelCpuResources cpu = NativeModelCpuResources ?? throw new NotSupportedException("Actor projection requires its retained model CPU owner.");
        ushort maximum = cpu.ScratchMaximum ?? throw new NotSupportedException("Actor projection requires its loaded scratch allocation maximum.");
        if (vertices.Length > maximum)
        {
            // Hosted geometry can require more entries than its source trailer reserves.
            // Hosted enemies own separate storage. The stage prefix still occupies the shared bank.
            int occupiedBytes = cpu.EnemyResources is null
                ? cpu.EnemyCursor ?? throw new NotSupportedException("Actor projection requires the shared enemy heap cursor.")
                : this.resources.NativeStageSource?.PhysicalSource?.Prefix.Length ?? 0;
            long start = NativeBattleBodyProjectionScratch.EndAddress - (long)vertices.Length * NativeBattleBodyProjectionScratch.BytesPerVertex;
            if (vertices.Length > ushort.MaxValue || start < NativeBattleModelCpuResources.EnemyAddress + (long)occupiedBytes)
            {
                throw new InvalidDataException($"Actor projection needs {vertices.Length} vertices, which exceeds the available shared workspace.");
            }
            maximum = (ushort)vertices.Length;
        }
        NativeFileStaging = NativeBattleBodyProjectionScratch.Publish(NativeFileStaging ?? throw new NotSupportedException("Actor projection requires its canonical shared byte owner."), maximum, vertices);
        if (maximum != cpu.ScratchMaximum)
        {
            NativeModelCpuResources = cpu with { ScratchMaximum = maximum };
        }
    }

    private void PublishNativeBodyProjectionScratch(ReadOnlySpan<NativeBattleProjectedVertex> vertices)
    {
        ushort maximum = NativeModelCpuResources?.ScratchMaximum ?? throw new NotSupportedException("Native body projection requires its loaded scratch allocation maximum.");
        NativeFileStaging = NativeBattleBodyProjectionScratch.Publish(NativeFileStaging ?? throw new NotSupportedException("Native body projection requires its canonical shared byte owner."), maximum, vertices);
    }

    private void PublishNativeModelRendererColor(uint color)
    {
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native model color publication requires its process primitive owner.");
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native model color publication requires its retained renderer controls.");
        NativeEffectMemory = memory with { PrimitiveProcess = process.PublishModelColor(color) };
    }

    private bool ResetAndEnterNativeModelRenderer5099D0(uint color)
    {
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native model rendering requires its process primitive owner.");
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native model rendering requires its retained renderer gate.");
        bool hardware = this.resources.NativeGraphics?.PrimitiveCapabilities?.HardwareEnabled ?? throw new NotSupportedException("Native model renderer query requires its selected hardware capability.");
        bool draw;
        (process, draw) = process.Reset5099C0().Enter5099D0(hardware);
        NativeEffectMemory = memory with { PrimitiveProcess = draw ? process.PublishModelColor(color) : process };
        return draw;
    }

    private NativeBattleGraphicsState AppendNativeModelRendererPackets(NativeBattleGraphicsState graphics, NativeBattleModelPrimitiveBatch primitives, bool renderedObject, string? textureSourceOwner = null, bool measureModelPlacement = false, bool hideNative = false)
    {
        if (hostedModelPackets is { } hosted)
        {
            NativeBattlePrimitiveFrame frame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Hosted model packet publication requires its initialized ordering table.");
            NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Hosted model packet publication requires its process owner.");
            NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Hosted model packet publication requires its selected draw bank.");
            NativeBattlePrimitiveReference? start = hideNative ? hosted.NextPacket(process) : null;
            NativeBattleLogicalOrdering ordering;
            using (measureModelPlacement ? NativeBattlePhaseTiming.MeasureDetail(NativeBattleTimedDetail.ModelPacketPlacement) : default)
            {
                ordering = hosted.Append(process, frame.Pending, primitives, textureSourceOwner: textureSourceOwner);
            }
            if (renderedObject)
            {
                NativeEffectMemory = memory with { PrimitiveProcess = process.Publish50FDF0(checked((uint)hosted.GetCursor(process)), null) };
            }
            if (start is not null)
            {
                (visualGeometry ??= new()).Hide(start, hosted.GetCursor(process));
            }
            return graphics with { PrimitiveFrame = frame with { Pending = ordering } };
        }
        NativeBattlePrimitiveProcess? previous = hideNative ? NativeEffectMemory?.PrimitiveProcess : null;
        graphics = AppendNativePrimitiveBatch(graphics, primitives, textureSourceOwner: textureSourceOwner);
        if (previous is not null)
        {
            (visualGeometry ??= new()).Hide(new(previous.PacketBank!, previous.PacketBuffer, previous.ByteCursor!.Value), NativeEffectMemory!.PrimitiveProcess!.ByteCursor!.Value);
        }
        if (renderedObject)
        {
            NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native model packet publication requires its process owner.");
            NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native model packet publication requires its actual cursor owner.");
            int cursor = process.ByteCursor ?? throw new NotSupportedException("Native model packet publication requires its current bank-relative cursor.");
            NativeEffectMemory = memory with { PrimitiveProcess = process.Publish50FDF0(unchecked((uint)cursor), null) };
        }
        return graphics;
    }

    private readonly NativeBattleOrderingWorkspace orderingWorkspace = new();

    private NativeBattleGraphicsState FinishNativePrimitiveFrame500900(NativeBattleGraphicsState graphics)
    {
        AdvanceNativeTimerDisplay4A9160(graphics);
        NativeBattleGraphicsDefinition installed = resources.NativeGraphics!;
        NativeBattlePrimitiveTables tables = installed.PrimitiveTables!;
        NativeBattlePrimitiveFrame frame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native500900 requires its original pending OT owner.");
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native500900 requires its process primitive memory.");
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native500900 requires its retained draw mode.");
        byte buffer = process.Buffer80 ?? throw new NotSupportedException("Native500900 requires its actual retained OT bank selector.");
        if (process.TablePerspective.IsDefault || process.TablePerspective.Length != 2 || buffer > 1)
        {
            throw new InvalidDataException("Native500900 requires its two original OT descriptor owners.");
        }
        bool? descriptor = process.TablePerspective[buffer];
        NativeBattlePrimitiveDepthState? depth = process.Depth;
        NativeBattlePrimitiveColorState? color = process.Color;
        NativeBattleLogicalOrdering pending = frame.Pending.SelectTable(buffer);
        NativeBattleResolvedCommandList commands = [];
        NativeBattleResolvedCommandList? presented = null;
        ImmutableArray<NativeBattlePcTextureWindowPixels>? textureSnapshots = null;
        bool drew = (graphics.Flags & 4) != 0;
        bool clearRoots = process.DisableTableReset != true;
        if (drew)
        {
            NativeBattlePcTextureWindowCache cache = process.TextureWindowCache ?? throw new NotSupportedException("Native500900 requires its retained PC window-cache owner; explicitly reset it in a separately named snapshot migration.");
            NativeBattleSoftwarePrimitiveState software = process.Software ?? throw new NotSupportedException("Native500900 requires its retained software drawing owners; migrate the named snapshot explicitly.");
            if (software.Texture.LastTPage != process.TexturePage)
            {
                throw new NotSupportedException("Native500900 requires consistent retained aliases for its shared cached texture page.");
            }
            NativeSoftwarePrimitiveTable softwareTable = installed.SoftwarePrimitiveTable!;
            bool hardware = installed.PrimitiveCapabilities!.HardwareEnabled!.Value;
            NativeBattleSoftwarePrimitiveExecution execution = new(software, memory.Textures ?? throw new NotSupportedException("Native500900 requires its retained shared VRAM image."), softwareTable, hardware, cache);
            execution.ApplyEnvironment45B660(buffer ^ 1);
            NativeBattlePrimitiveDrawMode mode = new(process.TexturePage) { TextureWindowBits = process.TextureWindowBits };
            if (hardware && !nativePilotStageGroups.IsDefaultOrEmpty && execution.State.ViewportInputs is { } stageViewport)
            {
                nativePilotStageDrawMode = mode with { NormalViewport = NativeSoftwareNormalViewport.Calculate45B6F0(execution.State.Environment, stageViewport), ViewportInputs = stageViewport };
            }
            var pass = NativeBattleLogicalPasses.ExecuteAdmitted(pending, tables, mode, 0, execution.Cache, execution, ReadNativePhysicalPrimitive, orderingWorkspace, frame.LastCommands);
            commands = pass.Commands;
            if (visualGeometry is not null)
            {
                NativeBattlePrimitiveDrawMode visualMode = execution.State.ViewportInputs is { } visualViewport
                    ? mode with { NormalViewport = NativeSoftwareNormalViewport.Calculate45B6F0(execution.State.Environment, visualViewport), ViewportInputs = visualViewport }
                    : mode;
                presented = visualGeometry.Present(commands, visualMode);
            }
            textureSnapshots = execution.TextureSnapshots;
            process = process with { PublicationState03A = process.PublicationState03A is byte state ? state <= 16 ? (byte)0 : (byte)(state - 16) : null, TexturePage = pass.Final.TexturePage, TextureWindowBits = pass.Final.TextureWindowBits, TextureWindowCache = pass.Cache, Software = execution.State };
            memory = memory with { Textures = execution.Textures };
            pending = pending.ResetAfterDraw45D080(clearRoots);
        }
        ImmutableArray<int?> blends = ResolveNativeModuleBlends(commands, graphics.ModuleDraws.Length);
        NativeEffectMemory = memory with { PrimitiveProcess = process.Reset500900(graphics.Flags) };
        if (!drew && clearRoots)
        {
            pending = pending.ClearRoots45D550();
        }
        hostedModelPackets?.ResetFrame();
        visualGeometry = null;
        return graphics with { PrimitiveFrame = frame with { Pending = pending, LastCommands = commands, PresentedModelCommands = presented, LastModuleBlendModes = blends, LastDescriptorPerspective = descriptor, LastDepthState = depth, LastColorState = color, LastTextureSnapshots = textureSnapshots } };
    }

    internal static ImmutableArray<int?> ResolveNativeModuleBlends(NativeBattleResolvedCommandList commands, int count)
    {
        if (count == 0)
        {
            return [];
        }
        using NativeBattlePhaseTiming.DetailScope timing = NativeBattlePhaseTiming.MeasureDetail(NativeBattleTimedDetail.OrderingModuleBlends);
        ImmutableArray<int?>.Builder blends = ImmutableArray.CreateBuilder<int?>(count);
        blends.Count = count;
        Span<bool> seen = count <= 256 ? stackalloc bool[count] : new bool[count];
        seen.Clear();
        foreach (NativeBattleLogicalResolvedCommand item in commands.Values)
        {
            if (item.Pass == 0 || item.Command.ModuleDraw is not int module || (uint)module >= (uint)count)
            {
                continue;
            }
            int? mode = item.DrawMode.BlendMode;
            if (!seen[module])
            {
                blends[module] = mode;
                seen[module] = true;
            }
            else if (blends[module] != mode)
            {
                blends[module] = null;
            }
        }
        return blends.MoveToImmutable();
    }

    private NativeBattleGraphicsState RetainNativeSceneReplaySource(NativeBattleGraphicsState graphics)
    {
        if (!BattleSceneVisibleArea.IsScoped || (graphics.Flags & 4) == 0 || graphics.PrimitiveFrame is not { } frame)
        {
            return graphics;
        }
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("A completed scene source requires its retained graphics memory.");
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("A completed scene source requires its retained draw-buffer owner.");
        byte buffer = process.Buffer80 ?? throw new NotSupportedException("A completed scene source requires its selected draw buffer.");
        NativeSoftwareDrawingEnvironmentBuffers environments = process.Software?.EnvironmentBuffers ?? throw new NotSupportedException("A completed scene source requires its retained drawing environments.");
        int drawnBuffer = buffer ^ 1;
        ImmutableArray<byte> environment = drawnBuffer == 0 ? environments.Buffer0 : environments.Buffer1;
        NativeBattlePreparedPrimitiveFrame completed = PrepareNativePrimitiveFrame(graphics, frame) with { SceneReplaySources = null, LastCommands = ExcludeSceneCopyCommands(frame.LastCommands) };
        NativeBattleEffectTextureState sourceTextures = memory.Textures ?? throw new NotSupportedException("A completed scene source requires its retained texture image.");
        if (completed.LastCommands.HasOrderedTextureSnapshots(completed.LastTextureSnapshots?.Length ?? 0))
        {
            sourceTextures = sourceTextures with { SceneCopies = null };
        }
        NativeBattleSceneReplaySource source = new(completed, sourceTextures, BattleSceneVisibleArea.Current)
        {
            Callback = graphics.Callback,
            Buffer = checked((byte)drawnBuffer),
            DrawingEnvironment = environment,
            UiFrame = memory.UiImmediateFrame
        };
        ImmutableArray<long?> sources = frame.SceneSources ?? [null, null];
        if (sources.IsDefault || sources.Length != 2)
        {
            throw new InvalidDataException("Scene source history requires exactly two draw-buffer slots.");
        }
        long sourceId = frame.NextSceneReplaySourceId ?? checked((frame.SceneReplaySources?.Keys.DefaultIfEmpty(0).Max() ?? 0) + 1);
        if (sourceId <= 0 || frame.SceneReplaySources?.ContainsKey(sourceId) == true)
        {
            throw new InvalidDataException("Scene source identifiers must be positive and cannot reuse a retained source identifier.");
        }
        long nextSourceId = checked(sourceId + 1);
        sources = sources.SetItem(drawnBuffer, sourceId);
        if (environments.Buffer0.AsSpan().SequenceEqual(environments.Buffer1.AsSpan()))
        {
            sources = sources.SetItem(drawnBuffer ^ 1, sourceId);
        }
        ImmutableDictionary<long, NativeBattleSceneReplaySource> pool = (frame.SceneReplaySources ?? ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty).SetItem(sourceId, source);
        NativeBattlePrimitiveFrame retained = frame with { SceneSources = sources, SceneReplaySources = pool, NextSceneReplaySourceId = nextSourceId };
        retained = retained with { SceneReplaySources = NativeBattleSceneCopyProvenance.PruneSources(retained, memory.Textures!, process.TextureWindowCache) };
        return graphics with { PrimitiveFrame = retained };
    }

    internal static NativeBattleResolvedCommandList ExcludeSceneCopyCommands(NativeBattleResolvedCommandList commands)
    {
        int first = commands.FirstSceneCopy();
        if (first < 0)
        {
            return commands;
        }

        NativeBattleCommandPages<NativeBattleLogicalResolvedCommand>.Builder filtered = new();
        for (int earlier = 0; earlier < first; earlier++)
        {
            filtered.Add(commands.ReadValue(earlier));
        }
        for (int later = first + 1; later < commands.Length; later++)
        {
            NativeBattleLogicalResolvedCommand command = commands.ReadValue(later);
            if (command.Command.Opcode != 0x80)
            {
                filtered.Add(command);
            }
        }
        return new(filtered.Freeze());
    }

    private byte[] ReadNativePhysicalPrimitive(NativeBattlePrimitiveReference reference, int count)
    {
        if (NativeBattleHostedModelPackets.IsHostedReference(reference))
        {
            NativeBattleHostedModelPackets hosted = hostedModelPackets ?? throw new InvalidDataException("Hosted model packet reference has no presentation process owner.");
            return hosted.Read(reference, count);
        }
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native retained packet alias requires its process arena owners.");
        if (reference.Bank is "223CCA0" or "CDF6B0")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Effect312 static packets require their single physical owner.");
            }
            NativeBattleEffect312State state = memory.Effect312 ?? throw new NotSupportedException("Effect312 static packets require their retained physical storage.");
            return reference.Bank == "CDF6B0" ? state.ReadCapturePacket().Read(reference.ByteOffset, count) : state.Read(checked(NativeBattleEffect312Profile.BaseAddress + (uint)reference.ByteOffset), count);
        }
        if (reference.Bank is "23BF038" or "D780A0")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Effect166 static packets require their single physical owner.");
            }
            NativeBattleEffect166State state = memory.Effect166 ?? throw new NotSupportedException("Effect166 static packets require their retained physical storage.");
            return reference.Bank == "D780A0" ? state.ReadCapturePacket().Read(reference.ByteOffset, count) : state.Read(checked(NativeBattleEffect166Profile.BaseAddress + (uint)reference.ByteOffset), count);
        }
        if (reference.Bank == "1D9A020")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native final stage overlay uses its contiguous physical banks.");
            }
            NativeBattleFinalStage142State stage = NativeStage?.FinalStage142 ?? throw new NotSupportedException("Native final stage overlay requires its retained packet owner.");
            return stage.ReadOverlay(checked(NativeBattleFinalStage142.OverlayBankAddress + (uint)reference.ByteOffset), count);
        }
        if (reference.Bank == "20DFAB8" && reference.Buffer == 0)
        {
            return (memory.Arena ?? throw new NotSupportedException("Native retained effect packet alias requires its original arena.")).Read(reference.ByteOffset, count);
        }
        if (reference.Bank is "2491BC0" or "DD6780")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Tornado packet banks require their contiguous executable owners.");
            }
            NativeBattleTornado146State state = memory.Tornado146 ?? throw new NotSupportedException("Native Tornado requires its retained physical packet banks.");
            return reference.Bank == "2491BC0" ? state.Storage.Read(reference.ByteOffset, count) : (state.CapturePacket ?? throw new NotSupportedException("Native Tornado requires its executed capture template.")).AsSpan().Slice(reference.ByteOffset, count).ToArray();
        }
        if (reference.Bank is "2296A30" or "D1B490" or "2293F50" or "2294DA0" or "2295BC0")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Wall packet banks require their actual contiguous executable owners.");
            }
            NativeBattleWall189State state = memory.Wall189 ?? throw new NotSupportedException("Native Wall requires its retained executable packet banks.");
            if (reference.Bank == "2296A30")
            {
                return state.Packets.Read(reference.ByteOffset, count);
            }
            System.Collections.Immutable.ImmutableArray<byte> packet = reference.Bank switch
            {
                "D1B490" => state.ClearPacket,
                "2293F50" => state.Area,
                "2294DA0" => state.Offset,
                _ => state.Environment
            };
            return packet.AsSpan().Slice(reference.ByteOffset, count).ToArray();
        }
        if (reference.Bank is "22DB3C4" or "22BE8E8" or "D34868")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Ultra Waves packet banks require their physical contiguous owner.");
            }
            NativeBattleUltraWaves184State state = memory.UltraWaves184 ?? throw new NotSupportedException("Native Ultra Waves requires its retained executable packet banks.");
            int length = reference.Bank switch { "22DB3C4" => NativeBattleUltraWaves184Profile.PacketDrawingLength, "22BE8E8" => NativeBattleUltraWaves184Profile.QuadsLength, _ => 48 };
            if (reference.ByteOffset < 0 || count < 0 || reference.ByteOffset > length - count)
            {
                throw new InvalidDataException("Native Ultra Waves packet read leaves its physical drawing bank.");
            }
            NativeBattleEffectArena packets = reference.Bank switch { "22DB3C4" => state.Packets, "22BE8E8" => state.Quads, _ => state.CapturePackets };
            return packets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank is "24224D4" or "24059F8" or "DBAEE0")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Ultra Waves packet banks share their physical contiguous owners.");
            }
            NativeBattleUltraWaves154State state = memory.UltraWaves154 ?? throw new NotSupportedException("Native Ultra Waves requires its retained executable packet banks.");
            NativeBattleEffectArena packets = reference.Bank switch { "24224D4" => state.Packets, "24059F8" => state.Quads, _ => state.CapturePackets };
            return packets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == NativeBattleSandStorm155Profile.PacketBankId)
        {
            if (reference.Buffer != 0 || reference.ByteOffset < 0 || count < 0 || reference.ByteOffset > NativeBattleSandStorm155Profile.PacketLength - count)
            {
                throw new InvalidDataException("Sand Storm packet read leaves its actual contiguous executable banks.");
            }
            return (memory.SandStorm155 ?? throw new NotSupportedException("Sand Storm requires its retained executable packet banks.")).Packets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == "2368580")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Sand Storm uses its original executable packet owner.");
            }
            return (memory.SandStorm176 ?? throw new NotSupportedException("Native Sand Storm requires its retained executable packet bank.")).Module.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == "2476660")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Regen uses one retained physical packet bank.");
            }
            return (memory.Regen147 ?? throw new NotSupportedException("Native Regen requires its retained process storage.")).Storage.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == "230AD0C")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Bomb glow packet banks share one physical contiguous owner.");
            }
            return (memory.BombGlow179 ?? throw new NotSupportedException("Native Bomb glow requires its retained executable packet banks.")).Packets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == "243BE6C")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Sticky Web packet banks share one contiguous physical owner.");
            }
            return (memory.StickyWeb153 ?? throw new NotSupportedException("Native Sticky Web packet alias requires its retained executable banks.")).Packets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == NativeBattleNeedlesFamilyPacketArena.Bank(177))
        {
            return NativeBattleNeedlesFamilyPacketArena.Read(memory.ThousandNeedles177 ?? throw new NotSupportedException("Needles packets require their retained native banks."), reference, count);
        }
        if (reference.Bank == NativeBattleNeedlesFamilyPacketArena.Bank(178))
        {
            return NativeBattleNeedlesFamilyPacketArena.Read(memory.TenThousandNeedles178 ?? throw new NotSupportedException("Needles packets require their retained native banks."), reference, count);
        }
        if (reference.Bank is NativeBattleEffect321PacketArena.FirstBank or NativeBattleEffect321PacketArena.SecondBank)
        {
            return NativeBattleEffect321PacketArena.Read(memory.Effect321 ?? throw new NotSupportedException("Effect321 requires its retained private packet banks."), reference, count);
        }
        if (reference.Bank is NativeBattleEffect324PacketArena.FirstBank or NativeBattleEffect324PacketArena.SecondBank)
        {
            return NativeBattleEffect324PacketArena.Read(memory.Effect324 ?? throw new NotSupportedException("Effect324 requires its retained private packet banks."), reference, count);
        }
        if (reference.Bank == NativeBattleMorph172PacketArena.PacketBank)
        {
            return NativeBattleMorph172PacketArena.Read(memory.Morph172 ?? throw new NotSupportedException("Morph172 requires its retained physical packet banks."), reference, count);
        }
        if (reference.Bank == NativeBattleResonance49PacketDelivery.PacketBank)
        {
            return NativeBattleResonance49PacketDelivery.ReadStatic(memory.Resonance49 ?? throw new NotSupportedException("Resonance49 requires its retained environment packets."), reference, count);
        }
        if (reference.Bank == NativeBattleBladeShot12PacketArena.PacketBank)
        {
            return NativeBattleBladeShot12PacketArena.Read(memory.BladeShot12 ?? throw new NotSupportedException("Blade Shot12 requires its retained physical packet banks."), reference, count);
        }
        if (reference.Bank == NativeBattleChainGun190PacketArena.PacketBank)
        {
            return NativeBattleChainGun190PacketArena.Read(memory.ChainGun190 ?? throw new NotSupportedException("Chain Gun requires its retained physical packet banks."), reference, count);
        }
        if (reference.Bank == NativeBattleGatlingGun150PacketArena.PacketBank)
        {
            return NativeBattleGatlingGun150PacketArena.Read(memory.GatlingGun150 ?? throw new NotSupportedException("Gatling Gun requires its retained physical packet banks."), reference, count);
        }
        if (reference.Bank == NativeBattleGatlingGun305PacketArena.PacketBank)
        {
            return NativeBattleGatlingGun305PacketArena.Read(memory.GatlingGun305 ?? throw new NotSupportedException("Gatling Gun packets require their retained native banks."), reference, count);
        }
        if (reference.Bank == "22F421C")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Effect183 packet banks require their single contiguous physical owner.");
            }
            return (memory.Effect183 ?? throw new NotSupportedException("Effect183 requires its retained executable packet storage.")).ReadPacket(checked(NativeBattleEffect183Profile.PacketBase + (uint)reference.ByteOffset), count);
        }
        if (reference.Bank == NativeBattleMeltEye158PacketArena.PacketBank)
        {
            return NativeBattleMeltEye158PacketArena.Read(memory.MeltEye158 ?? throw new NotSupportedException("Melt-Eye packets require their retained native banks."), reference, count);
        }
        if (reference.Bank == "2466638")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Meltdown packet banks share one contiguous physical owner.");
            }
            return (memory.Meltdown148 ?? throw new NotSupportedException("Native Meltdown packet alias requires its retained executable banks.")).Packets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == "2523C98")
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Reflect packet banks share one contiguous physical owner.");
            }
            return (memory.Reflect106 ?? throw new NotSupportedException("Native Reflect packet alias requires its retained executable banks.")).Packets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == NativeBattleGuardianWorkPacketArena.PacketBank)
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native work packets have one physical buffer.");
            }
            return (memory.GuardianWorkBuffer ?? throw new NotSupportedException("Native work packet alias requires its retained physical buffer.")).Read(reference.ByteOffset, count);
        }
        if (reference.Bank == NativeBattleFullscreenOverlay.PacketBank)
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native fullscreen static packets have a single physical buffer.");
            }
            return (memory.FullscreenOverlay ?? throw new NotSupportedException("Native fullscreen packet alias requires its retained static bytes.")).Read(reference.ByteOffset, count);
        }
        if (reference.Bank is NativeBattleEffect218StaticPackets.GlobalsBank or NativeBattleEffect218StaticPackets.QuadBank)
        {
            return NativeBattleEffect218StaticPackets.Read(memory.Effect218 ?? throw new NotSupportedException("Effect218 static packet alias requires its retained physical bytes."), reference, count);
        }
        if (reference.Bank == NativeBattleGroundCaptureMemory.PacketBank)
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native ground capture statics have one physical packet bank.");
            }
            return (memory.GroundCapture ?? throw new NotSupportedException("Native ground capture packet alias requires its retained static bytes.")).Read(reference.ByteOffset, count);
        }
        if (reference.Bank == NativeBattleThundaga105CaptureMemory.PacketBank)
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native capture statics have one physical packet bank.");
            }
            return (memory.Thundaga105Capture ?? throw new NotSupportedException("Native capture packet alias requires its retained static bytes.")).Read(reference.ByteOffset, count);
        }
        if (reference.Bank == NativeBattleFatedCircle162Capture.PacketBank)
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Fated Circle capture packet alias requires its physical static buffer.");
            }
            return (NativeFileStaging ?? throw new NotSupportedException("Native Fated Circle capture requires its retained physical packet bytes.")).Read(checked((uint)reference.ByteOffset), count);
        }
        if (reference.Bank == NativeBattleHoly175WarpDrawing.PacketBank)
        {
            if (reference.Buffer != 0)
            {
                throw new InvalidDataException("Native Holy warp packets require their two interleaved banks in one physical owner.");
            }
            return (memory.Holy175 ?? throw new NotSupportedException("Native Holy warp alias requires its retained physical packet owner.")).Warp.PhysicalPackets.Read(reference.ByteOffset, count);
        }
        if (reference.Bank == NativeBattleHoly175CaptureMemory.PacketBank)
        {
            if (reference.Buffer > 1 || reference.ByteOffset / 24 != reference.Buffer)
            {
                throw new InvalidDataException("Native Holy capture packet alias requires its actual selected physical record.");
            }
            return (memory.Holy175 ?? throw new NotSupportedException("Native Holy capture packet alias requires its retained static bytes.")).BlackPackets.Read(reference.ByteOffset, count);
        }
        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native retained common packet alias requires its physical banks.");
        return (process with { PacketBank = reference.Bank, PacketBuffer = reference.Buffer }).ReadCommonPacket(reference.ByteOffset, count);
    }
}
