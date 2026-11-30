using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal readonly record struct NativeBattleActProgrammeLayout(int MaterialOffset, int MorphPointerOffset, uint ScratchBaseGlobal, uint ScratchOffset, int ScratchLength, uint PacketCursorGlobal);

internal sealed record NativeBattleActProgrammeActorPresentation<TFrame>(Func<TFrame, bool> IsCaptured, Func<TFrame, NativeBattlePilotVisualIdentity?> Read, Func<TFrame, NativeBattlePilotVisualIdentity?, TFrame> Write);

internal sealed class NativeBattleActProgramme<TFrame, TResources, TInputs>(
    NativeBattleEffectFrameMemory<TFrame> memory,
    NativeBattleActProgrammeLayout layout,
    Func<TResources, uint, NativeBattleGfAnimationSource> readAct,
    Func<TResources, uint, NativeBattleStaticMeshResource> readGeometry,
    Func<TFrame, uint, uint> readGlobal,
    Func<TInputs, TFrame, NativeBattleCameraProjection> readProjection,
    Func<TInputs, NativeBattleSummonColors> readColors,
    Func<TInputs, TFrame, NativeBattleGfGeometryBatch, uint, TFrame> submit,
    NativeBattleActProgrammeActorPresentation<TFrame>? actorPresentation = null,
    Func<TInputs, TFrame, NativeBattlePackedMatrix32>? readView = null,
    bool useAlternateEuler = false)
{
    public TFrame Initialize(TFrame frame, uint workspace, uint source, int clearBytes, TResources resources)
    {
        NativeBattleEffectMemory owner = memory.GetMemory(frame);
        ImmutableArray<NativeBattleEffectTaskPool> pools = memory.GetPools(frame);
        NativeBattleGfAnimationWorkspace cache = NativeBattleEffectTaskMemory.BorrowAnimationWorkspace(owner, pools, workspace, clearBytes);
        cache = cache.Initialize7016B0(readAct(resources, source), clearBytes);
        NativeBattleEffectTaskMemory.PublishAnimationWorkspace(owner, pools, workspace, cache);
        if (actorPresentation?.IsCaptured(frame) == true)
        {
            NativeBattleSelectedProgrammeVisuals.Allocated(pools, workspace);
        }
        return frame;
    }

    public (TFrame Frame, int Remaining) Advance(TFrame frame, uint workspace, int length, NativeBattleEffectArena caller, TResources resources, TInputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleGfAnimationWorkspace Current() => NativeBattleEffectTaskMemory.BorrowAnimationWorkspace(memory.GetMemory(frame), memory.GetPools(frame), workspace, length);
        NativeBattleGfAnimationSource source = readAct(resources, Current().ResourceAddress);
        NativeBattleGfAnimationAdvance result = Current().Advance701970(source, 0, (cache, node) =>
        {
            NativeBattleEffectTaskMemory.PublishAnimationWorkspace(memory.GetMemory(frame), memory.GetPools(frame), workspace, cache);
            if (actorPresentation is { } actor)
            {
                NativeBattlePilotVisualIdentity? parent = actor.Read(frame);
                NativeBattlePilotVisualIdentity? identity = actor.IsCaptured(frame) ? NativeBattleActor33Presentation.Workspace(parent, memory.GetPools(frame), workspace, source.Address, node.ResourceOffset) : null;
                frame = actor.Write(frame, identity);
                frame = DrawNode(frame, source, node, caller, resources, inputs);
                frame = actor.Write(frame, parent);
            }
            else
            {
                frame = DrawNode(frame, source, node, caller, resources, inputs, ViewNodeIdentity(pilotIdentity, workspace, source, node));
            }
            return Current();
        });
        NativeBattleEffectTaskMemory.PublishAnimationWorkspace(memory.GetMemory(frame), memory.GetPools(frame), workspace, result.Workspace);
        return (frame, result.Remaining);
    }

    private static NativeBattlePilotVisualIdentity? ViewNodeIdentity(NativeBattlePilotVisualIdentity? parent, uint workspace, NativeBattleGfAnimationSource source, NativeBattleGfAnimationNode node)
    {
        return parent is { } identity ? identity with { Primitive = node.ResourceOffset, ResourceGeneration = unchecked((((long)source.Address << 32) | workspace) * 397 ^ node.GeometryIndex) } : null;
    }

    public TFrame DrawNode(TFrame frame, NativeBattleGfAnimationSource source, NativeBattleGfAnimationNode node, NativeBattleEffectArena caller, TResources resources, TInputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        if (!NativeBattleActMeshRendering.Visible(node))
        {
            return frame;
        }
        (frame, uint temporary) = memory.Allocate(frame, 88);
        uint geometry = checked(source.Address + BinaryPrimitives.ReadUInt32LittleEndian(source.Data.AsSpan().Slice(8 + node.GeometryIndex * 4)));
        NativeBattleStaticMeshResource mesh = readGeometry(resources, geometry);
        int count = BinaryPrimitives.ReadInt32LittleEndian(mesh.Bytes.AsSpan().Slice(4));
        int shapes = BinaryPrimitives.ReadInt32LittleEndian(mesh.Bytes.AsSpan().Slice(8));
        if (count < 0 || node.Word40 < 0 || node.Word42 < 0 || node.Word40 >= shapes || node.Word42 >= shapes)
        {
            throw new InvalidDataException("The programme requires its current selected geometry shapes.");
        }
        NativeBattleSummonColors colors = readColors(inputs);
        bool morph = node.Word40 != node.Word42 && node.Scalar38 is not (0 or 4096);
        int selected = node.Word40 != node.Word42 && node.Scalar38 == 4096 ? node.Word42 : node.Word40;
        uint vertices = checked(geometry + 12 + (uint)(selected * count * 8));
        if (morph)
        {
            vertices = ReadDword(caller, layout.MorphPointerOffset);
            if (vertices != checked(readGlobal(frame, layout.ScratchBaseGlobal) + layout.ScratchOffset) || count * 8 > layout.ScratchLength)
            {
                throw new InvalidDataException("The programme morph requires its current physical scratch rows.");
            }
            NativeBattleGeometryRegisterStep registers = memory.Registers(frame);
            for (int vertex = 0; vertex < count; vertex++)
            {
                registers = Weight(registers, Shape(node.Word40, vertex), 4096 - node.Scalar38, false);
                registers = Weight(registers, Shape(node.Word42, vertex), node.Scalar38, true);
                NativeBattleEffectArena xyz = NativeBattleEffectFrameMemory.PutPoint(NativeBattleEffectArena.Clear(), 0, new(unchecked((short)registers.Colors.Ir[0]!.Value), unchecked((short)registers.Colors.Ir[1]!.Value), unchecked((short)registers.Colors.Ir[2]!.Value)));
                frame = memory.WriteBytes(frame, checked(vertices + (uint)(vertex * 8)), xyz, 6);
            }
            frame = memory.Publish(frame, registers);
        }
        (frame, NativeBattleActionMatrix rotation) = readView is null ? TransformCaller(frame, caller, node) : TransformView(frame, caller, node, readView(inputs, frame));
        NativeBattleVector scale = node.Vector24;
        if (scale is not { X: 4096, Y: 4096, Z: 4096 })
        {
            rotation = (node.Header & 0x100) != 0 ? rotation with { Rotation = NativeBattleGfMatrices.Multiply56C090(rotation, new([scale.X, 0, 0, 0, scale.Y, 0, 0, 0, scale.Z], 0, 0, 0, 4096)).Rotation } : NativeBattlePoseMatrices.Scale56BEF0(rotation, scale.X, scale.Y, scale.Z);
        }
        frame = memory.LoadMatrix(frame, NativeBattlePackedMatrix32.FromMatrix(rotation, null));
        NativeBattleEffectArena context = memory.ReadBytes(frame, temporary, 88);
        context = PutDword(context, 0, geometry);
        context = PutDword(context, 4, vertices);
        context = PutDword(context, 12, unchecked((uint)(int)node.Scalar36));
        context = PutDword(context, 0x18, ReadDword(caller, layout.MaterialOffset));
        context = PutDword(context, 0x1C, node.Scalar36 == 0 ? 0x2030u : 0x20F0u);
        if (node.Scalar36 != 0)
        {
            context = PutDword(context, 8, node.Color32);
        }
        frame = memory.WriteBytes(frame, temporary, context, 88);
        (NativeBattleVector Vertex, short? W) ReadRow(int offset)
        {
            NativeBattleEffectArena row = morph ? memory.ReadBytes(frame, checked(vertices + (uint)offset), 8) : NativeBattleEffectArena.Clear().Write(0, source.Data.AsSpan().Slice(checked((int)(vertices - source.Address)) + offset, 8));
            (byte[] bytes, bool[] known) = row.ReadSnapshot(0, 8);
            if (!known.Take(6).All(value => value))
            {
                throw new NotSupportedException("The selected programme vertex requires its current XYZ bytes.");
            }
            return (new NativeBattleVector(BinaryPrimitives.ReadInt16LittleEndian(bytes), BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(2)), BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(4))), known[6] && known[7] ? BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(6)) : (short?)null);
        }
        NativeBattlePilotVisualIdentity? identity = actorPresentation is { } actor ? NativeBattleActor33Presentation.Resource(actor.Read(frame), geometry, vertices) : pilotIdentity;
        NativeBattleDefaultActMeshStep draw = NativeBattleDefaultActMesh.Draw(memory.GetMemory(frame), source, checked((int)(geometry - source.Address)), context, readProjection(inputs, frame), colors, offset => ReadRow(offset).Vertex, offset => ReadRow(offset).W, 17, 2, pilotIdentity: identity);
        frame = memory.WriteBytes(memory.WithMemory(frame, draw.Memory), temporary, draw.Context88, 88);
        frame = submit(inputs, frame, draw.Batch, layout.PacketCursorGlobal);
        return memory.Release(frame, 88);

        NativeBattleVector Shape(int shape, int vertex)
        {
            int offset = checked((int)(geometry - source.Address) + 12 + (shape * count + vertex) * 8);
            ReadOnlySpan<byte> row = source.Data.AsSpan().Slice(offset, 6);
            return new(BinaryPrimitives.ReadInt16LittleEndian(row), BinaryPrimitives.ReadInt16LittleEndian(row[2..]), BinaryPrimitives.ReadInt16LittleEndian(row[4..]));
        }
        NativeBattleGeometryRegisterStep Weight(NativeBattleGeometryRegisterStep registers, NativeBattleVector vector, int factor, bool accumulate)
        {
            registers = NativeBattleGeometry.LoadIrColumn(registers with { Colors = registers.Colors with { Ir0 = unchecked((uint)factor) } }, unchecked((ushort)vector.X), unchecked((ushort)vector.Y), unchecked((ushort)vector.Z));
            return NativeBattleRaldo19BallRendering.Weighted(registers, accumulate, colors);
        }
    }

    private (TFrame Frame, NativeBattleActionMatrix Matrix) TransformCaller(TFrame frame, NativeBattleEffectArena caller40, NativeBattleGfAnimationNode node)
    {
        (byte[] matrixBytes, bool[] matrixKnown) = caller40.ReadSnapshot(0, 32);
        NativeBattlePackedMatrix32 caller = new(matrixBytes.ToImmutableArray(), matrixKnown.ToImmutableArray());
        NativeBattleActionMatrix basis = caller.ReadMatrix();
        NativeBattleActionMatrix rotation = NativeBattleGfMatrices.Euler701310(node.Vector16);
        int x = node.Vector8.X;
        int y = node.Vector8.Y;
        int z = node.Vector8.Z;
        if ((node.Header & 0x200) == 0)
        {
            frame = memory.LoadMatrix(frame, caller, true, false);
            NativeBattleGeometryRegisterStep registers = NativeBattleGeometry.Transform(NativeBattleGeometry.LoadVector(memory.Registers(frame), 0, node.Vector8, null), false);
            frame = memory.Publish(frame, registers);
            x = registers.Colors.Mac[0]!.Value;
            y = registers.Colors.Mac[1]!.Value;
            z = registers.Colors.Mac[2]!.Value;
            if ((node.Header & 0x8000) == 0)
            {
                rotation = NativeBattleGfMatrices.Multiply56C090(basis, rotation);
            }
        }
        rotation = rotation with { X = unchecked(x + basis.X), Y = unchecked(y + basis.Y), Z = unchecked(z + basis.Z) };
        return (frame, rotation);
    }

    private (TFrame Frame, NativeBattleActionMatrix Matrix) TransformView(TFrame frame, NativeBattleEffectArena caller16, NativeBattleGfAnimationNode node, NativeBattlePackedMatrix32 view)
    {
        NativeBattleActionMatrix camera = view.ReadMatrix();
        NativeBattleActionMatrix rotation = ResolveViewRotation(node, useAlternateEuler);
        NativeBattleEffectArena point;
        if ((node.Header & 0x200) != 0)
        {
            point = caller16;
        }
        else
        {
            point = NativeBattleEffectArena.Clear().MarkUnknown(0, 8);
            for (int axis = 0; axis < 3; axis++)
            {
                int component = axis == 0 ? node.Vector8.X : axis == 1 ? node.Vector8.Y : node.Vector8.Z;
                point = PutWord(point, axis * 2, ReadWord(caller16, axis * 2) + component);
            }
            rotation = NativeBattleGfMatrices.Multiply56C090(camera, rotation);
        }
        frame = memory.LoadMatrix(frame, view, true, false);
        (byte[] wBytes, bool[] wKnown) = point.ReadSnapshot(6, 2);
        short? w = wKnown.All(value => value) ? BinaryPrimitives.ReadInt16LittleEndian(wBytes) : null;
        NativeBattleGeometryRegisterStep transformed = NativeBattleGeometry.Transform(NativeBattleGeometry.LoadVector(memory.Registers(frame), 0, NativeBattleEffectFrameMemory.Vector(point), w), false);
        frame = memory.Publish(frame, transformed);
        bool addNode = (node.Header & 0x200) != 0;
        rotation = rotation with
        {
            X = unchecked(transformed.Colors.Mac[0]!.Value + camera.X + (addNode ? node.Vector8.X : 0)),
            Y = unchecked(transformed.Colors.Mac[1]!.Value + camera.Y + (addNode ? node.Vector8.Y : 0)),
            Z = unchecked(transformed.Colors.Mac[2]!.Value + camera.Z + (addNode ? node.Vector8.Z : 0))
        };
        return (frame, rotation);
    }

    private static NativeBattleActionMatrix ResolveViewRotation(NativeBattleGfAnimationNode node, bool useAlternateEuler)
    {
        if (useAlternateEuler && (node.Header & 0x10000) != 0)
        {
            return NativeBattleEuler7014B0.Rotation(node.Vector16);
        }
        return (node.Header & 0x40000) != 0 ? NativeBattleGfMatrices.Euler7015B0(node.Vector16) : NativeBattleGfMatrices.Euler701310(node.Vector16);
    }

    private static uint ReadDword(NativeBattleEffectArena arena, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(arena.Read(offset, 4));
    private static short ReadWord(NativeBattleEffectArena arena, int offset) => BinaryPrimitives.ReadInt16LittleEndian(arena.Read(offset, 2));
    private static NativeBattleEffectArena PutDword(NativeBattleEffectArena arena, int offset, uint value) => arena.Write(offset, BitConverter.GetBytes(value));
    private static NativeBattleEffectArena PutWord(NativeBattleEffectArena arena, int offset, int value) => arena.Write(offset, BitConverter.GetBytes(unchecked((short)value)));
}
