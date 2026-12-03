using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect79Profile;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private (NativeBattleGraphicsState Graphics, NativeBattleEffect79Frame Frame) DrawNativeEffect79Body(NativeBattleGraphicsState graphics, NativeBattleEffect79Frame frame, uint bodyAddress, Func<NativeBattleEffect79Frame, NativeBattleGfGeometryBatch, uint, ushort, NativeBattleEffect79Frame> deliver, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleEffectArena context = NativeBattleEffect79Controller.ReadBytes(frame, bodyAddress, BodyContextLength);
        BattleModelOwner actor = frame.State.ReadModelReference(checked(bodyAddress + 0xA8), 2);
        NativeBattleGraphicsResource resource = NativeGraphicsPoseResource(graphics, actor);
        NativeBattleModelTextureOwner? material = SelectNativeModelMaterial(graphics, actor, frame.Memory.Textures);
        NativeBattlePoseSource pose = resource.PoseSource ?? throw new NotSupportedException("Effect79 requires its current target skeleton.");
        _ = resource.LinkedGeometry ?? throw new NotSupportedException("Effect79 requires observed linked geometry presence.");
        NativeBattleCameraState camera = NativeCamera ?? throw new NotSupportedException("Effect79 requires its camera.");
        NativeBattleActionMatrix world = graphics.ActorModels.Get(actor).GeometryWorldMatrix ?? throw new NotSupportedException("Effect79 requires its current target world matrix.");
        NativeBattlePackedMatrix32 packedWorld = NativeBattlePackedMatrix32.FromMatrix(world, null);
        NativeBattleEffectArena worldBytes = NativeBattleEffectArena.Clear().MarkUnknown(0, 32).Write(0, packedWorld.Bytes.AsSpan());
        worldBytes = worldBytes.MarkUnknown(18, 2);
        context = NativeBattleEffectNodeContextMemory.Copy(worldBytes, 0, context, 0x20, 32);
        frame = Restore(frame);
        NativeBattlePackedMatrix32 view = camera.CapturePackedView1D97778();
        NativeBattleGeometryRegisterStep registers = new(frame.Memory.GeometryRegisters ?? throw new NotSupportedException("Effect79 requires its current geometry registers."), frame.Memory.ScriptedColorRegisters ?? throw new NotSupportedException("Effect79 requires its current arithmetic registers."));
        registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, view.ReadMatrix(), true, false, view.Known[18] && view.Known[19] ? BinaryPrimitives.ReadInt16LittleEndian(view.Bytes.AsSpan().Slice(18, 2)) : null) };
        for (int column = 0; column < 3; column++)
        {
            registers = NativeBattleGeometry.LoadIrColumn(registers, unchecked((ushort)world.Rotation[column]), unchecked((ushort)world.Rotation[3 + column]), unchecked((ushort)world.Rotation[6 + column]));
            registers = NativeBattleGeometry.Transform(registers, false, true);
            for (int row = 0; row < 3; row++)
            {
                context = context.Write(0x40 + (row * 3 + column) * 2, BitConverter.GetBytes(unchecked((short)(registers.Colors.Ir[row] ?? throw new NotSupportedException("Effect79 matrix multiplication requires current IR.")))));
            }
        }
        registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, view.ReadMatrix(), false, true, null) };
        registers = NativeBattleGeometry.LoadVector(registers, 0, new(unchecked((short)world.X), unchecked((short)world.Y), unchecked((short)world.Z)), null);
        registers = NativeBattleGeometry.Transform(registers);
        for (int row = 0; row < 3; row++)
        {
            context = context.Write(0x54 + row * 4, BitConverter.GetBytes(registers.Colors.Mac[row] ?? throw new NotSupportedException("Effect79 matrix translation requires full current MAC.")));
        }
        frame = frame with { Memory = frame.Memory with { GeometryRegisters = registers.Geometry, ScriptedColorRegisters = registers.Colors } };
        //7BD020 writes the world and composed matrix lanes while the context's model bindings stay live.
        frame = frame with { State = frame.State.WriteView(bodyAddress + 0x20, context, 0x20, 32).WriteView(bodyAddress + 0x40, context, 0x40, 18).WriteView(bodyAddress + 0x54, context, 0x54, 12) };
        Draw(false, NativeBattleBodyBoneMatrices.Require(graphics.ActorModels.Get(actor), pose));
        if (graphics.ActorModels.Get(actor).LinkedTransform is not null)
        {
            Draw(true, NativeBattleBodyBoneMatrices.Require(graphics.ActorModels.Get(actor), pose));
        }
        frame = Restore(frame);
        return (graphics, frame);

        NativeBattleEffect79Frame Restore(NativeBattleEffect79Frame current)
        {
            NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(current.Staging!, 88);
            NativeBattleBodyBonePreparation restored = NativeBattleBodyBoneTemporary.Prepare508C90(graphics.ActorModels.Get(actor), pose, NativeDeformedBodyView(allocation.Staging, allocation.Address, 88));
            graphics = graphics with { ActorModels = graphics.ActorModels.Set(actor, restored.Model) };
            NativeBattleFileStaging staged = NativeBattleTemporaryMemory.PublishView(allocation.Staging, allocation.Address, restored.Temporary58, 88);
            return current with { Staging = NativeBattleTemporaryMemory.Release5082D0(staged, 88) };
        }
        void Draw(bool linked, ImmutableArray<NativeBattleActionMatrix> matrices)
        {
            NativeBattleTemporaryAllocation allocated = NativeBattleTemporaryMemory.Allocate5082B0(frame.Staging!, 168);
            NativeBattleEffectArena temporary = NativeDeformedBodyView(allocated.Staging, allocated.Address, 168);
            uint color = graphics.ActorModels.Get(actor).Color40 ?? throw new NotSupportedException("Effect79 requires its actual caster color.");
            uint mask = graphics.ActorModels.Get(actor).SequenceState?.MeshMask124 ?? throw new NotSupportedException("Effect79 requires its actual caster object mask.");
            NativeDeformedBodyBridge bridge = new(frame.Memory, frame.Effect, frame.Random, graphics, graphics.ActorModels.Get(actor), allocated.Staging, temporary, allocated.Address);
            NativeBattleResourcePointer pointer = NativeDeformedGeometryPointer(bridge, linked);
            NativeBattleModelGeometrySource geometrySource = NativeBattleModelGeometrySource.Open(NativeModelCpuResources ?? throw new NotSupportedException("Model drawing requires its current CPU owner."), allocated.Staging, pointer, (offset, length) => ReadNativeDeformedGeometry(bridge, pointer, offset, length));
            // The body callback writes every row lane before using it. Larger model rows live only
            // in this detached view; the native descriptor and adjacent globals keep their original extent.
            NativeBattleEffectArena rows = frame.State.ReadView(TransformedAddress, TransformedLength);
            NativeBattleEffect79BodyDrawingStep drawn = NativeBattleEffect79BodyDrawing.Draw(frame.Memory, context, temporary, geometrySource, matrices.Select(matrix => NativeBattlePackedMatrix32.FromMatrix(matrix, null)).ToImmutableArray(), color, mask, camera.Projection ?? throw new NotSupportedException("Effect79 requires its projection."), frame.Memory.ScriptedGraphics ?? throw new NotSupportedException("Effect79 requires depth controls."), rows, NativeBattleEffect79BodyDrawing.MaximumBodyRowLength, this.resources.NativeGraphics!.Rules.SummonColors ?? throw new NotSupportedException("Effect79 requires its arithmetic constants."), pilotIdentity: pilotIdentity is { } identity ? identity with { ModelOwner = actor, Primitive = linked ? 1 : 0, ResourceGeneration = geometrySource.PresentationIdentity } : null);
            NativeBattleFileStaging staged = NativeBattleTemporaryMemory.PublishResourceView(allocated.Staging, allocated.Address, drawn.Temporary168, 168);
            frame = frame with { Memory = drawn.Memory, State = frame.State.WriteView(TransformedAddress, drawn.Rows, TransformedLength), Staging = NativeBattleTemporaryMemory.Release5082D0(staged, 168) };
            frame = deliver(frame, BindNativeModelMaterial(drawn.Batch, material), 0x1D8E054, 0);

        }
    }
    private NativeBattleEffect79Frame ObserveNativeEffect79Anchor(NativeBattleGraphicsState graphics, NativeBattleEffect79Frame frame, uint taskAddress, uint contextAddress)
    {
        BattleModelOwner actor = NativeBattleEffect79Controller.Read(frame, taskAddress).ReadExecutionReference<BattleExecutionReference.Model>(0x2C, 1).Owner;
        NativeBattleGraphicsModel model = graphics.ActorModels.Get(actor);
        NativeBattleModelTransform transform = model.Transform ?? throw new NotSupportedException("Effect79 anchor requires its current caster transform.");
        NativeBattlePoseSource pose = NativeGraphicsPoseResource(graphics, actor).PoseSource ?? throw new NotSupportedException("Effect79 anchor requires its current caster skeleton.");
        NativeBattleGraphicsModel temporary = model with { Transform = transform with { Position28 = new(0, 0, 0) }, GeometryWorldMatrix = NativeBattleCuragaMatrices.Identity8DD770() };
        NativeBattleBoneAnchorProducer producer = NativeBattlePoseMatrices.ResolveBoneAnchor502170(temporary, pose, 0xF1, 0);
        frame = ObserveNativeEffect79BoneAnchor(frame, producer);
        NativeBattleEffectMemory observed = frame.Memory;
        NativeBattleVector point = producer.Enabled ? new(unchecked((short)observed.ScriptedColorRegisters!.Mac[0]!.Value), unchecked((short)observed.ScriptedColorRegisters!.Mac[1]!.Value), unchecked((short)observed.ScriptedColorRegisters!.Mac[2]!.Value)) : producer.DisabledPosition;
        NativeBattleEffectArena destination = NativeBattleEffect79Controller.ReadBytes(frame, contextAddress + 0x70, 8);
        destination = destination.Write(0, BitConverter.GetBytes(point.X)).Write(2, BitConverter.GetBytes(point.Y)).Write(4, BitConverter.GetBytes(point.Z));
        return NativeBattleEffect79Controller.WriteBytes(frame with { Memory = observed }, contextAddress + 0x70, destination, 8);
    }
}
