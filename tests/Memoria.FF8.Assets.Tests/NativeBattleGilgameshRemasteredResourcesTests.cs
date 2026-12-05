using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleGilgameshRemasteredResourcesTests
{
    [Theory]
    [InlineData(327)]
    [InlineData(328)]
    [InlineData(329)]
    [InlineData(330)]
    public void Every_sword_uses_the_mounted_image_and_its_original_resources(ushort effect)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(directory) && File.Exists(Path.Combine(directory!, "main.zzz")), "Select installed Remastered resources with MEMORIA_FF8_REMASTERED_GAME_DIR.");
        using GameAssets game = new(directory!);
        IGameNativeMemorySource memory = game.ReadNativeMemory();
        NativeBattleGilgameshEffectResources selected = game.ReadNativeGilgameshEffectResources(effect);
        NativeBattleGilgameshProfile profile = NativeBattleGilgameshProfile.ForEffect(effect);

        Assert.Same(selected, game.ReadNativeGilgameshEffectResources(effect));
        Assert.Equal(effect, selected.Files.Effect);
        Assert.Equal(effect, selected.Director.Effect);
        Assert.Equal(NativeFieldRuntimeProfile.RemasteredEnImageHash, selected.Files.SourceHash);
        Assert.Equal(NativeFieldRuntimeProfile.RemasteredEnImageHash, selected.Director.Vibration.SourceHash);
        Assert.Equal(memory.Read(profile.CameraAddress, profile.CameraLength), selected.Director.CameraProgram.Data.ToArray());
        Assert.Equal(memory.Read(profile.VibrationAddress, profile.VibrationLength), selected.Director.Vibration.Bytes.ToArray());
        Assert.Equal(BinaryPrimitives.ReadInt32LittleEndian(memory.Read(profile.InitialStreamAddress, sizeof(int))), selected.InitialStreamNumber);
        Assert.Equal(NativeBattleGilgameshResources.FileIdsForEffect(effect).AsEnumerable(), selected.Files.Files.Select(file => file.FileId));
        NativeBattleArchiveFile first = selected.Files.Files.Single(file => file.FileId == 749);
        NativeBattleArchiveFile second = selected.Files.Files.Single(file => file.FileId == 751);
        Assert.Equal(0xAD64, first.Bytes.Length);
        Assert.Equal(0x1620C, second.Bytes.Length);
        Assert.Equal(first.Bytes, selected.Models.Stream749Models[0].Bytes);
        Assert.Single(selected.Models.Stream749Models[0].Geometry);
        Assert.Equal(second.Bytes, selected.Models.StreamModel751.Bytes);
        Assert.Equal(effect == 327, selected.Zantetsuken is not null);
        Assert.Equal(effect == 328, selected.Masamune is not null);
    }
}
