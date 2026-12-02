using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect83Profile;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private static NativeBattleEffect83Frame CaptureNativeEffect83Target(NativeBattleEffect83Frame frame, uint taskAddress, NativeBattleGraphicsState graphics, NativeBattleModelAliases aliases, bool remastered)
    {
        NativeBattleModulePoolTask task = NativeBattleEffect83Controller.Read(frame, taskAddress);
        BattleModelOwner actor = task.ReadExecutionReference<BattleExecutionReference.Model>(0x2D, 1).Owner;
        _ = graphics.ActorModels.Get(actor);
        uint body = checked(taskAddress + 0x6C);
        frame = NativeBattleEffect83Controller.ClearBytes(frame, body, 88);
        NativeBattleEffectArena context = NativeBattleEffect83Controller.ReadBytes(frame, body, 88);
        uint transformedAddress = remastered ? RemasteredTransformedAddress : TransformedAddress;
        context = context.Write(0x40, BitConverter.GetBytes(transformedAddress)).Write(0x44, BitConverter.GetBytes(DescriptorAddress)).Write(0x4C, BitConverter.GetBytes(0x25C9F74u)).Write(0x50, BitConverter.GetBytes(0x25C9F74u));
        frame = NativeBattleEffect83Controller.WriteBytes(frame, body, context, 88);
        task = NativeBattleEffect83Controller.Read(frame, taskAddress);
        task.WriteExecutionReference(0xB4, 4, new BattleExecutionReference.Model(actor), aliases.EncodeAddress(actor));
        frame = NativeBattleEffect83Controller.Write(frame, taskAddress, task);
        NativeBattleEffect83State state = frame.State.WriteDword(DescriptorAddress + 4, transformedAddress).WriteWord(DescriptorAddress + 0x14, 0).WriteWord(DescriptorAddress + 0x16, 0).WriteWord(DescriptorAddress + 0x18, 320).WriteWord(DescriptorAddress + 0x1A, 0).Write(DescriptorAddress + 0x1C, [128, 128, 128]).WriteDword(DescriptorAddress + 0x20, uint.MaxValue).WriteWord(DescriptorAddress + 0x24, 0).WriteDword(0x25CF3F0, 0x209FAB8);
        NativeBattleGuardianWorkBuffer work = frame.Memory.GuardianWorkBuffer ?? throw new NotSupportedException("Effect83 requires its separately retained work buffer.");
        return frame with { State = state, Memory = frame.Memory with { GuardianWorkBuffer = work.Write(0, new byte[FaceClearLength]) } };
    }

    private (NativeBattleGraphicsState Graphics, NativeBattleEffect83Frame Frame) DrawNativeEffect83Target(NativeBattleGraphicsState graphics, NativeBattleEffect83Frame frame, uint bodyAddress, Func<NativeBattleEffect83Frame, NativeBattleGfGeometryBatch, uint, ushort, NativeBattleEffect83Frame> deliver, bool remastered)
    {
        NativeBattleEffectArena context = NativeBattleEffect83Controller.ReadBytes(frame, bodyAddress, 88);
        uint taskAddress = checked(bodyAddress - 0x6C);
        BattleModelOwner actor = NativeBattleEffect83Controller.Read(frame, taskAddress).ReadExecutionReference<BattleExecutionReference.Model>(0xB4, 4).Owner;
        NativeBattleGraphicsResource resource = NativeGraphicsPoseResource(graphics, actor);
        NativeBattlePoseSource pose = resource.PoseSource ?? throw new NotSupportedException("Effect83 requires its current target skeleton.");
        _ = resource.LinkedGeometry ?? throw new NotSupportedException("Effect83 requires observed linked geometry presence.");
        NativeBattleCameraState camera = NativeCamera ?? throw new NotSupportedException("Effect83 requires its camera.");
        NativeBattleActionMatrix world = graphics.ActorModels.Get(actor).GeometryWorldMatrix ?? throw new NotSupportedException("Effect83 requires its current target world matrix.");
        NativeBattlePackedMatrix32 packedWorld = NativeBattlePackedMatrix32.FromMatrix(world, null);
        NativeBattleEffectArena worldBytes = NativeBattleEffectArena.Clear().MarkUnknown(0, 32).Write(0, packedWorld.Bytes.AsSpan());
        worldBytes = worldBytes.MarkUnknown(18, 2);
        context = NativeBattleEffectNodeContextMemory.Copy(worldBytes, 0, context, 0, 32);
        frame = Restore(frame);
        NativeBattlePackedMatrix32 view = camera.CapturePackedView1D97778();
        NativeBattleGeometryRegisterStep registers = new(frame.Memory.GeometryRegisters ?? throw new NotSupportedException("Effect83 requires its current geometry registers."), frame.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect83 requires its current arithmetic registers."));
        registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, view.ReadMatrix(), true, false, view.Known[18] && view.Known[19] ? BinaryPrimitives.ReadInt16LittleEndian(view.Bytes.AsSpan().Slice(18, 2)) : null) };
        for (int column = 0; column < 3; column++)
        {
            registers = NativeBattleGeometry.LoadIrColumn(registers, unchecked((ushort)world.Rotation[column]), unchecked((ushort)world.Rotation[3 + column]), unchecked((ushort)world.Rotation[6 + column]));
            registers = NativeBattleGeometry.Transform(registers, false, true);
            for (int row = 0; row < 3; row++)
            {
                context = context.Write(0x20 + (row * 3 + column) * 2, BitConverter.GetBytes(unchecked((short)(registers.Colors.Ir[row] ?? throw new NotSupportedException("Effect83 matrix multiplication requires current IR.")))));
            }
        }
        registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, view.ReadMatrix(), false, true, null) };
        registers = NativeBattleGeometry.LoadVector(registers, 0, new(unchecked((short)world.X), unchecked((short)world.Y), unchecked((short)world.Z)), null);
        registers = NativeBattleGeometry.Transform(registers);
        for (int row = 0; row < 3; row++)
        {
            context = context.Write(0x34 + row * 4, BitConverter.GetBytes(registers.Colors.Mac[row] ?? throw new NotSupportedException("Effect83 matrix translation requires full current MAC.")));
        }
        frame = frame with { Memory = frame.Memory with { GeometryRegisters = registers.Geometry, ScriptedColorRegisters = registers.Colors } };
        frame = NativeBattleEffect83Controller.WriteBytes(frame, bodyAddress, context, 0x40);
        Draw(false, NativeBattleBodyBoneMatrices.Require(graphics.ActorModels.Get(actor), pose));
        if (graphics.ActorModels.Get(actor).LinkedTransform is not null)
        {
            NativeBattlePoseSource linkedPose = resource.LinkedPoseSource ?? throw new NotSupportedException("Effect83 linked target requires its skeleton.");
            NativeBattleBodyBoneMatrices linked = graphics.ActorModels.Get(actor).CurrentLinkedBoneMatrices ?? throw new NotSupportedException("Effect83 linked target requires its current bones.");
            ImmutableArray<NativeBattleActionMatrix> matrices = NativeBattleBodyBoneMatrices.Require(graphics.ActorModels.Get(actor) with { CurrentBodyBoneMatrices = linked }, linkedPose);
            Draw(true, matrices);
        }
        frame = Restore(frame);
        return (graphics, frame);

        NativeBattleEffect83Frame Restore(NativeBattleEffect83Frame current)
        {
            NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(current.Staging!, 88);
            NativeBattleBodyBonePreparation restored = NativeBattleBodyBoneTemporary.Prepare508C90(graphics.ActorModels.Get(actor), pose, NativeDeformedBodyView(allocation.Staging, allocation.Address, 88));
            graphics = graphics with { ActorModels = graphics.ActorModels.Set(actor, restored.Model) };
            NativeBattleFileStaging staged = NativeBattleTemporaryMemory.PublishView(allocation.Staging, allocation.Address, restored.Temporary58, 88);
            return current with { Staging = NativeBattleTemporaryMemory.Release5082D0(staged, 88) };
        }
        void Draw(bool linked, ImmutableArray<NativeBattleActionMatrix> matrices)
        {
            NativeBattleTemporaryAllocation allocated = NativeBattleTemporaryMemory.Allocate5082B0(frame.Staging!, 148);
            NativeBattleEffectArena temporary = NativeDeformedBodyView(allocated.Staging, allocated.Address, 148);
            uint color = graphics.ActorModels.Get(actor).Color40 ?? throw new NotSupportedException("Effect83 requires its actual target color.");
            uint mask = graphics.ActorModels.Get(actor).SequenceState?.MeshMask124 ?? throw new NotSupportedException("Effect83 requires its actual target object mask.");
            temporary = temporary.Write(0x48, BitConverter.GetBytes((color & 0xFFFFFF) | 0x24000000)).Write(0x4C, BitConverter.GetBytes((color & 0xFFFFFF) | 0x2C000000)).Write(0x50, BitConverter.GetBytes(mask)).Write(0x90, context.Read(0x54, 2));
            NativeDeformedBodyBridge bridge = new(frame.Memory, frame.Effect, frame.Random, graphics, graphics.ActorModels.Get(actor), allocated.Staging, temporary, allocated.Address);
            NativeBattleResourcePointer pointer = NativeDeformedGeometryPointer(bridge, linked);
            NativeBattleModelGeometrySource geometrySource = NativeBattleModelGeometrySource.Open(NativeModelCpuResources ?? throw new NotSupportedException("Model drawing requires its current CPU owner."), allocated.Staging, pointer, (offset, length) => ReadNativeDeformedGeometry(bridge, pointer, offset, length));
            int transformedLength = NativeBattleEffect83SpiralDrawing.RequiredTransformedLength(geometrySource, mask, remastered);
            int faceLength = NativeBattleEffect83SpiralDrawing.RequiredFaceLength(geometrySource, mask);
            (byte[] bytes, bool[] known) = context.ReadSnapshot(0x20, 32);
            NativeBattlePackedMatrix32 basis = new(bytes.ToImmutableArray(), known.ToImmutableArray());
            uint faceAddress = frame.State.ReadDword(0x25CF3F0);
            int workOffset = checked((int)(faceAddress - 0x209FAB8));
            NativeBattleGuardianWorkBuffer work = frame.Memory.GuardianWorkBuffer ?? throw new NotSupportedException("Effect83 requires its current face records.");
            NativeBattleEffectArena faces = NativeBattleEffectArena.Clear().Write(0, work.Read(workOffset, faceLength));
            // The relocated workspace is shared scratch. This draw produces every lane it reads before using it.
            NativeBattleEffectArena transformed = remastered ? NativeBattleEffectArena.Clear().MarkUnknown(0, transformedLength) : frame.State.ReadView(TransformedAddress, transformedLength);
            NativeBattleEffect83SpiralDrawingStep drawn = NativeBattleEffect83SpiralDrawing.Draw(frame.Memory, temporary, geometrySource, matrices.Select(matrix => NativeBattlePackedMatrix32.FromMatrix(matrix, null)).ToImmutableArray(), basis, camera.Projection ?? throw new NotSupportedException("Effect83 requires its projection."), frame.Memory.ScriptedGraphics ?? throw new NotSupportedException("Effect83 requires its depth controls."), transformed, transformedLength, faces, NativeBattlePilotVisualLifetimes.Identity(83, NativeBattleEffect83Controller.Read(frame, checked(bodyAddress - 0x6C)), linked ? 1 : 0) with { ModelOwner = actor, ResourceGeneration = geometrySource.PresentationIdentity }, faceLength);
            NativeBattleFileStaging staged = NativeBattleTemporaryMemory.PublishResourceView(allocated.Staging, allocated.Address, drawn.Temporary148, 148);
            NativeBattleEffect83State state = remastered ? frame.State : frame.State.WriteView(TransformedAddress, drawn.Transformed, transformedLength);
            frame = frame with { Memory = drawn.Memory with { GuardianWorkBuffer = work.Write(workOffset, drawn.Faces.Read(0, faceLength)) }, State = state, Staging = NativeBattleTemporaryMemory.Release5082D0(staged, 148) };
            frame = deliver(frame, drawn.Batch, 0x25C9F74, 0);

        }
    }
}
