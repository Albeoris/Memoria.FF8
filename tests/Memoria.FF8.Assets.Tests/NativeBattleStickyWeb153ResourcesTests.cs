using System.Buffers.Binary;
using System.Collections.Immutable;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleStickyWeb153ResourcesTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void SelectedNativeMemoryOwnsTheResourcesWithoutRequestingAClassicImage()
    {
        using Source source = new();
        using GameAssets game = new(Path.GetTempPath(), resources: new ResourceService(source));
        NativeBattleStickyWeb153Resources resources = game.ReadNativeStickyWeb153Resources();
        int reads = source.Reads.Count;
        Assert.Same(resources, game.ReadNativeStickyWeb153Resources());
        Assert.Equal(reads, source.Reads.Count);
        Assert.Equal(0, source.ExecutableRequests);
        Assert.Contains((0xDBE284u, 56 * sizeof(int)), source.Reads);
        Assert.Equal(Enumerable.Range(0, 56).Select(index => index % 6), resources.ClipSelectors);
        Assert.Equal(0xDBB33Cu, resources.Web.Address);
        Assert.Equal(0xDBDBF4u, resources.Burst.Address);
        Assert.Equal(0xDBB190u, resources.Sprite.Address);
        Assert.Equal(0x254, resources.Camera.Data.Length);
        Assert.Equal(0xFEDCBA98u, resources.Sound);
        byte original = resources.Camera.Data[1];
        source.Camera[1] = 255;
        Assert.Equal(original, resources.Camera.Data[1]);
        Assert.Throws<NotSupportedException>(() => NativeBattleStickyWeb153ResourcesReader.Read(new byte[128]));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [Trait("Category", "GameplayRegression")]
    public void EverySignedDwordSelectorMustNameOneOfTheSixNativeClipSlots(int invalid)
    {
        using Source source = new();
        BinaryPrimitives.WriteInt32LittleEndian(source.Selectors.AsSpan(55 * sizeof(int)), invalid);
        Assert.Throws<InvalidDataException>(() => NativeBattleStickyWeb153ResourcesReader.Read(source));
    }

    [Fact]
    public void SelectedEditionBindsStickyWebAndFeedsItsActualTextureAndClippedMeshConsumers()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([153])[152];
        NativeBattleStickyWeb153Resources resources = Assert.IsType<NativeBattleStickyWeb153Resources>(binding.StickyWeb153Resources);
        Assert.Equal(153, binding.Effect);
        Assert.Equal(0x609640u, binding.Entry);
        Assert.Same(resources, game.ReadNativeStickyWeb153Resources());
        Assert.Equal(0xDBB33Cu, resources.Web.Address);
        Assert.Equal(0xDBDBF4u, resources.Burst.Address);
        Assert.Equal(0xDBB190u, resources.Sprite.Address);
        Assert.Equal(56, resources.ClipSelectors.Length);
        Assert.All(resources.ClipSelectors, selector => Assert.InRange(selector, 0, 5));
        Assert.Equal(0x254, resources.Camera.Data.Length);
        Assert.NotEmpty(resources.Web.Bytes);
        Assert.NotEmpty(resources.Burst.Bytes);
        resources.Sprite.Validate();

        NativeBattleEffectInitializerAsset asset = Assert.IsType<NativeBattleEffectInitializerAsset>(binding.InitializerAsset);
        Assert.Equal("mag152.tim", asset.Name);
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess().Register5099A0(resources.Camera);
        (textures, _) = textures.EnqueueTim505E30(new(asset.Name, asset.Data));
        Assert.NotEmpty(textures.Drain505D20().Uploads);
        NativeBattleActionMatrix view = NativeBattleCuragaMatrices.Identity8DD770() with { Z = 4000 };
        NativeBattleCameraProjection projection = new(view, 216, 160, 108);
        NativeBattleGfGeometryBatch drawn = NativeBattleStickyWeb153Drawing.Clipped(resources, view, projection, 0, 0x155, 0x100, 0, 0, new(153, 1, 2, 3, 4));
        Assert.NotEmpty(drawn.Attempts);
        Assert.Contains(drawn.Attempts, attempt => attempt.Primitive is not null);
    }

    private sealed class Source : IResourceSource, IGameArchiveSource, IGameNativeMemorySource
    {
        private readonly Dictionary<uint, byte[]> regions = [];
        public ResourceSourceDescriptor Descriptor { get; } = new("fixture", GameDataEdition.Remastered, []);
        public string SourceHash => "fixture-native-memory";
        public List<(uint Address, int Count)> Reads { get; } = [];
        public int ExecutableRequests { get; private set; }
        public byte[] Selectors { get; } = new byte[56 * sizeof(int)];
        public byte[] Camera { get; } = Enumerable.Range(0, 0x254).Select(index => (byte)(index % 251)).ToArray();

        public Source()
        {
            for (int index = 0; index < 56; index++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(Selectors.AsSpan(index * sizeof(int)), index % 6);
            }
            regions.Add(0xDBE284, Selectors);
            regions.Add(0xDBAF3C, Camera);
            regions.Add(0xDBE27C, Word(0xFEDCBA98));
            regions.Add(0xC7EFB4, Word(0x12345678));
            regions.Add(0xC7EFA0, Word(0x87654321));
            byte[] mesh = new byte[40];
            BinaryPrimitives.WriteUInt32LittleEndian(mesh, 8);
            regions.Add(0xDBB33C, mesh);
            regions.Add(0xDBDBF4, mesh.ToArray());
            byte[] sprite = new byte[18];
            BinaryPrimitives.WriteUInt16LittleEndian(sprite.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(sprite.AsSpan(10), 14);
            regions.Add(0xDBB190, sprite);
        }

        public ResourceContent? Find(ResourceKey key)
        {
            if (key.Path == "runtime/native-executable")
            {
                ExecutableRequests++;
                throw new NotSupportedException("The selected fixture supplies guest memory, not a PE container.");
            }
            return key.Path == "field/mapdata/maplist" ? new(key, "maplist", 1, "fixture", () => new MemoryStream("sample\n"u8.ToArray(), false)) : null;
        }

        public byte[] Read(uint address, int count)
        {
            Reads.Add((address, count));
            KeyValuePair<uint, byte[]> region = regions.Single(pair => address >= pair.Key && (long)address + count <= (long)pair.Key + pair.Value.Length);
            return region.Value.AsSpan(checked((int)(address - region.Key)), count).ToArray();
        }

        public byte[] ReadLoader(uint address, int count) => Read(address, count);

        public IFlArchive OpenArchive(string family)
        {
            throw new InvalidOperationException("Sticky Web static data must use the selected guest-memory provider.");
        }

        public void Dispose()
        {
            regions.Clear();
        }

        private static byte[] Word(uint value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            return bytes;
        }
    }
}
