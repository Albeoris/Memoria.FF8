using System.Buffers.Binary;
using Albeoris.Games.FF8.Imaging;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class Bc7PlaneDecoderTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void EveryModeMatchesTheIndependentDecoderWithClippedBlocks(int mode)
    {
        foreach ((int width, int height) in new[] { (1, 1), (3, 7), (4, 4), (17, 9), (64, 65) })
        {
            byte[] blocks = Blocks(width, height, mode);
            byte[] original = blocks.ToArray();
            Rgba32[] expected = Reference(blocks, width, height, CompressionFormat.Bc7);
            foreach (bool parallel in new[] { false, true })
            {
                BcDecoder decoder = new();
                decoder.Options.IsParallel = parallel;
                Assert.Equal(expected, TextureImageDecoder.DecodeBlocks(decoder, blocks, width, height, CompressionFormat.Bc7));
            }
            Assert.Equal(original, blocks);
        }
    }

    [Theory]
    [InlineData(98U)]
    [InlineData(99U)]
    public void MixedModesAndOddMipDimensionsPreserveByteDomainColor(uint format)
    {
        const int width = 13;
        const int height = 9;
        byte[] bytes = Dds(width, height, 4, format);
        DecodedTextureImage decoded = TextureImageDecoder.Decode(bytes, "mixed.dds");
        Assert.Equal(4, decoded.MipLevels.Count);
        int offset = 148;
        int w = width;
        int h = height;
        for (int mip = 0; mip < 4; mip++)
        {
            int length = ((w + 3) / 4) * ((h + 3) / 4) * 16;
            Assert.Equal((w, h), (decoded.MipLevels[mip].Width, decoded.MipLevels[mip].Height));
            Assert.Equal(Reference(bytes.AsSpan(offset, length).ToArray(), w, h, CompressionFormat.Bc7), decoded.MipLevels[mip].Pixels);
            offset += length;
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        Assert.Equal(bytes.Length, offset);
    }

    [Fact]
    public void InvalidModeUsesTheLibraryResultAndTruncatedMipDataIsRejected()
    {
        byte[] invalidBlocks = new byte[64];
        BcDecoder decoder = new();
        Assert.Equal(Reference(invalidBlocks, 7, 7, CompressionFormat.Bc7), TextureImageDecoder.DecodeBlocks(decoder, invalidBlocks, 7, 7, CompressionFormat.Bc7));
        byte[] bytes = Dds(13, 9, 4, 98);
        Assert.Throws<InvalidDataException>(() => TextureImageDecoder.Decode(bytes[..^1], "truncated.dds"));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 0);
        Assert.Throws<InvalidDataException>(() => TextureImageDecoder.Decode(bytes, "zero-width.dds"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void WholeDecodeAndSamplerHaveIndependentOwnedOutputs(int mode)
    {
        byte[] blocks = Blocks(9, 7, mode);
        byte[] original = blocks.ToArray();
        Bc7TextureLevel level = new(blocks, 9, 7, 48, blocks.Length, new object(), 0);
        Rgba32[] expected = Reference(blocks, 9, 7, CompressionFormat.Bc7);
        Rgba32[] first = level.DecodePixels();
        Rgba32[] second = level.DecodePixels();
        Assert.NotSame(first, second);
        Assert.Equal(expected, first);
        first[0] = new(1, 2, 3, 4);
        Assert.Equal(expected, second);
        Rgba32[] editing = level.CopyPixelsForEditing();
        editing[0] = new(5, 6, 7, 8);
        Assert.Equal(expected, level.CopyPixelsForEditing());
        for (int y = 0; y < 7; y++)
        {
            for (int x = 0; x < 9; x++)
            {
                Assert.Equal(expected[y * 9 + x], level.ReadTexel(x, y));
            }
        }
        PixelImage deferred = level.CreateDeferredImage();
        Assert.False(deferred.HasExposedPixels);
        Assert.Same(level, Bc7TextureLevel.Find(deferred));
        Assert.Equal(expected, deferred.Pixels);
        Assert.Null(Bc7TextureLevel.Find(deferred));
        Assert.Equal(original, blocks);
    }

    [Fact]
    public void ModeSixAllocatesTheDestinationWithoutAnotherPixelPlane()
    {
        byte[] blocks = Blocks(256, 256, 6);
        BcDecoder decoder = new();
        decoder.Options.IsParallel = false;
        TextureImageDecoder.DecodeBlocks(decoder, blocks, 256, 256, CompressionFormat.Bc7);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Rgba32[] pixels = TextureImageDecoder.DecodeBlocks(decoder, blocks, 256, 256, CompressionFormat.Bc7);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, pixels.Length * 4L, pixels.Length * 4L + 16 * 1024);
        GC.KeepAlive(pixels);
    }

    [Theory]
    [InlineData(CompressionFormat.Bc1)]
    [InlineData(CompressionFormat.Bc2)]
    [InlineData(CompressionFormat.Bc3)]
    public void OtherBlockFormatsKeepTheirExistingColorContract(CompressionFormat format)
    {
        byte[] blocks = new byte[6 * (format == CompressionFormat.Bc1 ? 8 : 16)];
        new Random(591).NextBytes(blocks);
        Assert.Equal(Reference(blocks, 9, 7, format), TextureImageDecoder.DecodeBlocks(new BcDecoder(), blocks, 9, 7, format));
    }

    private static Rgba32[] Reference(byte[] blocks, int width, int height, CompressionFormat format)
    {
        ColorRgba32[] colors = new BcDecoder().DecodeRaw(blocks, width, height, format);
        return colors.Select(color => new Rgba32(color.r, color.g, color.b, color.a)).ToArray();
    }

    private static byte[] Blocks(int width, int height, int? mode)
    {
        byte[] blocks = new byte[((width + 3) / 4) * ((height + 3) / 4) * 16];
        new Random(9013 + width * height + mode.GetValueOrDefault()).NextBytes(blocks);
        for (int offset = 0; offset < blocks.Length; offset += 16)
        {
            int selected = mode ?? (offset / 16 & 7);
            int bit = 1 << selected;
            blocks[offset] = (byte)((blocks[offset] & ~(bit * 2 - 1)) | bit);
        }
        return blocks;
    }

    private static byte[] Dds(int width, int height, int mipCount, uint format)
    {
        List<byte[]> levels = [];
        int w = width;
        int h = height;
        for (int mip = 0; mip < mipCount; mip++)
        {
            levels.Add(Blocks(w, h, null));
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        byte[] bytes = new byte[148 + levels.Sum(level => level.Length)];
        foreach ((int offset, uint value) in new (int, uint)[] { (0, 0x20534444), (4, 124), (12, (uint)height), (16, (uint)width), (28, (uint)mipCount), (76, 32), (80, 4), (84, 0x30315844), (128, format), (132, 3), (140, 1) })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        }
        int destination = 148;
        foreach (byte[] level in levels)
        {
            level.CopyTo(bytes, destination);
            destination += level.Length;
        }
        return bytes;
    }
}
