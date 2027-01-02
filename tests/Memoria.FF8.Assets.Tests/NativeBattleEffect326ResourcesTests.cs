using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffect326ResourcesTests
{
    [Fact]
    public void OversizedFilesAreRejectedBeforeTheyCanOverwriteAnotherArenaRegion()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffect326Resources resources = game.ReadNativeEffect326Resources();
        bool remastered = game.Resources.Source.Edition == GameDataEdition.Remastered;
        int textureCapacity = remastered ? NativeBattleEffectArena.Length - 0x60000 : 0x30800 - 0x14800;
        RejectOversize(738, remastered ? 0x30800 : 0x14800);
        RejectOversize(737, textureCapacity);
        RejectOversize(740, textureCapacity);
        RejectOversize(742, textureCapacity);

        void RejectOversize(short id, int capacity)
        {
            NativeBattleEffectFileAsset file = resources.File(id) with { Data = new byte[capacity + 1].ToImmutableArray() };
            NativeBattleEffect326Resources oversized = resources with { Files = resources.Files.SetItem(id - 737, file) };
            InvalidDataException failure = Assert.Throws<InvalidDataException>(oversized.Validate);
            Assert.Contains($"file {id}", failure.Message);
        }
    }

    [Fact]
    public void ActualResourcesRetainThreeDistinctModelsAndTheEntireModifiedCameraProgramme()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffect326Resources resources = game.ReadNativeEffect326Resources();
        resources.Validate();
        Assert.Same(resources, game.ReadNativeEffect326Resources());
        bool remastered = game.Resources.Source.Edition == GameDataEdition.Remastered;
        Assert.Equal(remastered ? 0x60000 : 0x14800, resources.TextureArenaOffset);
        Assert.Equal(new[] { 100896, remastered ? 159968 : 83680, 4, 101056, 4, 19488, 4, remastered ? 19392 : 13084 }, resources.Files.Select(file => file.Data.Length));
        Assert.Equal(Enumerable.Range(737, 8), resources.Files.Select(file => (int)file.FileId));
        Assert.Equal(60, resources.MainModel.PoseSource.BoneCount);
        Assert.Equal(2, resources.EmbeddedModel.PoseSource.BoneCount);
        Assert.Equal(23, resources.LateModel.PoseSource.BoneCount);
        Assert.Equal(14, resources.Meshes.Count);
        Assert.Equal(5, resources.Sprites.Count);
        Assert.Equal(438, resources.Camera.Data.Length);
        Assert.Equal((ushort)0x81, BinaryPrimitives.ReadUInt16LittleEndian(resources.Camera.Data.AsSpan()));
        Assert.Equal((ushort)0x8000, BinaryPrimitives.ReadUInt16LittleEndian(resources.Camera.Data.AsSpan().Slice(436)));
        Assert.Equal(16384, resources.ScrollPixels.Length);
        Assert.Equal(1008, resources.ReadStatic(0xE15668, 1008).Length);
        Assert.Throws<NotSupportedException>(() => resources.ReadStatic(0xE15668, 1009));
        Assert.Equal(new short[] { 576, 256, 64, 128 }, Enumerable.Range(0, 4).Select(index => BinaryPrimitives.ReadInt16LittleEndian(resources.ReadStatic(0xE196B8, 8).AsSpan(index * 2, 2))));
    }
}
