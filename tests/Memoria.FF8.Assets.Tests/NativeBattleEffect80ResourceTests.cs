using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect80Profile;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffect80ResourceTests
{
    [Fact]
    public void Selected_transformation_binds_original_action_and_draws_the_mounted_recipient()
    {
        string directory = TestResources.GameDirectory;
        string loose = Path.Combine(directory, "DEMASTER_EXP");
        string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs", "data/lang-en/main.fl", "data/lang-en/main.fi", "data/lang-en/main.fs", "data/magic.fl", "data/magic.fi", "data/magic.fs"];
        Assert.SkipUnless(paths.All(path => File.Exists(Path.Combine(loose, path))), "Select an installed Remastered profile with loose battle, main and magic archives.");
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(loose, path)))));
        source.SealLooseData();
        ResourceService selected = new(source, "en");
        using BattleAssets battle = new(directory, selected);
        BattleEncounter formation = battle.LoadEncounter(511);
        Assert.Equal(142, formation.StageId);
        Assert.Contains(formation.Slots, slot => slot.Slot == 1 && slot.ModelId == 123);
        Assert.Contains(formation.Slots, slot => slot.Slot == 3 && slot.ModelId == 124);
        NativeBattleAiDefinition companion = battle.ReadEnemyAi(123, 1);
        Assert.Equal(new byte[] { 0x30, 0x04, 0xC8, 0x0C, 0x02, 0x04, 0x8C, 0x0C, 0x01, 0x1D, 0xC8 }, companion.Scripts[0].Take(11).ToArray());
        Assert.Contains(companion.Abilities, ability => ability.Command == 8 && ability.Id == 352 && ability.Sequence == 13);
        Assert.Equal(80, Assert.Single(battle.NativeActions, item => item.Command == 8 && item.ActionId == 352).MagicId);

        using GameAssets game = new(directory, resources: selected);
        NativeBattleEffectBinding binding = Assert.Single(game.ReadNativeEffectCatalogForEffects([80]), entry => entry.Effect == 80);
        NativeBattleEffect80Resources effect = Assert.IsType<NativeBattleEffect80Resources>(binding.Effect80Resources);
        Assert.Equal((Entry, Initializer), (binding.Entry, binding.Initializer));
        Assert.Equal(TextureLength, effect.MainTim.Data.Length);
        Assert.Equal(effect.MainTim.Data, binding.InitializerAsset!.Data);
        Assert.Equal(CameraLength, effect.Camera.Data.Length);
        Assert.Equal(TrailLength, effect.ReadOriginalInitializedSource(TrailAddress).Length);
        Assert.Equal(2, effect.Acts.Length);

        NativeBattleGraphicsResource model = battle.ReadEnemyNativeGraphicsResource(124);
        NativeBattleRawMesh mesh = model.Geometry!.Value[0];
        Assert.SkipUnless(mesh.Vertices.Length * 16 > RowsLength, "Select a loose battle archive with the high-poly recipient body.");
        ImmutableArray<byte> dat = Assert.Single(model.ModelLoadSources!.Value).Bytes;
        int offset = BinaryPrimitives.ReadInt32LittleEndian(dat.AsSpan().Slice(8));
        int length = BinaryPrimitives.ReadInt32LittleEndian(dat.AsSpan().Slice(12)) - offset;
        NativeBattleModelGeometrySource geometry = NativeBattleModelGeometrySource.OpenShared(new(null, 0x1000) { Length = length }, (start, count) => dat.AsSpan().Slice(offset + start, count).ToArray());
        NativeBattleActionMatrix identity = NativeBattleCuragaMatrices.Identity8DD770();
        NativeBattlePackedMatrix32 bone = NativeBattlePackedMatrix32.FromMatrix(identity, null);
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess() with
        {
            GeometryRegisters = NativeBattleGeometry.LoadMatrix(NativeBattleGeometryRegisters.Unknown(), identity, true, true, null),
            ScriptedColorRegisters = NativeBattleScriptedColorRegisters.Unknown()
        };
        NativeBattleEffectArena context = NativeBattleEffectArena.Clear().Write(0, bone.Bytes.AsSpan()).Write(0x40, NativeBattlePackedMatrix32.FromMatrix(identity with { Z = 8000 }, null).Bytes.AsSpan());
        NativeBattleEffect80State state = NativeBattleEffect80State.FromColdProcess().WriteDword(SecondaryCursorGlobal, 0x12345678);
        NativeBattleEffect79BodyDrawingStep Draw(int workspaceLength)
        {
            return NativeBattleEffect79BodyDrawing.Draw(memory, context, NativeBattleEffectArena.Clear(), geometry, Enumerable.Repeat(bone, model.PoseSource!.BoneCount).ToImmutableArray(), 0x808080, 1, new(null, 100, 160, 108), NativeBattleScriptedGraphicsMemory.FromColdProcess().InitializeGeom56BAA0(), state.ReadView(RowsAddress, RowsLength), workspaceLength, NativeBattleGteColorInterpolation.CodeConstants45F270, depthFieldOffset: 0xC0);
        }

        Assert.Throws<InvalidDataException>(() => Draw(RowsLength));
        NativeBattleEffect79BodyDrawingStep drawn = Draw(NativeBattleEffect79BodyDrawing.MaximumBodyRowLength);
        Assert.NotEmpty(drawn.Batch.Attempts);
        Assert.NotEqual(0u, BinaryPrimitives.ReadUInt32LittleEndian(drawn.Rows.Read((mesh.Vertices.Length - 1) * 16 + 12, 4)));
        state = state.WriteView(RowsAddress, drawn.Rows, RowsLength);
        Assert.Equal(0x12345678u, state.ReadDword(SecondaryCursorGlobal));
        Assert.Throws<InvalidDataException>(() => state.ReadDword(RowsAddress + RowsLength));
    }

    [Fact]
    public void Original_resource_fronts_keep_initialized_mutable_inputs_separate_from_static_reads()
    {
        using GameAssets game = Open();
        NativeBattleEffect80Resources resources = game.ReadNativeEffect80Resources();
        resources.Validate();
        Assert.Equal(TextureLength, resources.MainTim.Data.Length);
        Assert.Equal(3, resources.OriginalNodeBanks.Count);
        Assert.Equal(14310, resources.ReadOriginalInitializedSource(TrailAddress).Count(value => value != 0));
        Assert.Equal(TrailAddress, BinaryPrimitives.ReadUInt32LittleEndian(resources.ReadOriginalInitializedSource(TrailPointerAddress).AsSpan()));
        Assert.Throws<NotSupportedException>(() => resources.ReadStatic(TrailPointerAddress, 2));
        Assert.Throws<NotSupportedException>(() => resources.ReadStatic(TrailAddress, 2));
        Assert.Throws<NotSupportedException>(() => resources.ReadStatic(0x1749C64, 4));
        Assert.Equal(BirthTableLength, resources.ReadStatic(BirthTableAddress, BirthTableLength).Length);
        Assert.Throws<NotSupportedException>(() => resources.ReadStatic(BirthTableAddress - 4, 4));
        NativeBattleEffect80State state = NativeBattleEffect80State.FromColdProcess().BindInitializedSource(resources, TrailPointerAddress).BindNodeSource(resources, 0x1750660);
        Assert.Equal((ushort)0xAC20, state.ReadWord(TrailPointerAddress));
        Assert.Equal((ushort)0x175, state.ReadWord(TrailPointerAddress + 2));
        Assert.Equal((ushort)5892, state.ReadWord(0x17531BE));
        state = state.WriteWord(0x17531BE, 6000).BindNodeSource(resources, 0x1750660);
        Assert.Equal((ushort)6000, state.ReadWord(0x17531BE));
        Assert.Equal(DistanceLength, resources.ReadStatic(DistanceAddress, DistanceLength).Length);
        Assert.Equal(ShapeTableLength, resources.ReadStatic(ShapeTableAddress, ShapeTableLength).Length);
    }

    [Fact]
    public void Both_original_ACTs_advance_complete_node_timelines_with_exact_cache_and_shape_bounds()
    {
        using GameAssets game = Open();
        NativeBattleEffect80Resources resources = game.ReadNativeEffect80Resources();
        for (int index = 0; index < 2; index++)
        {
            NativeBattleGfAnimationSource source = resources.Act(ActAddresses[index]);
            int clear = index == 0 ? 196 : 216;
            int frames = index == 0 ? 128 : 24;
            NativeBattleGfAnimationWorkspace workspace = new(Enumerable.Repeat((byte)0xA5, 236).ToImmutableArray());
            workspace = workspace.Initialize7016B0(source, clear);
            Assert.All(NativeBattleStorageSnapshots.Capture(workspace).Data.AsSpan().Slice(clear).ToArray(), value => Assert.Equal((byte)0xA5, value));
            int observations = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                NativeBattleGfAnimationAdvance next = workspace.Advance701970(source, 0, (current, node) =>
                {
                    Assert.InRange(node.GeometryIndex, (ushort)0, (ushort)2);
                    uint address = source.Address + BinaryPrimitives.ReadUInt32LittleEndian(source.Data.AsSpan().Slice(8 + node.GeometryIndex * 4));
                    NativeBattleStaticMeshResource geometry = resources.ReadGeometry(address);
                    Assert.Equal(address, geometry.Address);
                    int vertices = BinaryPrimitives.ReadInt32LittleEndian(geometry.Bytes.AsSpan().Slice(4));
                    int shapes = BinaryPrimitives.ReadInt32LittleEndian(geometry.Bytes.AsSpan().Slice(8));
                    Assert.True(shapes == 1 || vertices * 8 == MorphLength);
                    observations++;
                    return current;
                });
                Assert.Equal(frames - frame - 1, next.Remaining);
                workspace = next.Workspace;
            }
            Assert.True(observations > 0);
        }
    }

    [Fact]
    public void Selected_catalog_and_json_retain_exact_resource_binding_without_import_rehydration()
    {
        using GameAssets game = Open();
        NativeBattleEffect80Resources resources = game.ReadNativeEffect80Resources();
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([80])[79];
        Assert.Equal(Entry, binding.Entry);
        Assert.Equal(Initializer, binding.Initializer);
        Assert.Equal(new NativeBattleEffectInitializerResource("mag079.tim", InitializerGlobal), binding.InitializerResource);
        Assert.Same(resources, binding.Effect80Resources);
        Assert.Equal(resources.MainTim.Data, binding.InitializerAsset!.Data);
        NativeBattleEffect80Resources restored = JsonSerializer.Deserialize<NativeBattleEffect80Resources>(JsonSerializer.Serialize(resources))!;
        restored.Validate();
        Assert.Equal(resources.ReadOriginalInitializedSource(TrailAddress), restored.ReadOriginalInitializedSource(TrailAddress));
        Assert.Throws<NotSupportedException>(() => NativeBattleEffect80State.FromUnknown().BindInitializedSource(restored, TrailAddress));
        Assert.Throws<InvalidDataException>(() => (restored with { StaticTables = restored.StaticTables.SetItem(BirthTableAddress, new byte[142].ToImmutableArray()) }).Validate());
    }

    private static GameAssets Open()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed original effect80 resources.");
        return new(directory!);
    }
}
