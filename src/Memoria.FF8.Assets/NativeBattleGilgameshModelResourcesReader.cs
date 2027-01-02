using System.Buffers.Binary;
using System.Collections.Immutable;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleGilgameshModelResourcesReader
{
    public static NativeBattleGilgameshModelResources Read(byte[] executable, NativeBattleGilgameshResources files, NativeBattleEffectHeapAllocation initializerTim) => Read(new NativeExecutableMemory(executable), files, initializerTim);

    public static NativeBattleGilgameshModelResources Read(IGameNativeMemorySource memory, NativeBattleGilgameshResources files, NativeBattleEffectHeapAllocation initializerTim)
    {
        files.Validate();
        ImmutableArray<NativeBattleEffectOwnedModelResource>.Builder staticModels = ImmutableArray.CreateBuilder<NativeBattleEffectOwnedModelResource>(4);
        uint[] addresses = [0xE808D0, 0xE81934, 0xE82808, 0xE839F4];
        int[] lengths = [0x1064, 0xED4, 0x11EC, 0x11EC];
        for (int index = 0; index < addresses.Length; index++)
        {
            uint selected = BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(checked(0xCD0418u + (uint)index * 4), 4));
            if (selected != addresses[index])
            {
                throw new InvalidDataException("Native Excalipoor model pointer table contradicts its selected variant three sources.");
            }
            staticModels.Add(ReadModel(selected, memory.Read(selected, lengths[index]).ToImmutableArray()));
        }
        ImmutableArray<byte> stream749 = files.Files.Single(file => file.FileId == 749).Bytes;
        NativeBattleGilgameshWorkspaceLayout workspace = files.Workspace;
        int[] offsets = [0, 6044, 12284, 18524, 24764];
        ImmutableArray<NativeBattleEffectOwnedModelResource>.Builder submodels = ImmutableArray.CreateBuilder<NativeBattleEffectOwnedModelResource>(offsets.Length);
        for (int index = 0; index < offsets.Length; index++)
        {
            uint address = checked(workspace.Stream749Address + (uint)offsets[index]);
            if (index == 0 && workspace.Remastered)
            {
                // This body's updated geometry follows the four other models in the enclosing file.
                int geometryOffset = BinaryPrimitives.ReadInt32LittleEndian(stream749.AsSpan()[8..]);
                int animationOffset = BinaryPrimitives.ReadInt32LittleEndian(stream749.AsSpan()[12..]);
                int animationEnd = BinaryPrimitives.ReadInt32LittleEndian(stream749.AsSpan()[16..]);
                submodels.Add(ReadModel(address, stream749, 0x18, 0xB8, geometryOffset, stream749.Length, animationOffset, animationEnd));
            }
            else
            {
                submodels.Add(ReadModel(address, stream749.Slice(offsets[index], index == 0 ? 6044 : 6240)));
            }
        }
        NativeBattleGilgameshModelResources result = new(initializerTim, ReadModel(0x20DFAB8, files.Files.Single(file => file.FileId == 746).Bytes), ReadModel(workspace.Stream751Address, files.Files.Single(file => file.FileId == 751).Bytes), submodels.MoveToImmutable(), staticModels.MoveToImmutable());
        result.Validate();
        return result;
    }

    private static NativeBattleEffectOwnedModelResource ReadModel(uint address, ImmutableArray<byte> bytes)
    {
        int skeleton = NativeBattleDatDirectory.Section(bytes.AsSpan(), 0);
        int geometryOffset = NativeBattleDatDirectory.Section(bytes.AsSpan(), 1);
        int animations = NativeBattleDatDirectory.Section(bytes.AsSpan(), 2);
        int end = NativeBattleDatDirectory.Section(bytes.AsSpan(), 3);
        return ReadModel(address, bytes, skeleton, geometryOffset, geometryOffset, animations, animations, end);
    }

    private static NativeBattleEffectOwnedModelResource ReadModel(uint address, ImmutableArray<byte> bytes, int skeletonOffset, int skeletonEnd, int geometryOffset, int geometryEnd, int animationOffset, int animationEnd)
    {
        NativeBattlePoseSource pose = new(bytes.Slice(skeletonOffset, skeletonEnd - skeletonOffset), bytes.Slice(animationOffset, animationEnd - animationOffset));
        pose.Validate();
        ImmutableArray<NativeBattleRawMesh> geometry = NativeBattleRawGeometryReader.Read(bytes.Slice(geometryOffset, geometryEnd - geometryOffset).ToArray(), pose.BoneCount);
        foreach (NativeBattleRawMesh mesh in geometry)
        {
            mesh.Validate();
        }
        return new(address, bytes, pose, geometry);
    }
}

public sealed partial class GameAssets
{
    private NativeBattleGilgameshModelResources? nativeGilgameshModelResources;

    public NativeBattleGilgameshModelResources ReadNativeGilgameshModelResources()
    {
        if (nativeGilgameshModelResources is null)
        {
            using IFlArchive magic = OpenArchive("magic");
            NativeBattleEffectHeapAllocation initializer = new("mag326-329.tim", Read(magic, "mag326-329.tim").ToImmutableArray());
            nativeGilgameshModelResources = NativeBattleGilgameshModelResourcesReader.Read(ReadNativeMemory(), ReadNativeGilgameshResources(), initializer);
        }
        return nativeGilgameshModelResources;
    }
}
