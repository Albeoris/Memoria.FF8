using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private (NativeBattleGraphicsState Graphics, NativeBattleEffect187Frame Frame) DrawNativeEffect187Body(NativeBattleGraphicsState graphics, NativeBattleEffect187Frame frame, uint temporaryAddress, BattleModelOwner actor, NativeBattlePackedMatrix32 offsetWorld, NativeBattleEffect187Resources resources, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleCameraState camera = NativeCamera ?? throw new NotSupportedException("Effect187 body requires its current camera.");
        NativeBattleCameraProjection projection = camera.Projection ?? throw new NotSupportedException("Effect187 body requires its current projection.");
        NativeBattleFileStaging staging = frame.Staging ?? throw new NotSupportedException("Effect187 body requires its current addressed memory.");
        NativeDeformedBodyBridge current = new(frame.Memory, frame.Effect, frame.Random, graphics, graphics.ActorModels.Get(actor), staging, NativeDeformedBodyView(staging, temporaryAddress, 464), temporaryAddress);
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
        current = Draw(current with { Temporary = context }, false, NativeBattleBodyBoneMatrices.Require(current.Model, source));
        current = RestoreNativeDeformedBody(current, source, false);
        current = current with { Staging = NativeBattleTemporaryMemory.PublishResourceView(current.Staging, temporaryAddress, current.Temporary, 464) };
        return (current.Graphics with { ActorModels = current.Graphics.ActorModels.Set(actor, current.Model) }, frame with { Memory = current.Memory, Staging = current.Staging });

        NativeDeformedBodyBridge Deliver(NativeDeformedBodyBridge value, NativeBattleGfGeometryBatch batch)
        {
            NativeBattlePrimitiveFrame primitive = value.Graphics.PrimitiveFrame ?? throw new NotSupportedException("Effect187 body requires its current ordering table.");
            NativeBattlePrimitiveProcess process = value.Memory.PrimitiveProcess ?? throw new NotSupportedException("Effect187 body requires its ordinary packet cursor.");
            frame = frame with { Effect = frame.Effect with { PresentationPackets = NativeBattleEffectPresentationPackets.Record(frame.Effect.PresentationPackets, process.PacketBank!, process.PacketBuffer, process.ByteCursor!.Value, batch) } };
            NativeBattleCommonPacketWrite written = NativeBattleCommonPacketDelivery.Deliver(process, primitive.Pending, batch);
            return value with { Memory = value.Memory with { PrimitiveProcess = written.Process }, Graphics = value.Graphics with { PrimitiveFrame = primitive with { Pending = written.Ordering } } };
        }

        NativeDeformedBodyBridge Draw(NativeDeformedBodyBridge value, bool linked, ImmutableArray<NativeBattleActionMatrix> matrices)
        {
            NativeBattleResourcePointer pointer = NativeDeformedGeometryPointer(value, linked);
            NativeBattleModelGeometrySource geometrySource = NativeBattleModelGeometrySource.Open(NativeModelCpuResources ?? throw new NotSupportedException("Model drawing requires its current CPU owner."), value.Staging, pointer, (offset, length) => ReadNativeDeformedGeometry(value, pointer, offset, length));
            int start = value.Memory.PrimitiveProcess?.ByteCursor ?? throw new NotSupportedException("Effect187 body requires its actual ordinary COMMON cursor.");
            NativeBattleEffect167BodyStep drawn = NativeBattleEffect167BodyDrawing.Draw(value.Memory, value.Temporary, temporaryAddress, geometrySource, matrices.Select(matrix => NativeBattlePackedMatrix32.FromMatrix(matrix, null)).ToImmutableArray(), NativeDeformedBodyView(value.Staging, scratchAddress, scratchLength), scratchLength, projection, Enumerable.Range(0, 56).Select(index => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(resources.ReadStatic(0xE4206C + (uint)(index * 4), 4))).ToImmutableArray(), start, 17, 2, pilotIdentity: pilotIdentity is { } identity ? identity with { ResourceGeneration = geometrySource.PresentationIdentity } : null);
            value = value with { Memory = drawn.Memory, Temporary = drawn.Temporary464, Staging = NativeBattleTemporaryMemory.PublishView(value.Staging, scratchAddress, drawn.Scratch, scratchLength) };
            foreach (NativeBattleGfGeometryAttempt attempt in drawn.Batch.Attempts)
            {
                if (value.Memory.PrimitiveProcess!.ByteCursor != start + attempt.ByteOffsetRelative)
                {
                    throw new InvalidDataException("Effect187 clipped packet order lost its current ordinary cursor.");
                }
                value = Deliver(value, new([attempt with { ByteOffsetRelative = 0 }], attempt.Primitive is null ? 0 : attempt.PacketLength));
            }
            if (value.Memory.PrimitiveProcess!.ByteCursor != start + drawn.Batch.AllocationBytes)
            {
                throw new InvalidDataException("Effect187 body packet allocation differs from its ordinary cursor advance.");
            }
            return value with { Staging = NativeBattleTemporaryMemory.PublishResourceView(value.Staging, temporaryAddress, value.Temporary, 464) };

        }

        static NativeBattleEffectArena PutMatrix(NativeBattleEffectArena destination, int offset, NativeBattleActionMatrix matrix)
        {
            NativeBattlePackedMatrix32 packed = NativeBattlePackedMatrix32.FromMatrix(matrix, null);
            destination = destination.Write(offset, packed.Bytes.AsSpan(0, 18));
            return destination.Write(offset + 20, packed.Bytes.AsSpan(20, 12));
        }


    }
}
