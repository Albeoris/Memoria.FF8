using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private (NativeBattleGraphicsState Graphics, NativeBattleEffect187Frame Frame) DrawNativeEffect187Body(NativeBattleGraphicsState graphics, NativeBattleEffect187Frame frame, uint temporaryAddress, BattleModelOwner actor, NativeBattlePackedMatrix32 offsetWorld, NativeBattleEffect187Resources resources, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleCameraState camera = NativeCamera ?? throw new NotSupportedException("Effect187 body requires its current camera.");
        NativeBattleCameraProjection projection = camera.Projection ?? throw new NotSupportedException("Effect187 body requires its current projection.");
        NativeBattleFileStaging staging = frame.Staging ?? throw new NotSupportedException("Effect187 body requires its current addressed memory.");
        NativeDeformedBodyBridge current = new(frame.Memory, frame.Effect, frame.Random, graphics, graphics.ActorModels.Get(actor), staging, NativeBattleTemporaryMemory.ReadView(staging, temporaryAddress, 464), temporaryAddress);
        NativeBattleActionMatrix world = current.Model.GeometryWorldMatrix ?? throw new NotSupportedException("Effect187 body requires its current world matrix.");
        if (ReadNativeGraphicsForeignModel(graphics, actor) is { } foreign)
        {
            NativeBattleGfGeometryBatch slices = NativeBattleForeignModelDrawing.DrawSlicedBody(foreign, world, offsetWorld.ReadMatrix(), current.Temporary, 0xA0, projection,
                frame.Memory.ScriptedGraphics ?? throw new NotSupportedException("Effect187 requires its current depth controls."), current.Model.Color40 ?? throw new NotSupportedException("Effect187 requires its current actor color."),
                pilotIdentity ?? NativeBattlePilotVisualIdentity.ForModel(187, 0x648AF0, actor));
            current = Deliver(current, slices);
            return (current.Graphics, frame with { Memory = current.Memory, Staging = current.Staging });
        }
        NativeBattleGraphicsResource resource = NativeGraphicsPoseResource(graphics, actor);
        NativeBattlePoseSource source = resource.PoseSource ?? throw new NotSupportedException("Effect187 body requires its current primary skeleton.");
        int scratchLength = checked((NativeModelCpuResources?.ScratchMaximum ?? throw new NotSupportedException("Effect187 body requires its retained projected capacity.")) * 8);
        uint scratchAddress = checked(0x196B018u - (uint)scratchLength);
        if ((current.Model.Flags0 & 0x20) == 0)
        {
            NativeBattleShadowDrawStep shadow = NativeBattleShadowDrawing.Prepare5088A0(current.Staging, new(current.Memory.GeometryRegisters ?? throw new NotSupportedException("Effect187 shadow requires its current GTE matrix."), current.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect187 shadow requires its current arithmetic.")), current.Model, projection, current.Memory.ScriptedGraphics ?? throw new NotSupportedException("Effect187 shadow requires its depth controls."), this.resources.NativeGraphics?.Rules.ShadowSource ?? throw new NotSupportedException("Effect187 shadow requires its original source."), this.resources.NativeGraphics?.PrimitiveCapabilities?.GouraudAlpha ?? throw new NotSupportedException("Effect187 shadow requires its current renderer capability."), 4121, 16, pilotIdentity: pilotIdentity is { } shadowIdentity ? shadowIdentity with { Primitive = unchecked(shadowIdentity.Primitive * 397 - 1), ResourceGeneration = NativeBattlePilotVisualLifetimes.EpochFor(resource) } : null);
            current = current with { Memory = current.Memory with { GeometryRegisters = shadow.Registers.Geometry, ScriptedColorRegisters = shadow.Registers.Colors }, Staging = NativeBattleTemporaryMemory.PublishView(shadow.Staging, shadow.TemporaryAddress, shadow.Temporary78, 120) };
            current = Deliver(current, shadow.Batch);
            current = current with { Staging = NativeBattleTemporaryMemory.Release5082D0(current.Staging, 120) };
        }
        NativeBattleActionMatrix view = camera.CapturePackedView1D97778().ReadMatrix();
        NativeBattleEffectArena context = PutMatrix(current.Temporary, 0x190, NativeBattleGfMatrices.Compose56C2F0(view, world));
        context = PutMatrix(context, 0x1B0, NativeBattleGfMatrices.Compose56C2F0(view, offsetWorld.ReadMatrix()));
        context = context.Write(4, BitConverter.GetBytes(scratchAddress)).Write(0x10, BitConverter.GetBytes((current.Model.SequenceState ?? throw new NotSupportedException("Effect187 body requires its current object mask.")).MeshMask124)).Write(0x18, BitConverter.GetBytes(current.Model.Color40 ?? throw new NotSupportedException("Effect187 body requires its current packed color.")));
        NativeBattleResourcePointer pointer = NativeDeformedGeometryPointer(current, false);
        NativeDeformedBodyBridge retainedGeometry = current;
        NativeBattleModelGeometrySource geometrySource = NativeBattleModelGeometrySource.Open(NativeModelCpuResources ?? throw new NotSupportedException("Model drawing requires its current CPU owner."), current.Staging, pointer, (offset, length) => ReadNativeDeformedGeometry(retainedGeometry, pointer, offset, length));
        int start = current.Memory.PrimitiveProcess?.ByteCursor ?? throw new NotSupportedException("Effect187 body requires its actual ordinary COMMON cursor.");
        ImmutableArray<NativeBattleActionMatrix> matrices = NativeBattleBodyBoneMatrices.Require(current.Model, source);
        ImmutableArray<NativeBattlePackedMatrix32>.Builder packedBones = ImmutableArray.CreateBuilder<NativeBattlePackedMatrix32>(matrices.Length);
        foreach (NativeBattleActionMatrix matrix in matrices)
        {
            packedBones.Add(NativeBattlePackedMatrix32.FromMatrix(matrix, null));
        }
        NativeBattleEffect167BodyStep drawn = NativeBattleEffect167BodyDrawing.Draw(current.Memory, context, temporaryAddress, geometrySource, packedBones.MoveToImmutable(), NativeBattleTemporaryMemory.ReadView(current.Staging, scratchAddress, scratchLength), scratchLength, projection, resources.BodyClipMapping, start, 17, 2, pilotIdentity: pilotIdentity is { } identity ? identity with { ResourceGeneration = geometrySource.PresentationIdentity } : null);
        current = current with { Memory = drawn.Memory, Temporary = drawn.Temporary464, Staging = NativeBattleTemporaryMemory.PublishView(current.Staging, scratchAddress, drawn.Scratch, scratchLength) };
        // A rejected attempt writes at the current cursor and never advances it. The next
        // attempt can observe those stores, but cannot read the OT header of an earlier accepted packet.
        int allocated = 0;
        foreach (NativeBattleGfGeometryAttempt attempt in drawn.Batch.Attempts)
        {
            if (attempt.ByteOffsetRelative != allocated)
            {
                throw new InvalidDataException("Effect187 clipped packet order lost its current ordinary cursor.");
            }
            if (attempt.Primitive is not null)
            {
                allocated = checked(allocated + attempt.PacketLength);
            }
        }
        if (allocated != drawn.Batch.AllocationBytes)
        {
            throw new InvalidDataException("Effect187 body packet allocation differs from its ordinary cursor advance.");
        }
        if (!drawn.Batch.Attempts.IsEmpty)
        {
            current = Deliver(current, drawn.Batch);
        }
        current = current with { Staging = NativeBattleTemporaryMemory.PublishResourceView(current.Staging, temporaryAddress, current.Temporary, 464) };
        current = RestoreNativeDeformedBody(current, source, false);
        return (current.Graphics with { ActorModels = current.Graphics.ActorModels.Set(actor, current.Model) }, frame with { Memory = current.Memory, Staging = current.Staging });

        static NativeDeformedBodyBridge Deliver(NativeDeformedBodyBridge value, NativeBattleGfGeometryBatch batch)
        {
            NativeBattlePrimitiveFrame primitive = value.Graphics.PrimitiveFrame ?? throw new NotSupportedException("Effect187 body requires its current ordering table.");
            NativeBattlePrimitiveProcess process = value.Memory.PrimitiveProcess ?? throw new NotSupportedException("Effect187 body requires its ordinary packet cursor.");
            NativeBattleCommonPacketWrite written = NativeBattleCommonPacketDelivery.Deliver(process, primitive.Pending, batch);
            return value with { Memory = value.Memory with { PrimitiveProcess = written.Process }, Graphics = value.Graphics with { PrimitiveFrame = primitive with { Pending = written.Ordering } } };
        }

        static NativeBattleEffectArena PutMatrix(NativeBattleEffectArena destination, int offset, NativeBattleActionMatrix matrix)
        {
            NativeBattlePackedMatrix32 packed = NativeBattlePackedMatrix32.FromMatrix(matrix, null);
            destination = destination.Write(offset, packed.Bytes.AsSpan(0, 18));
            return destination.Write(offset + 20, packed.Bytes.AsSpan(20, 12));
        }
    }
}
