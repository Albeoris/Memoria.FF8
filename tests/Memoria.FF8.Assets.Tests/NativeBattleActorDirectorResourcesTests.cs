using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleActorDirectorResourcesTests
{
    [Fact]
    public void Effect81_binding_and_original_director_banks_use_selected_memory()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([81])[80];
        NativeBattleActorDirectorResources resources = Assert.IsType<NativeBattleActorDirectorResources>(binding.ActorDirectorResources);
        Assert.Same(game.ReadNativeActorDirectorResources(81), resources);
        NativeBattleActorDirectorProfile profile = NativeBattleActorDirectorProfile.ForEffect(81);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(profile.CameraAddress, profile.CameraLength), resources.Animation.Data.ToArray());
        Assert.Equal(memory.Read(profile.SourceAddress, profile.SourceLength), resources.NodeSource.Data.ToArray());
        Assert.Equal(profile.Sound, resources.Sound);
        Assert.Equal(new uint[] { 0xC0C0C0, 0x808080, 0x404040, 0xFF000000 }, resources.Overlay!.Commands);
        Assert.Equal(memory.Read(profile.VibrationAddress!.Value, 0x110), resources.Vibration!.Bytes.ToArray());
        NativeBattleCuragaResources nodes = resources.GenericNodes();
        NativeBattleCuragaExecutableState state = NativeBattleCuragaExecutableState.FromColdProcess(81).Initialize87EA20(nodes.Executable!);
        Assert.Equal(1u, state.InitializationFlag);
    }

    [Theory]
    [InlineData(16, 0x4770, 0x8A0, 8, 4, 4, 0)]
    [InlineData(61, 0x2CC0, 0x870, 6, 5, 1, 0)]
    [InlineData(81, 0x5138, 0x1B8, 7, 1, 6, 4)]
    [InlineData(82, 0x39F4, 0x1F4, 7, 1, 5, 2)]
    public void Original_profile_reads_exact_camera_sound_bank_and_all_bounded_directory_entries(ushort effect, int extent, int cameraLength, int nodes, int sprites, int meshes, int morphs)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed original resources to check actor director banks.");
        using GameAssets game = new(directory!);
        NativeBattleActorDirectorResources resources = game.ReadNativeActorDirectorResources(effect);
        resources.Validate();
        Assert.Same(resources, game.ReadNativeActorDirectorResources(effect));
        NativeBattleActorDirectorProfile profile = NativeBattleActorDirectorProfile.ForEffect(effect);
        Assert.Equal(cameraLength, resources.Animation.Data.Length);
        Assert.Equal(profile.Sound, resources.Sound);
        Assert.Equal(profile.SourceAddress, resources.NodeSource.ResourceAddress);
        Assert.Equal(extent, resources.NodeSource.Data.Length);
        Assert.Equal(0u, Read(0));
        int[] counts = new int[4];
        for (int table = 0; table < 4; table++)
        {
            for (int index = 0; index < 16; index++)
            {
                uint pointer = Read(4 + table * 64 + index * 4);
                if (pointer == 0)
                {
                    continue;
                }
                counts[table]++;
                Assert.InRange(pointer, 0x104u, (uint)extent - 1);
                if (table == 0)
                {
                    Assert.InRange(pointer + 0x158, 0x25Cu, (uint)extent);
                    for (int field = 0xC8; field <= 0x144; field += 4)
                    {
                        Assert.InRange(Read((int)pointer + field) + 80, 80u, (uint)extent);
                    }
                }
            }
        }
        Assert.Equal(new[] { nodes, sprites, meshes, morphs }, counts);
        if (effect is 81 or 82)
        {
            Assert.Equal(profile.OverlayAddress!.Value, resources.Overlay!.Address);
            Assert.Equal(effect == 81 ? new uint[] { 0xC0C0C0, 0x808080, 0x404040, 0xFF000000 } : new uint[] { 0x803C1E, 0x3C1E0F, 0x1E0F08, 0xFF000000 }, resources.Overlay.Commands);
        }
        if (effect == 81)
        {
            NativeVibrationBank vibration = Assert.IsType<NativeVibrationBank>(resources.Vibration);
            Assert.Equal(new[] { 0, 0x100 }, vibration.Offsets);
            Assert.Equal((ushort)12, vibration.ReadWord(0x100));
            Assert.Equal((ushort)0, vibration.ReadWord(0x102));
            Assert.Equal(0xFF, vibration.Bytes[^1]);
        }
        else
        {
            Assert.Null(resources.Vibration);
        }

        uint Read(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(resources.NodeSource.Data.AsSpan().Slice(offset));
    }
}
