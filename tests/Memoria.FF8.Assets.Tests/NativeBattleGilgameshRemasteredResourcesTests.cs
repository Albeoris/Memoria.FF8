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
        Assert.Equal(0x213FAB8u, selected.Models.StreamModel751.Address);
        int[] offsets = [0, 0x179C, 0x2FFC, 0x485C, 0x60BC];
        for (int index = 0; index < offsets.Length; index++)
        {
            Assert.Equal(0x215FAB8u + (uint)offsets[index], selected.Models.Stream749Models[index].Address);
        }
        Assert.Equal(effect == 327, selected.Zantetsuken is not null);
        Assert.Equal(effect == 328, selected.Masamune is not null);
        CheckStreamedModels(selected, first, second);
    }

    private static void CheckStreamedModels(NativeBattleGilgameshEffectResources selected, NativeBattleArchiveFile first, NativeBattleArchiveFile second)
    {
        NativeBattleGilgameshWorkspaceLayout workspace = selected.Files.Workspace;
        NativeBattleEffectArena arena = NativeBattleEffectArena.Clear();
        NativeBattleGilgameshModelMemory models = NativeBattleGilgameshModelMemory.FromColdProcess();
        NativeBattleActionMatrix view = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 30000, 4096);
        NativeBattleCameraProjection projection = new(null, 288, 160, 108);
        NativeBattleGilgameshModelAStep opening = NativeBattleGilgameshModelA.Step595EE0(models, arena, Task(0x595EE0), selected.Models.StreamModel746, view, projection, null, 0, workspace);
        NativeBattleGilgameshModelAStep labels = NativeBattleGilgameshModelA.Step595EE0(opening.ModelMemory, opening.Arena, Task(0x595EE0, 25), selected.Models.StreamModel746, view, projection, null, 0, workspace);
        Assert.Equal(0x80000 + 1966, labels.LabelEndOffset);
        Assert.Equal(0x40004000u, BinaryPrimitives.ReadUInt32LittleEndian(labels.Arena.Read(0x807FC, 4)));
        models = labels.ModelMemory;
        arena = labels.Arena;

        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
        NativeBattleGilgameshDirectorInputs inputs = new(0, () => { }, () => 0, Execute) { Effect = selected.Files.Effect, Workspace = workspace };
        foreach (ushort counter in new ushort[] { 122, 136, 181, 223, 237, 238, 273 })
        {
            NativeBattleGilgameshDirector.Advance592300(Task(0x592300, counter), inputs);
            if (counter is 136 or 237 or 273)
            {
                NativeBattleEffectTextureDrain drain = textures.Drain505D20(arena);
                Assert.Equal(2, drain.Uploads.Length);
                textures = drain.State;
            }
            if (counter is 181 or 223)
            {
                uint callback = counter == 181 ? 0x596710u : 0x596970u;
                NativeBattleGilgameshModelBankStep bank = NativeBattleGilgameshModelBanks.Step(models, arena, Task(callback), selected.Models, view, projection, NativeBattleGteColorInterpolation.CodeConstants45F270, 0);
                models = bank.ModelMemory;
                arena = bank.Arena;
            }
            if (counter >= 223)
            {
                Assert.Equal(second.Bytes.ToArray(), arena.Read(0x60000, second.Bytes.Length));
            }
        }
        Assert.Equal(first.Bytes.ToArray(), arena.Read(0x80000, first.Bytes.Length));
        Assert.Equal(0x215FAB8u + 0x791C, BinaryPrimitives.ReadUInt32LittleEndian(models.Read(0x2200F00).State.Control.AsSpan()[0x10..]));
        Assert.Equal(0x213FAB8u + 0x14B08, BinaryPrimitives.ReadUInt32LittleEndian(models.Read(0x2200FC0).State.Control.AsSpan()[0x14..]));

        void Execute(NativeBattleGilgameshDirectorOperation operation)
        {
            if (operation.Service == NativeBattleGilgameshDirectorService.File)
            {
                NativeBattleArchiveFile file = selected.Files.Files.Single(file => file.FileId == operation.First);
                arena = arena.Write(operation.Second, file.Bytes.AsSpan());
            }
            else if (operation.Service == NativeBattleGilgameshDirectorService.Upload)
            {
                (textures, _) = textures.EnqueueArenaTim505E30(arena, operation.First);
            }
        }
    }

    private static NativeBattleModulePoolTask Task(uint callback, ushort counter = 0) => new NativeBattleModulePoolTask(1, 0, null, callback, [.. new byte[24]]).WriteWord(12, counter);
}
