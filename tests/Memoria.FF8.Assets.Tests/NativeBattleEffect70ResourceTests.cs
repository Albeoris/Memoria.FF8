using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect70Profile;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffect70ResourceTests
{
    [Fact]
    public void SelectedGrieverDeathChainBindsShockwavePulsarAndTransformation()
    {
        string directory = TestResources.GameDirectory;
        string loose = Path.Combine(directory, "DEMASTER_EXP");
        string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs", "data/lang-en/main.fl", "data/lang-en/main.fi", "data/lang-en/main.fs", "data/magic.fl", "data/magic.fi", "data/magic.fs"];
        Assert.SkipUnless(paths.All(path => File.Exists(Path.Combine(loose, path))), "Installed loose Remastered resources are required.");
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(loose, path)))));
        source.SealLooseData();
        ResourceService selected = new(source, "en");
        using BattleAssets battle = new(directory, selected);
        NativeBattleAiDefinition griever = battle.ReadEnemyAi(122, 91);
        Assert.Equal(new byte[] { 4, 204, 12, 6 }, griever.Scripts[1].AsSpan(201, 4).ToArray());
        Assert.Equal(new byte[] { 4, 204, 12, 6 }, griever.Scripts[3].AsSpan(38, 4).ToArray());
        Assert.Equal(new byte[] { 4, 139, 12, 2 }, griever.Scripts[3].AsSpan(60, 4).ToArray());
        NativeBattleAiAbility pulsarAction = griever.Abilities[griever.LevelBand * 16 + 6];
        NativeBattleAiAbility transitionAction = griever.Abilities[griever.LevelBand * 16 + 2];
        Assert.Equal((8, 14, 362), ((int)pulsarAction.Command, (int)pulsarAction.Sequence, (int)pulsarAction.Id));
        Assert.Equal((8, 15, 351), ((int)transitionAction.Command, (int)transitionAction.Sequence, (int)transitionAction.Id));
        Assert.Equal(70, Assert.Single(battle.NativeActions, item => item.Command == 8 && item.ActionId == 362).MagicId);
        Assert.Equal(79, Assert.Single(battle.NativeActions, item => item.Command == 8 && item.ActionId == 351).MagicId);

        using GameAssets game = new(directory, resources: selected);
        var catalog = game.ReadNativeEffectCatalogForEffects([70, 79]);
        NativeBattleEffect70Resources pulsar = Assert.IsType<NativeBattleEffect70Resources>(Assert.Single(catalog, entry => entry.Effect == 70).Effect70Resources);
        Assert.Same(game.ReadNativeEffect70Resources(), pulsar);
        Assert.Equal(234016, pulsar.MainTim.Data.Length);
        Assert.Equal(33824, pulsar.Files[360].Data.Length);
        Assert.Equal(33824, pulsar.Files[361].Data.Length);

        NativeBattleEffect79Resources transition = Assert.IsType<NativeBattleEffect79Resources>(Assert.Single(catalog, entry => entry.Effect == 79).Effect79Resources);
        Assert.Same(game.ReadNativeEffect79Resources(), transition);
        Assert.Equal(168992, transition.MainTim.Data.Length);
        Assert.Equal(new[] { 5292, 4604, 4544, 6092, 33312, 136136 }, Enumerable.Range(396, 6).Select(id => transition.ReadFile(id).Data.Length).ToArray());
        Assert.Equal((byte)77, NativeBattleMusicLoadSource.Read501A20(transition.ReadFile(401).Data).ReadIdentity().EncodedAkaoId);
    }

    [Fact]
    public void Original_five_ACT_sources_advance_the_complete_selected_node_frame_directories()
    {
        using GameAssets game = Open();
        NativeBattleEffect70Resources resources = game.ReadNativeEffect70Resources();
        resources.Validate();
        int[] nodes = [2, 3, 3, 55, 5];
        int[] frames = [22, 200, 30, 182, 200];
        int[] geometries = [1, 2, 2, 15, 3];
        for (int index = 0; index < 5; index++)
        {
            NativeBattleGfAnimationSource source = resources.Act(ActAddresses[index]);
            int table = checked((int)Dword(source.Data, 4));
            Assert.Equal(nodes[index], checked((int)Dword(source.Data, table)));
            Assert.Equal(frames[index], checked((int)Dword(source.Data, table + 4)));
            int physical = index >= 3 ? MainWorkspaceLength : SecondaryWorkspaceLength;
            NativeBattleGfAnimationWorkspace workspace = new(Enumerable.Repeat((byte)0xA5, physical).ToImmutableArray());
            workspace = workspace.Initialize7016B0(source, WorkspaceClearLengths[index]);
            Assert.All(NativeBattleStorageSnapshots.Capture(workspace).Data.AsSpan().Slice(WorkspaceClearLengths[index]).ToArray(), value => Assert.Equal((byte)0xA5, value));
            int callbacks = 0;
            for (int frame = 0; frame < frames[index]; frame++)
            {
                NativeBattleGfAnimationAdvance next = workspace.Advance701970(source, 0, (current, node) =>
                {
                    Assert.InRange(node.GeometryIndex, (ushort)0, checked((ushort)(geometries[index] - 1)));
                    uint address = checked(source.Address + Dword(source.Data, 8 + node.GeometryIndex * 4));
                    Assert.Equal(address, resources.ReadGeometry(address).Address);
                    callbacks++;
                    return current;
                });
                Assert.Equal(frames[index] - frame - 1, next.Remaining);
                workspace = next.Workspace;
            }
            Assert.True(callbacks > 0);
            Assert.Equal(physical, NativeBattleStorageSnapshots.Capture(workspace).Data.Length);
            Assert.All(NativeBattleStorageSnapshots.Capture(workspace).Data.AsSpan().Slice(WorkspaceClearLengths[index]).ToArray(), value => Assert.Equal((byte)0xA5, value));
        }
    }

    [Fact]
    public void Selected_TIMs_sprites_dispatch_and_morph_fronts_keep_their_original_layouts()
    {
        using GameAssets game = Open();
        NativeBattleEffect70Resources resources = game.ReadNativeEffect70Resources();
        Assert.Equal(234016, resources.MainTim.Data.Length);
        Assert.Equal(9u, Dword(resources.MainTim.Data, 4));
        Assert.Equal(new[] { 33824, 33824 }, new[] { resources.ReadFile(360).Data.Length, resources.ReadFile(361).Data.Length });
        Assert.Equal(8u, Dword(resources.ReadFile(360).Data, 4));
        Assert.Equal("0000000000000000", Encoding.ASCII.GetString(resources.DefaultDispatch.AsSpan()));
        Assert.Equal("000000100111000", Encoding.ASCII.GetString(resources.MainDispatch.AsSpan()));
        Assert.Equal(new[] { 428, 532 }, PuffAddresses.Select(address => resources.Puff(address).Bytes.Length).ToArray());
        Assert.Equal(12u, Dword(resources.ParticleMesh.Bytes, 4));
        int maximumMorph = 0;
        int maximumStatic = 0;
        foreach (NativeBattleGfAnimationSource source in resources.Acts)
        {
            for (int index = 0; index < Dword(source.Data, 0); index++)
            {
                NativeBattleStaticMeshResource mesh = resources.ReadGeometry(source.Address + Dword(source.Data, 8 + index * 4));
                int vertices = checked((int)Dword(mesh.Bytes, 4));
                maximumStatic = Math.Max(maximumStatic, vertices);
                if (Dword(mesh.Bytes, 8) > 1)
                {
                    maximumMorph = Math.Max(maximumMorph, vertices * 8);
                }
            }
        }
        Assert.Equal(114, maximumStatic);
        Assert.Equal(MorphLength, maximumMorph);
        NativeBattleGfAnimationSource main = resources.Act(MainActAddress);
        NativeBattleStaticMeshResource flat = resources.ReadGeometry(MainActAddress + Dword(main.Data, 8 + 11 * 4));
        int polygon = checked((int)Dword(flat.Bytes, 0));
        Assert.Equal(16u, Dword(flat.Bytes, polygon + 4));
        Assert.Equal((byte)0x2A, flat.Bytes[polygon + 8 + 3]);
    }

    [Fact]
    public void Resource_JSON_preserves_addressed_fronts_and_rejects_unselected_or_changed_inputs()
    {
        using GameAssets game = Open();
        NativeBattleEffect70Resources resources = game.ReadNativeEffect70Resources();
        string json = NativeBattleSnapshotJson.Serialize(resources);
        NativeBattleEffect70Resources restored = NativeBattleSnapshotJson.Deserialize<NativeBattleEffect70Resources>(json)!;
        restored.Validate();
        Assert.Equal(json, NativeBattleSnapshotJson.Serialize(restored));
        Assert.Throws<NotSupportedException>(() => resources.Act(MainActAddress + 1));
        Assert.Throws<NotSupportedException>(() => resources.Puff(PuffAddresses[0] + 1));
        Assert.Throws<NotSupportedException>(() => resources.ReadFile(362));
        Assert.Throws<NotSupportedException>(() => resources.ReadStatic(ArenaAddress + MorphOffset, MorphLength));
        Assert.Throws<InvalidDataException>(() => (resources with { MainDispatch = resources.MainDispatch.SetItem(6, (byte)'0') }).Validate());
        Assert.Throws<InvalidDataException>(() => (resources with { Files = resources.Files.Remove(361) }).Validate());
        Assert.Throws<InvalidDataException>(() => (resources with { Acts = resources.Acts.SetItem(3, resources.Acts[3] with { Data = resources.Acts[3].Data.RemoveAt(0) }) }).Validate());
    }

    private static uint Dword(ImmutableArray<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan().Slice(offset, 4));
    [Fact]
    public void Selected_catalog_retains_exact_resources_and_initializer_publication()
    {
        using GameAssets game = Open();
        NativeBattleEffect70Resources resources = game.ReadNativeEffect70Resources();
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([70])[69];
        Assert.Equal(Entry, binding.Entry);
        Assert.Equal(Initializer, binding.Initializer);
        Assert.False(binding.InitializerIsRet);
        Assert.Equal(new NativeBattleEffectInitializerResource("mag069-259.tim", InitializerGlobal), binding.InitializerResource);
        Assert.Same(resources, binding.Effect70Resources);
        Assert.Equal(resources.MainTim.Data, binding.InitializerAsset!.Data);
    }

    private static GameAssets Open()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed original Effect70 resources.");
        return new(directory!);
    }
}
