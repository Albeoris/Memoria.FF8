using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using ImageMagick;
using Memoria.FF8.Resources;
using Memoria.FF8.Assets.Remastered;

namespace Memoria.FF8.Mods.Tests;

public sealed class DemasterGfAtlasTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void SirenSplitRowsPreserveBodyHalvesWingPaddingAndPrewarmedSampling()
    {
        TextureSourceAtlasAddress address = new("mag094", 0, 2, 256, 256, 4, 127, 2, 2) { SplitRowWidth = RemasteredBattleGfAtlasAddressing.SplitReplacementRowWidth("mag094") };
        DemasterTextureResolver resolver = Resolver(Image(0, 768, 768, MagickColors.Red, "mag094"), Image(1, 768, 768, MagickColors.Blue, "mag094"), Image(2, 768, 768, MagickColors.Green, "mag094"));
        TextureReplacement body = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(address)));
        DecodedModImage prepared = Assert.IsType<DecodedModImage>(resolver.PrepareGfAtlas(Context(address), 20 * 1024 * 1024));
        Assert.Equal((1536, 1536), (prepared.Image.Width, prepared.Image.Height));
        Assert.Same(prepared.Image, body.NativeBattleSampling!.Image.Value);
        Assert.Equal(new Rgba32(255, 0, 0), body.Image[0, 5]);
        Assert.Equal(new Rgba32(0, 0, 255), body.Image[0, 6]);
        Assert.Equal(default, prepared.Image[768, 768]);
        TextureReplacement wing = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(address with { FirstImage = 2, ImageCount = 1, Y = 4 })));
        Assert.Equal(new Rgba32(0, 128, 0), wing.Image[0, 0]);
        Assert.Equal(default, wing.NativeBattleSampling!.Image.Value[0, 768]);
    }

    [Fact]
    public void WholeTextureFormatDoesNotApplyInactiveOddComponentImages()
    {
        TextureBuildContext context = Context(new("mag777", 0, 2, 256, 256, 0, 0, 256, 256));
        TextureReplacement value = Assert.IsType<TextureReplacement>(Resolver(Image(0, 512, 512, MagickColors.Red), Image(1, 4, 4, MagickColors.Black)).Resolve(context));
        Assert.Equal((512, 512), (value.Image.Width, value.Image.Height));
        Assert.Same(value.Image, value.NativeBattleSampling!.Image.Value);
        Assert.Equal(new Rgba32(255, 0, 0, 255), value.Image[3, 259]);
        Assert.Equal(new Rgba32(255, 0, 0, 255), value.Image[4, 259]);
        Assert.Equal(new Rgba32(255, 0, 0, 255), value.Image[0, 260]);
    }

    [Fact]
    public void SplitRowsFromOnePackageUseTheSourcePublishedRowOffsetsAndShareAResidentAtlas()
    {
        TextureSourceAtlasAddress address = new("mag115", 0, 2, 256, 256, 4, 127, 2, 2) { SplitRowWidth = 128 };
        ModFile upper = Image(0, 768, 768, MagickColors.Red, "mag115");
        ModFile lower = Image(1, 768, 768, MagickColors.Blue, "mag115");
        ModFile single = Image(2, 768, 768, MagickColors.Green, "mag115");
        DemasterTextureResolver resolver = Resolver(upper, lower, single);
        TextureReplacement split = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(address)));
        Assert.Null(resolver.PrepareGfAtlas(Context(address), 1024));
        DecodedModImage prepared = Assert.IsType<DecodedModImage>(resolver.PrepareGfAtlas(Context(address), 20 * 1024 * 1024));
        Assert.Equal((12, 12), (split.Image.Width, split.Image.Height));
        Assert.Equal((1536, 1536), (prepared.Image.Width, prepared.Image.Height));
        Assert.Same(prepared.Image, split.NativeBattleSampling!.Image.Value);
        Assert.Equal(new Rgba32(255, 0, 0), split.Image[0, 5]);
        Assert.Equal(new Rgba32(0, 0, 255), split.Image[0, 6]);
        Assert.Equal(default, prepared.Image[768, 768]);
        Assert.Contains("mag115_1.png", split.Provenance, StringComparison.Ordinal);

        TextureReplacement third = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(address with { FirstImage = 2, ImageCount = 1, Y = 4 })));
        Assert.Equal(new Rgba32(0, 128, 0), third.Image[0, 0]);
        Assert.Equal(default, third.NativeBattleSampling!.Image.Value[0, 768]);

        ModFile otherPackage = Image(1, 768, 768, MagickColors.Blue, "mag115", "Other");
        TextureReplacement whole = Assert.IsType<TextureReplacement>(Resolver(upper, otherPackage).Resolve(Context(address)));
        Assert.Equal((6, 6), (whole.Image.Width, whole.Image.Height));
        Assert.Equal(new Rgba32(255, 0, 0), whole.Image[0, 5]);
    }

    [Fact]
    public void SourceCropUsesWholePageCoordinates()
    {
        TextureBuildContext context = Context(new("mag777", 0, 1, 256, 256, 128, 0, 128, 256));
        TextureReplacement value = Assert.IsType<TextureReplacement>(Resolver(Image(0, 512, 512, MagickColors.Red)).Resolve(context));
        Assert.Equal((256, 512), (value.Image.Width, value.Image.Height));
        Assert.Equal(new Rgba32(255, 0, 0, 255), value.Image[255, 255]);
        Assert.Equal(new Rgba32(255, 0, 0, 255), value.Image[255, 256]);
    }

    [Fact]
    public void SourcePublishedWideCanvasKeepsItsAspectAndSecondHalfPlacement()
    {
        TextureBuildContext context = Context(new("mag777", 2, 2, 512, 256, 256, 128, 256, 128));
        TextureReplacement value = Assert.IsType<TextureReplacement>(Resolver(Image(2, 1024, 512, MagickColors.Red), Image(3, 8, 8, MagickColors.Black)).Resolve(context));
        Assert.Equal((512, 256), (value.Image.Width, value.Image.Height));
        Assert.Equal(new Rgba32(255, 0, 0, 255), value.Image[0, 0]);
    }

    [Fact]
    public void IncompatibleWholeImageFailsWithItsFileOwnership()
    {
        TextureBuildContext context = Context(new("mag777", 0, 2, 256, 256, 0, 0, 256, 256));
        ModTextureLoadException exception = Assert.Throws<ModTextureLoadException>(() => Resolver(Image(0, 512, 256, MagickColors.Red)).Resolve(context));
        Assert.Contains("mag777_0.png", exception.RelativePath);
    }

    [Fact]
    public void TranslatedWindowClampsToTheNativeAtlasEdgeWithoutTransparentPaddingOrRepeat()
    {
        TextureSourceAtlasAddress address = new("mag777", 0, 1, 384, 256, 0, 0, 256, 256) { SampleXOffset = 256, HorizontalAddressMode = TextureSourceAtlasAddressMode.Clamp };
        using MagickImage image = new(MagickColors.Red, 768, 512);
        using MagickImage edge = new(MagickColors.Blue, 2, 512);
        image.Composite(edge, 766, 0, CompositeOperator.Copy);
        byte[] bytes = image.ToByteArray(MagickFormat.Png);
        ModFile file = new("Demaster/Fixture", ModFormat.Demaster, "textures/battle.fs/hd_new/mag777_0.png", 1, () => bytes);
        TextureReplacement value = Assert.IsType<TextureReplacement>(Resolver(file).Resolve(Context(address)));
        Assert.Equal((512, 512), (value.Image.Width, value.Image.Height));
        Assert.Equal(new Rgba32(255, 0, 0, 255), value.Image[0, 0]);
        Assert.Equal(new Rgba32(0, 0, 255, 255), value.Image[254, 0]);
        Assert.Equal(new Rgba32(0, 0, 255, 255), value.Image[511, 511]);
    }

    [Fact]
    public void Same_mod_window_reuses_pixels_after_original_revision_changes_without_aliasing_neighbors()
    {
        TextureSourceAtlasAddress left = new("mag777", 0, 1, 256, 256, 0, 0, 128, 256);
        TextureSourceAtlasAddress right = left with { X = 128 };
        TextureSourceAtlasAddress shifted = left with { SampleXOffset = 128 };
        using MagickImage image = new(MagickColors.Red, 512, 512);
        using MagickImage rightHalf = new(MagickColors.Blue, 256, 512);
        image.Composite(rightHalf, 256, 0, CompositeOperator.Copy);
        byte[] bytes = image.ToByteArray(MagickFormat.Png);
        ModFile file = new("Demaster/Fixture", ModFormat.Demaster, "textures/battle.fs/hd_new/mag777_0.png", 1, () => bytes);
        DemasterTextureResolver resolver = Resolver(file);

        TextureReplacement original = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(left, 1, new(1, 2, 3))));
        TextureNativeBattleResident resident = new(29, 0, 900);
        TextureReplacement updated = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(left with { SamplerResident = resident }, 2, new(4, 5, 6))));
        TextureReplacement neighbor = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(right, 2, new(4, 5, 6))));
        TextureReplacement translated = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(shifted, 2, new(4, 5, 6))));

        Assert.Same(original.MipLevels, updated.MipLevels);
        Assert.Same(original.Image, updated.Image);
        Assert.Equal(new Rgba32(255, 0, 0), updated.Image[0, 0]);
        Assert.NotSame(original.Image, neighbor.Image);
        Assert.Equal(new Rgba32(0, 0, 255), neighbor.Image[0, 0]);
        Assert.Equal(neighbor.Image.Pixels, translated.Image.Pixels);
        Assert.Same(original.NativeBattleSampling!.Image.Value, neighbor.NativeBattleSampling!.Image.Value);
        Assert.Null(original.NativeBattleSampling.Resident);
        Assert.Equal(resident, updated.NativeBattleSampling!.Resident);
        Assert.Equal(0, original.NativeBattleSampling.X);
        Assert.Equal(256, neighbor.NativeBattleSampling.X);
        Assert.Equal(256, translated.NativeBattleSampling!.X);
    }

    [Fact]
    public void CompressedAtlasSharesOneVersionThroughWholeAndCroppedBindings()
    {
        const string relativePath = "textures/battle.fs/hd_new/mag777_0.dds";
        const int size = 16;
        Rgba32[] pixels = new Rgba32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new((byte)i, (byte)(13 * i), (byte)(5 * i), (byte)(i % 5 == 0 ? 0 : 255));
        }
        BcEncoder encoder = new(CompressionFormat.Bc7);
        byte[] blocks = encoder.EncodeToRawBytes(MemoryMarshal.AsBytes(pixels.AsSpan()), size, size, PixelFormat.Rgba32, 0, out _, out _);
        byte[] mipBlocks = encoder.EncodeToRawBytes(MemoryMarshal.AsBytes(pixels.AsSpan(0, size * size / 4)), size / 2, size / 2, PixelFormat.Rgba32, 0, out _, out _);
        byte[] bytes = new byte[148 + blocks.Length + mipBlocks.Length];
        foreach ((int offset, uint value) in new (int, uint)[] { (0, 0x20534444), (4, 124), (12, size), (16, size), (28, 2), (76, 32), (80, 4), (84, 0x30315844), (128, 98), (132, 3), (140, 1) })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        }
        blocks.CopyTo(bytes, 148);
        mipBlocks.CopyTo(bytes, 148 + blocks.Length);
        DecodedTextureImage expected = TextureImageDecoder.Decode(bytes, relativePath);
        int materializationBytes = size * size * 4 + size * size;
        string physical = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(physical, bytes);
            ModFile file = OpenVersion(1);
            DemasterTextureResolver resolver = Resolver(file);
            TextureSourceAtlasAddress address = new("mag777", 0, 1, size, size, 0, 0, size, size);
            Assert.Null(resolver.PrepareCompressedGfAtlas(Context(address), bytes.Length - 1, materializationBytes));
            Assert.Null(resolver.PrepareCompressedGfAtlas(Context(address), bytes.Length, materializationBytes - 1));

            var prepared = resolver.PrepareCompressedGfAtlas(Context(address with { PrepareCropPixels = true }), bytes.Length, materializationBytes);
            Assert.True(prepared.HasValue);
            PixelImage source = prepared.Value.Image.Image;
            Bc7TextureLevel encoding = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(source));
            Assert.NotNull(encoding.FileVersion);
            Assert.Equal((bytes.Length, materializationBytes), ((int)prepared.Value.EncodedBytes, (int)prepared.Value.MaterializationBytes));
            Assert.Same(source, resolver.Resolve(Context(address))!.Image);
            Rgba32[] sceneCopy = encoding.CopyPixelsForEditing();
            Assert.Equal(expected.Image.Pixels, sceneCopy);
            sceneCopy[0] = new(7, 9, 13, 17);
            Assert.Equal(expected.Image.Pixels, encoding.CopyPixelsForEditing());
            Assert.False(source.HasExposedPixels);
            Assert.Same(encoding, Bc7TextureLevel.Find(source));

            TextureSourceAtlasAddress shifted = address with { X = 5, Y = 6, Width = 8, Height = 6, SampleXOffset = 7 };
            TextureReplacement crop = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(shifted)));
            TextureReplacement updated = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(shifted, 2, new(1, 2, 3))));
            TextureReplacement neighbor = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(shifted with { SampleXOffset = 0 })));
            Assert.Same(crop.Image, updated.Image);
            Assert.NotSame(crop.Image, neighbor.Image);
            Assert.Same(source, crop.NativeBattleSampling!.Image.Value);
            Assert.Same(source, neighbor.NativeBattleSampling!.Image.Value);
            Assert.Single(crop.MipLevels!);
            Assert.True(crop.Image.HasExposedPixels);
            Assert.Null(Bc7TextureLevel.Find(crop.Image));
            AssertPixels(expected.Image, crop.Image, 12, 6);
            AssertPixels(expected.Image, neighbor.Image, 5, 6);

            TextureSourceAtlasAddress aligned = address with { Width = 8, Height = 8, SampleXOffset = 8 };
            TextureReplacement right = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(aligned)));
            TextureReplacement left = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(aligned with { SampleXOffset = 0 })));
            DemasterTextureResolver coldResolver = Resolver(OpenVersion(3));
            TextureReplacement unprepared = Assert.IsType<TextureReplacement>(coldResolver.Resolve(Context(aligned)));
            Assert.Null(Bc7TextureLevel.Find(unprepared.Image));
            AssertPixels(expected.Image, unprepared.Image, 8, 0);
            Assert.Equal(2, right.MipLevels!.Count);
            for (int mip = 0; mip < right.MipLevels.Count; mip++)
            {
                PixelImage rightLevel = right.MipLevels[mip];
                Bc7TextureLevel rightBlocks = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(rightLevel));
                Bc7TextureLevel leftBlocks = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(left.MipLevels![mip]));
                Assert.Null(rightBlocks.FileVersion);
                Assert.NotSame(rightBlocks, leftBlocks);
                Assert.Equal(mip, rightBlocks.MipIndex);
                ReadOnlySpan<byte> originalBlocks = mip == 0 ? blocks : mipBlocks;
                Assert.True(rightBlocks.Blocks[..rightBlocks.RowPitch].SequenceEqual(originalBlocks.Slice(rightBlocks.RowPitch, rightBlocks.RowPitch)));
                AssertPixels(expected.MipLevels[mip], rightLevel, 8 >> mip, 0);
                AssertPixels(expected.MipLevels[mip], left.MipLevels[mip], 0, 0);
                Assert.Null(Bc7TextureLevel.Find(rightLevel));
            }
            TextureReplacement beyond = Assert.IsType<TextureReplacement>(resolver.Resolve(Context(aligned with { X = 4, SampleXOffset = 14 })));
            AssertPixels(expected.Image, beyond.Image, 18, 0);
            Assert.Same(encoding, Bc7TextureLevel.Find(source));

            DemasterTextureResolver sceneResolver = Resolver(OpenVersion(2));
            var scenePrepared = sceneResolver.PrepareCompressedGfAtlas(Context(address with { PrepareSceneCopyPixels = true }), bytes.Length, materializationBytes);
            Assert.True(scenePrepared.HasValue);
            Bc7TextureLevel sceneEncoding = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(scenePrepared.Value.Image.Image));
            Assert.Equal(expected.Image.Pixels, sceneEncoding.CopyPixelsForEditing());
            TextureReplacement sceneCrop = Assert.IsType<TextureReplacement>(sceneResolver.Resolve(Context(aligned)));
            Assert.NotNull(Bc7TextureLevel.Find(sceneCrop.MipLevels![0]));
            Assert.Null(Bc7TextureLevel.Find(sceneCrop.MipLevels[1]));
            AssertPixels(expected.MipLevels[1], sceneCrop.MipLevels[1], 4, 0);

            PixelImage coldSource = Assert.IsType<TextureReplacement>(coldResolver.Resolve(Context(address))).Image;
            Bc7TextureLevel coldEncoding = Assert.IsType<Bc7TextureLevel>(Bc7TextureLevel.Find(coldSource));
            Assert.NotSame(encoding.FileVersion, coldEncoding.FileVersion);
            Assert.Equal(expected.Image.Pixels, coldEncoding.CopyPixelsForEditing());
            Assert.Equal(expected.Image.Pixels, coldEncoding.CopyPixelsForEditing());
            Assert.False(coldSource.HasExposedPixels);
            Assert.Equal(expected.Image.Pixels, coldSource.Pixels);
            Assert.Null(Bc7TextureLevel.Find(coldSource));
        }
        finally
        {
            File.Delete(physical);
        }

        ModFile OpenVersion(long revision)
        {
            return new("Demaster/Fixture", ModFormat.Demaster, relativePath, revision, () => throw new InvalidOperationException("The selected file version owns the atlas.")) { OpenTextureVersion = () => File.OpenRead(physical) };
        }

        static void AssertPixels(PixelImage source, PixelImage crop, int sourceX, int sourceY)
        {
            for (int y = 0; y < crop.Height; y++)
            {
                for (int x = 0; x < crop.Width; x++)
                {
                    Assert.Equal(source[Math.Min(source.Width - 1, sourceX + x), sourceY + y], crop[x, y]);
                }
            }
        }
    }

    private static TextureBuildContext Context(TextureSourceAtlasAddress address, long revision = 1, Rgba32 color = default) => new(new(new("battle/native-page"), "page"), new("profile", GameDataEdition.Remastered, ["native-battle-gf-atlas"]), revision, "native-battle-gf-atlas", address.Width, address.Height, () => new(1, 1, [color])) { NativeAtlas = address };

    private static DemasterTextureResolver Resolver(params ModFile[] files) => new(new(1, [], files));

    private static ModFile Image(int index, int width, int height, IMagickColor<byte> color, string stem = "mag777", string package = "Demaster/Fixture")
    {
        using MagickImage image = new(color, (uint)width, (uint)height);
        byte[] bytes = image.ToByteArray(MagickFormat.Png);
        return new(package, ModFormat.Demaster, $"textures/battle.fs/hd_new/{stem}_{index}.png", 1, () => bytes);
    }
}
