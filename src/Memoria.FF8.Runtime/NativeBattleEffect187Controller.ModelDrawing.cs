using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using static Memoria.FF8.Runtime.NativeBattleEffect187Profile;

namespace Memoria.FF8.Runtime;

internal readonly record struct NativeBattleEffect187ModelObject(ImmutableArray<ushort> Counts, int First, int End);
internal sealed record NativeBattleEffect187ModelGeometry(ImmutableArray<NativeBattleRawMesh> Meshes, ImmutableArray<NativeBattleEffect187ModelObject> Objects);

public static partial class NativeBattleEffect187Controller
{
    internal static NativeBattleEffect187ModelGeometry DecodeOwnedModelGeometry(NativeBattleRawGeometryRead read, int boneCount)
    {
        ImmutableArray<NativeBattleEffect187ModelObject>.Builder objects = ImmutableArray.CreateBuilder<NativeBattleEffect187ModelObject>();
        ImmutableArray<NativeBattleRawMesh> meshes = NativeBattleRawGeometryReader.Read(read, boneCount, (_, counts, first, end) => objects.Add(new(counts, first, end)));
        return new(meshes, objects.ToImmutable());
    }

    public static NativeBattleEffect187Frame DrawOwnedModel64A2A0(NativeBattleEffect187Frame frame, NativeBattleEffect187Resources resources, NativeBattleEffect187Inputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        NativeBattleCactuarRawModelState model = RequireModel(frame);
        NativeBattleDecodedPose pose = model.DecodedPose ?? throw new NotSupportedException("Effect187 model drawing requires its current decoded pose.");
        NativeBattleEffectOwnedModelResource resource = resources.OwnedModel;
        uint working = model.WorkingBase ?? throw new NotSupportedException("Effect187 model drawing requires its current working source.");
        uint skeleton = checked(working + (uint)resource.Section(0));
        uint geometryAddress = checked(working + (uint)resource.Section(1));
        NativeBattleActionMatrix local = ReadPacked(frame, NativeBattleEffect187Model.Address + 0x40).ReadMatrix();
        NativeBattleActionMatrix modelView = NativeBattleGfMatrices.Compose56C2F0(ReadPacked(frame, ViewMatrix).ReadMatrix(), local);
        (frame, uint temporary) = Allocate(frame, 76);
        NativeBattleEffectArena context = Context(frame, temporary, 76);
        context = CopyBytes(PackedArena(NativeBattlePackedMatrix32.FromMatrix(modelView, null)), 0, context, 0, 32);
        ImmutableArray<NativeBattleActionMatrix> bones = NativeBattlePoseMatrices.ComposeCurrentPose(resource.PoseSource, pose, modelView);
        for (int bone = 0; bone < bones.Length; bone++)
        {
            frame = WriteBytes(frame, checked(skeleton + 32u + (uint)(bone * 48)), PackedArena(NativeBattlePackedMatrix32.FromMatrix(bones[bone], null)), 32);
        }
        uint scratchAddress = frame.State.ReadDword(0xE41E98);
        uint color = frame.State.ReadDword(NativeBattleEffect187Model.Address + 0x28);
        uint mask = frame.State.ReadDword(NativeBattleEffect187Model.Address + 0x7C);
        context = context.Write(0x24, BitConverter.GetBytes(scratchAddress)).Write(0x34, new byte[4]).Write(0x38, BitConverter.GetBytes((ushort)320)).Write(0x3A, BitConverter.GetBytes((ushort)216)).Write(0x3C, BitConverter.GetBytes(color)).Write(0x40, BitConverter.GetBytes(mask)).Write(0x44, new byte[2]).Write(0x48, new byte[4]);
        context = CopyBytes(NativeBattleTemporaryMemory.ReadView(RequireStaging(frame), 0x1D969A8, 4), 0, context, 0x30, 4);
        NativeBattlePrimitiveProcess process = frame.Memory.PrimitiveProcess ?? throw new NotSupportedException("Effect187 model requires its actual renderer process.");
        var gate = process.Enter5099D0(inputs.PrimitiveCapabilities?.HardwareEnabled ?? throw new NotSupportedException("Effect187 model requires its actual hardware capability."));
        process = gate.Process;
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        int allocated = 0;
        if (gate.Draw)
        {
            process = process.PublishModelColor(color);
            int geometryLength = resource.Section(2) - resource.Section(1);
            NativeBattleEffectArena geometry;
            int geometryOffset;
            if (IsSingleCommonRange(frame, geometryAddress, geometryLength))
            {
                geometry = frame.Memory.Arena ?? throw new NotSupportedException("Effect187 requires its current COMMON owner.");
                geometryOffset = checked((int)(geometryAddress - CommonAddress));
            }
            else
            {
                geometry = ReadBytes(frame, geometryAddress, geometryLength);
                geometryOffset = 0;
            }
            NativeBattleEffect187ModelGeometry decoded = inputs.ModelGeometry?.Read(geometryAddress, resource.PoseSource.BoneCount, ReadGeometry) ?? DecodeOwnedModelGeometry(ReadGeometry, resource.PoseSource.BoneCount);
            uint firstPacket = RequireStaging(frame).ReadUInt32(0x1D8E054);
            for (int objectIndex = 0; objectIndex < decoded.Meshes.Length; objectIndex++)
            {
                if ((mask & (1u << (objectIndex & 31))) == 0)
                {
                    continue;
                }
                NativeBattleRawMesh mesh = decoded.Meshes[objectIndex];
                foreach (NativeBattleRawVertexGroup group in mesh.PackedVertexGroups ?? throw new NotSupportedException("Effect187 model requires its actual packed vertex groups."))
                {
                    frame = LoadMatrix(frame, ReadPacked(frame, checked(skeleton + 32u + (uint)(group.Bone * 48))));
                }
                NativeBattleEffect187ModelObject layout = decoded.Objects[objectIndex];
                context = context.Write(0x20, BitConverter.GetBytes(checked(geometryAddress + (uint)layout.First)));
                for (int group = 0; group < 4; group++)
                {
                    context = context.Write(0x28 + group * 2, BitConverter.GetBytes(layout.Counts[group]));
                }
                int length = checked(mesh.Vertices.Length * 8);
                (byte[] previous, _) = IsSingleCommonRange(frame, scratchAddress, length)
                    ? (frame.Memory.Arena ?? throw new NotSupportedException("Effect187 requires its current COMMON owner.")).ReadSnapshot(checked((int)(scratchAddress - CommonAddress)), length)
                    : ReadBytes(frame, scratchAddress, length).ReadSnapshot(0, length);
                NativeBattleRawModelBodyDraw drawn = NativeBattleRawModelBodyDrawing.Draw5099D0(mesh, bones, inputs.ReadProjection(frame), color, 1, ImmutableCollectionsMarshal.AsImmutableArray(previous), inputs.Colors, 4, pilotIdentity: pilotIdentity is { } identity ? identity with { Primitive = unchecked(identity.Primitive * 397 + objectIndex), ResourceGeneration = geometryAddress } : null);
                if (drawn.ProjectedBytesWritten != 0)
                {
                    frame = WriteBytes(frame, scratchAddress, NativeBattleEffectArena.Clear().Write(0, drawn.ProjectedScratch.AsSpan().Slice(0, drawn.ProjectedBytesWritten)), drawn.ProjectedBytesWritten);
                }
                attempts.AddRange(drawn.Packets.Attempts.Select(attempt => attempt with { ByteOffsetRelative = checked(attempt.ByteOffsetRelative + allocated) }));
                allocated = checked(allocated + drawn.Packets.AllocationBytes);
                process = process.Publish50FDF0(checked(firstPacket + (uint)allocated), checked(geometryAddress + (uint)layout.End));
            }

            void ReadGeometry(int offset, Span<byte> destination)
            {
                if (offset < 0 || offset > geometryLength - destination.Length)
                {
                    throw new InvalidDataException("Effect187 model drawing leaves its actual geometry owner.");
                }
                geometry.ReadInto(checked(geometryOffset + offset), destination);
            }
        }
        frame = frame with { Memory = frame.Memory with { PrimitiveProcess = process } };
        frame = PublishContext(frame, temporary, context, 76);
        frame = inputs.Execute(frame, new NativeBattleEffect187DeliverBatch(new(attempts.ToImmutable(), allocated), 0x1D8E054));
        frame = PublishModelPose(frame, resources);
        return Release(frame, 76);
    }

    private static bool IsSingleCommonRange(NativeBattleEffect187Frame frame, uint address, int length) =>
        RegionLength(frame, address, length, out int pool, out int stateKind) == length && pool == -1 && stateKind == 1;
}
