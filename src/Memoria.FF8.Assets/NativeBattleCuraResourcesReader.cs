using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleCuraResourcesReader
{
    public static NativeBattleCuraResources Read(byte[] executable, ushort effect = 25)
    {
        return Read(new NativeExecutableMemory(executable), effect);
    }

    public static NativeBattleCuraResources Read(IGameNativeMemorySource memory, ushort effect = 25)
    {
        NativeBattleCuraFamilyProfile profile = NativeBattleCuraFamilyProfile.ForEffect(effect);
        uint animationAddress = profile.AnimationAddress;
        ImmutableArray<byte> header = NativeBattleEffectStaticResourcesReader.Read(memory, animationAddress, 8);
        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan().Slice(6));
        if (length != profile.Resource(0x161194C) - animationAddress || BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan()) != 2)
        {
            throw new InvalidDataException("Native889D60 animation does not end at its original first scene resource.");
        }
        NativeBattleEffectHeapAllocation animation = new($"FF8_EN:{animationAddress:X}", NativeBattleEffectStaticResourcesReader.Read(memory, animationAddress, length));
        ImmutableArray<NativeBattleModuleResource> sprites = new uint[] { 0x161079C, 0x1610948, 0x16109BC, 0x1610A10, 0x1610AD4, 0x1610C00, 0x1610DAC, 0x1610F58 }.Select(address => NativeBattleEffectStaticResourcesReader.ReadSprite(memory, profile.Resource(address))).ToImmutableArray();
        uint sound = BinaryPrimitives.ReadUInt32LittleEndian(NativeBattleEffectStaticResourcesReader.Read(memory, profile.SoundAddress, 4).AsSpan());
        ImmutableArray<NativeBattleCuraSceneResource> scenes = [new(profile.Resource(0x161194C), NativeBattleEffectStaticResourcesReader.Read(memory, profile.Resource(0x161194C), 0x1611C20 - 0x161194C)), new(profile.Resource(0x1611C20), NativeBattleEffectStaticResourcesReader.Read(memory, profile.Resource(0x1611C20), 0x1613684 - 0x1611C20))];
        ImmutableArray<ImmutableArray<short>> schedules = new uint[] { 0x1613684, 0x16136C0, 0x16136FC }.Select(address =>
        {
            ImmutableArray<byte> bytes = NativeBattleEffectStaticResourcesReader.Read(memory, profile.Resource(address), 60);
            return Enumerable.Range(0, 30).Select(index => BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan().Slice(index * 2))).ToImmutableArray();
        }).ToImmutableArray();
        return new(animation, sprites, sound) { Effect = effect, Scenes = scenes, EmissionSchedules = schedules };
    }
}

public sealed partial class GameAssets
{
    private NativeBattleCuraResources? nativeCuraResources;

    public NativeBattleCuraResources ReadNativeCuraResources()
    {
        return nativeCuraResources ??= NativeBattleCuraResourcesReader.Read(ReadNativeMemory());
    }
}
