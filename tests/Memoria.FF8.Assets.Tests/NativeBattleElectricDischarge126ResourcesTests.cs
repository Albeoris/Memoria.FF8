using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleElectricDischarge126ResourcesTests
{
    [Fact]
    public void Selected_Raijin_path_reads_the_original_adjacent_matrix_without_crossing_resource_owners()
    {
        string directory = TestResources.GameDirectory;
        string root = Path.Combine(directory, "DEMASTER_EXP");
        string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs"];
        Assert.SkipUnless(paths.All(path => File.Exists(Path.Combine(root, path))), "Select an installed Remastered game with a loose English battle archive.");
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(root, path)))));
        source.SealLooseData();
        ResourceService resources = new(source, "en");
        using BattleAssets assets = new(directory, resources);
        using GameAssets game = new(directory, resources: resources);
        BattleEnemyPlacement raijin = Assert.Single(assets.LoadEncounter(83).Enemies, enemy => enemy.Slot == 1);
        Assert.Equal(120, raijin.ModelId);
        NativeBattleElectricDischarge126Resources effect = game.ReadNativeElectricDischarge126Resources();
        uint directoryAddress = NativeBattleElectricDischarge126Profile.BonePathsAddress;
        uint firstPath = directoryAddress + 2u * (uint)effect.ReadPathWord(directoryAddress + 2);
        short selector = effect.ReadPathWord(firstPath);
        Assert.Equal(31, selector);
        Assert.Equal(719, effect.ReadPathWord(firstPath + 2));

        NativeBattleModelDatSource dat = assets.ReadNativeModelDatSource(136, false, 0);
        int skeleton = dat.Section(0);
        int geometry = dat.Section(1);
        byte bones = dat.Bytes[skeleton];
        Assert.Equal(29, bones);
        int relativeMatrix = skeleton + 32 + 48 * selector - geometry;
        Assert.Equal(112, relativeMatrix);
        NativeBattleModelCpuResources cpu = NativeBattleModelCpuResources.FromColdProcess(NativeFieldRuntimeProfile.RemasteredEnImageHash) with { EnemyCursor = 0, ScratchMaximum = 0 };
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown();
        (cpu, staging) = NativeBattleModelEnemyHeap.Load(cpu, staging, dat, 0, null, false);

        NativeBattlePackedMatrix32 packed = BattlePresentationProcess.ReadNativeElectricDischargeAdjacentMatrix(cpu, staging, cpu.Rows[0], selector, bones);
        Assert.Equal(dat.Bytes.AsSpan(geometry + relativeMatrix, 32).ToArray(), packed.Bytes.ToArray());
        Assert.All(packed.Known, known => Assert.True(known));

        (cpu, staging) = NativeBattleModelEnemyHeap.Load(cpu, staging, dat, 1, 0, false);
        Assert.Throws<InvalidDataException>(() => BattlePresentationProcess.ReadNativeElectricDischargeAdjacentMatrix(cpu, staging, cpu.Rows[1], selector, bones));
        Assert.Throws<InvalidDataException>(() => BattlePresentationProcess.ReadNativeElectricDischargeAdjacentMatrix(cpu, staging, cpu.Rows[0], 128, bones));
    }

    [Fact]
    public void Original_ACT_sprites_nested_paths_and_lookup_tables_are_complete()
    {
        using GameAssets game = Open();
        NativeBattleElectricDischarge126Resources resources = game.ReadNativeElectricDischarge126Resources();
        Assert.Same(resources, game.ReadNativeElectricDischarge126Resources());
        NativeBattleElectricDischarge126ResourcesReader.ValidatePayloads(resources);
        Assert.Equal(0xA10, resources.Act.Data.Length);
        Assert.Equal(new[] { 0x154, 0xDC }, new[] { resources.SpriteA.Bytes.Length, resources.SpriteB.Bytes.Length });
        Assert.Equal(0x90, resources.Camera.Data.Length);
        Assert.Equal(0x61AE8u, resources.Sound);
        Assert.Equal(0xC8DCFAu, resources.ActorColor);
        Assert.Equal(0x1000u, resources.InitialFlashThreshold);
        Assert.Equal(new byte[] { 7, 10, 14, 15, 16, 0 }, resources.ColorIndices.ToArray());
        Assert.Equal(4096, resources.WaveTable.Length);
        Assert.Equal((short)4096, resources.WaveTable[1024]);
        Assert.Equal(16384, resources.DistanceTable.Length);
        Assert.Equal((short)16, resources.ReadPathWord(NativeBattleElectricDischarge126Profile.BonePathsAddress));
    }

    [Fact]
    public void Resources_and_once_seeded_mutable_threshold_survive_JSON()
    {
        using GameAssets game = Open();
        NativeBattleElectricDischarge126Resources resources = game.ReadNativeElectricDischarge126Resources();
        string json = JsonSerializer.Serialize(resources);
        NativeBattleElectricDischarge126Resources restored = JsonSerializer.Deserialize<NativeBattleElectricDischarge126Resources>(json)!;
        NativeBattleElectricDischarge126ResourcesReader.ValidatePayloads(restored);
        Assert.Equal(json, JsonSerializer.Serialize(restored));
        NativeBattleElectricDischarge126State state = NativeBattleElectricDischarge126State.FromColdProcess().SeedColdSources(restored);
        Assert.Equal(0x1000u, state.ReadFlashThreshold());
        Assert.False(state.ColdSourcesPending);
        state = state with { FlashThreshold = 0x5000 };
        Assert.Equal(state, state.SeedColdSources(restored));
        Assert.Throws<NotSupportedException>(() => NativeBattleElectricDischarge126State.FromUnknown().SeedColdSources(restored));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Malformed_ACT_selected_vertices_and_nested_paths_are_rejected(int selected)
    {
        using GameAssets game = Open();
        NativeBattleElectricDischarge126Resources resources = game.ReadNativeElectricDischarge126Resources();
        NativeBattleElectricDischarge126Resources altered;
        if (selected == 0)
        {
            altered = resources with { Act = resources.Act with { Data = resources.Act.Data.RemoveAt(resources.Act.Data.Length - 1) } };
        }
        else if (selected == 1)
        {
            altered = resources with { ColorIndices = resources.ColorIndices.RemoveAt(5) };
        }
        else if (selected == 2)
        {
            byte[] bytes = resources.Act.Data.ToArray();
            int shape = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8));
            int faces = shape + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(shape));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(faces + 4 * 4 + 4), 102);
            altered = resources with { Act = resources.Act with { Data = bytes.ToImmutableArray() } };
        }
        else
        {
            byte[] bytes = resources.BonePaths.ToArray();
            BinaryPrimitives.WriteInt16LittleEndian(bytes, 15);
            altered = resources with { BonePaths = bytes.ToImmutableArray() };
        }
        Assert.Throws<InvalidDataException>(() => NativeBattleElectricDischarge126ResourcesReader.ValidatePayloads(altered));
    }

    private static GameAssets Open()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select original resources to validate Electric Discharge ingress.");
        return new(directory!);
    }
}
