using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class GpuTriangleBlockTextureRenderingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shared_block_texture_matches_decoded_pixels_before_and_after_device_reset(bool opaque)
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        (PixelImage authored, PixelImage decoded) = CreateBc7Fixture(opaque);
        var expected = DrawImage(gpu, decoded);
        Assert.True(expected.Distinct().Count() > 5);

        Assert.Equal(expected, DrawImage(gpu, authored));
        Assert.Equal(256, gpu.FrameTextureUploadBytes);
        Assert.False(authored.HasExposedPixels);

        device.Device.Reset();

        Assert.Equal(expected, DrawImage(gpu, authored));
        Assert.Equal(256, gpu.FrameTextureUploadBytes);
        Assert.Equal(expected, DrawImage(gpu, authored));
        Assert.Equal(0, gpu.FrameTextureUploadBytes);
    }

    internal static Microsoft.Xna.Framework.Color[] DrawImage(GpuTriangleRenderer gpu, PixelImage texture)
    {
        gpu.Begin(16, 16, new(1, 0, 1, 1));
        TriangleVertex a = new(new(0, 0), 0.5f, 1, new(0, 0), Vector4.One);
        TriangleVertex b = new(new(16, 0), 0.5f, 1, new(1, 0), Vector4.One);
        TriangleVertex c = new(new(16, 16), 0.5f, 1, new(1, 1), Vector4.One);
        TriangleVertex d = new(new(0, 16), 0.5f, 1, new(0, 1), Vector4.One);
        TriangleMaterial material = new(texture, Sampler: TriangleSampler.PointClamp, MinimumAlpha: 0) { PreserveTargetAlpha = false };
        gpu.Draw(a, b, d, material);
        gpu.Draw(b, c, d, material);
        gpu.End();
        return GpuTestDevice.Read(gpu.Target);
    }

    internal static (PixelImage Authored, PixelImage Decoded) CreateBc7Fixture(bool opaque)
    {
        const int size = 16;
        Rgba32[] pixels = new Rgba32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte alpha = opaque ? (byte)255 : (byte)(i % 5 == 0 ? 0 : i);
            pixels[i] = new((byte)i, (byte)(i * 13), (byte)(i * 5), alpha);
        }
        BcEncoder encoder = new(CompressionFormat.Bc7);
        byte[] blocks = encoder.EncodeToRawBytes(MemoryMarshal.AsBytes(pixels.AsSpan()), size, size, PixelFormat.Rgba32, 0, out _, out _);
        byte[] bytes = new byte[148 + blocks.Length];
        foreach ((int offset, uint value) in new (int, uint)[] { (0, 0x20534444), (4, 124), (12, size), (16, size), (28, 1), (76, 32), (80, 4), (84, 0x30315844), (128, 99), (132, 3), (140, 1) })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        }
        blocks.CopyTo(bytes, 148);
        return (TextureImageDecoder.RetainBc7Levels(bytes, "pattern.dds", new object())!.Image, TextureImageDecoder.Decode(bytes, "pattern.dds").Image);
    }
}
