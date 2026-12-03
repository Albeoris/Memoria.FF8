using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleWildCannonBlow156Profile;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleWildCannonBlow156ResourcesTests
{
    [Fact]
    public void Literal_trajectory_anchor_reads_the_published_heap_and_rejects_an_unbacked_clone()
    {
        using BattleAssets battle = new(TestResources.GameDirectory);
        NativeBattleGraphicsResource droma = battle.ReadEnemyNativeGraphicsResource(110);
        Assert.Equal(11, droma.PoseSource!.BoneCount);
        NativeBattleModelDatSource dat = Assert.Single(droma.ModelLoadSources ?? throw new InvalidDataException("Droma has no native DAT source."));
        NativeBattleModelCpuResources cpu = NativeBattleModelCpuResources.FromColdProcess(NativeFieldRuntimeProfile.RemasteredEnImageHash) with { EnemyCursor = 0, EnemyLinkedSlots = 0, ScratchMaximum = 0 };
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown();
        (cpu, staging) = NativeBattleModelEnemyHeap.Load(cpu, staging, dat, 0, null, false);

        int originalRecord = dat.Section(0) + 16 + 15 * 48;
        Assert.True(originalRecord >= dat.Section(1));
        byte[] record = BattlePresentationProcess.ReadWildCannonLiteralAnchorRecord(cpu, staging, cpu.Rows[0].Require(12), 15);
        Assert.Equal(dat.Bytes.AsSpan(originalRecord, 48).ToArray(), record);

        NativeBattleGraphicsModel model = new(0) { Flags0 = 2, Transform = new(new(0, 0, 0), new(0, 0, 0), 0, 0, 4096), GeometryWorldMatrix = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096) };
        NativeBattleBoneAnchorProducer anchor = NativeBattlePoseMatrices.ResolveRetainedBoneAnchor502170(model, record, 4096);
        ReadOnlySpan<byte> original = dat.Bytes.AsSpan(originalRecord, 48);
        Assert.Equal(BinaryPrimitives.ReadInt16LittleEndian(original) < 0 ? 0 : BinaryPrimitives.ReadInt16LittleEndian(original[2..]), anchor.Distance);
        Assert.Equal(BinaryPrimitives.ReadInt32LittleEndian(original[36..]), anchor.Matrix!.X);
        Assert.Equal(BinaryPrimitives.ReadInt32LittleEndian(original[40..]), anchor.Matrix.Y);
        Assert.Equal(BinaryPrimitives.ReadInt32LittleEndian(original[44..]), anchor.Matrix.Z);

        (cpu, staging) = NativeBattleModelEnemyHeap.Load(cpu, staging, dat, 1, 0, false);
        NativeBattleModelCpuReference clone = cpu.Rows[1].Require(12);
        Assert.Throws<NotSupportedException>(() => BattlePresentationProcess.ReadWildCannonLiteralAnchorRecord(cpu, staging, clone, 15));
        Assert.Throws<ArgumentOutOfRangeException>(() => BattlePresentationProcess.ReadWildCannonLiteralAnchorRecord(cpu, staging, cpu.Rows[0].Require(12), 0xF1));

        (cpu, staging) = NativeBattleModelEnemyHeap.Load(cpu, staging, dat, 2, null, false);
        int guestOffset = clone.Offset + 16 + 15 * 48;
        int followingOffset = cpu.Rows[2].Require(12).Offset;
        byte[] beforeCompaction = BattlePresentationProcess.ReadWildCannonLiteralAnchorRecord(cpu, staging, clone, 15);
        Assert.Equal(dat.Bytes.AsSpan(dat.Section(0) + guestOffset - followingOffset, 48).ToArray(), beforeCompaction);
        NativeBattleModelTextureCache cache = NativeBattleModelTextureCache.FromColdProcess();
        cache = cache with { Rows = cache.Rows.SetItem(0, new(3, 126, 0, null)).SetItem(1, new(3, 126, 0, null)).SetItem(2, new(3, 126, 0, null)) };
        cpu = cpu with { Rows = cpu.Rows.SetItem(2, cpu.Rows[2] with { LinkedPhysicalIndex36 = 255 }) };
        (cpu, staging) = NativeBattleModelEnemyHeap.Release(cpu, staging, cache, 2);
        Assert.True(guestOffset > cpu.EnemyCursor);
        byte[] retained = dat.Bytes.AsSpan(dat.Section(1) + guestOffset - followingOffset, 48).ToArray();
        Assert.False(beforeCompaction.SequenceEqual(retained));
        NativeBattleModelCpuResources restored = JsonSerializer.Deserialize<NativeBattleModelCpuResources>(JsonSerializer.Serialize(cpu))!;
        Assert.Equal(retained, BattlePresentationProcess.ReadWildCannonLiteralAnchorRecord(restored, staging, restored.Rows[1].Require(12), 15));
    }

    [Fact]
    public void Original_four_meshes_keep_distinct_sources_groups_and_sprite_fronts()
    {
        using GameAssets game = Open();
        NativeBattleWildCannonBlow156Resources resources = game.ReadNativeWildCannonBlow156Resources();
        resources.Validate();
        Assert.Same(resources, game.ReadNativeWildCannonBlow156Resources());
        Assert.Same(resources, game.ReadNativeEffectCatalogForEffects([156])[155].WildCannonBlow156Resources);
        Assert.Equal(0x688, resources.MeshA.Bytes.Length);
        Assert.Equal(0x510, resources.MeshB.Bytes.Length);
        Assert.Equal(0xC30, resources.MeshC.Bytes.Length);
        Assert.Equal(0x928, resources.MeshD.Bytes.Length);
        Assert.Equal(60, BinaryPrimitives.ReadInt32LittleEndian(resources.MeshA.Bytes.AsSpan().Slice(4)));
        Assert.Equal(49, BinaryPrimitives.ReadInt32LittleEndian(resources.MeshB.Bytes.AsSpan().Slice(4)));
        Assert.Equal(73, BinaryPrimitives.ReadInt32LittleEndian(resources.MeshC.Bytes.AsSpan().Slice(4)));
        Assert.Equal(72, BinaryPrimitives.ReadInt32LittleEndian(resources.MeshD.Bytes.AsSpan().Slice(4)));
        Assert.Equal(0x61AD9u, resources.SoundA);
        Assert.Equal(0x61ADBu, resources.SoundB);
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(resources.SpriteB.Bytes.AsSpan().Slice(8)));
    }

    [Fact]
    public void Immutable_resources_roundtrip_with_exact_addressed_mesh_and_sprite_selection()
    {
        using GameAssets game = Open();
        NativeBattleWildCannonBlow156Resources resources = game.ReadNativeWildCannonBlow156Resources();
        NativeBattleWildCannonBlow156Resources restored = JsonSerializer.Deserialize<NativeBattleWildCannonBlow156Resources>(JsonSerializer.Serialize(resources))!;
        restored.Validate();
        Assert.Equal(JsonSerializer.Serialize(resources), JsonSerializer.Serialize(restored));
        Assert.Same(restored.MeshA, restored.Mesh(MeshAAddress));
        Assert.Same(restored.MeshB, restored.Mesh(MeshBAddress));
        Assert.Same(restored.MeshC, restored.Mesh(MeshCAddress));
        Assert.Same(restored.MeshD, restored.Mesh(MeshDAddress));
        Assert.Same(restored.SpriteE, restored.Sprite(SpriteEAddress));
        Assert.Throws<NotSupportedException>(() => restored.Mesh(SpriteAAddress));
        Assert.Throws<NotSupportedException>(() => restored.Sprite(MeshAAddress));
    }

    [Fact]
    public void Strict_original_extents_and_primitive_groups_reject_changed_resources()
    {
        using GameAssets game = Open();
        NativeBattleWildCannonBlow156Resources resources = game.ReadNativeWildCannonBlow156Resources();
        Assert.Throws<InvalidDataException>(() => (resources with { MeshA = resources.MeshA with { Bytes = resources.MeshA.Bytes.Take(0x687).ToImmutableArray() } }).Validate());
        Assert.Throws<InvalidDataException>(() => (resources with { SpriteB = resources.SpriteB with { Bytes = resources.SpriteB.Bytes.Take(0x73).ToImmutableArray() } }).Validate());
        byte[] mesh = resources.MeshB.Bytes.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(mesh.AsSpan(0x19C), 35);
        Assert.Throws<InvalidDataException>(() => (resources with { MeshB = resources.MeshB with { Bytes = mesh.ToImmutableArray() } }).Validate());
    }

    private static GameAssets Open()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed original Wild Cannon Blow resources.");
        return new(directory!);
    }
}
