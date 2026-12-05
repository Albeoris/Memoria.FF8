#if MEMORIA_DX12
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vector4 = System.Numerics.Vector4;

namespace Memoria.FF8.App.Tests;

internal sealed class NativeDx12BattlePreloadProbe : Game
{
    private const string FixtureName = "fixture.dds";
    private readonly GraphicsDeviceManager graphics;
    private readonly byte[] file;
    private bool completed;

    private NativeDx12BattlePreloadProbe(byte[] file)
    {
        this.file = file;
        graphics = new(this) { PreferredBackBufferWidth = 128, PreferredBackBufferHeight = 96, GraphicsProfile = GraphicsProfile.HiDef, SynchronizeWithVerticalRetrace = false };
        IsFixedTimeStep = false;
        InactiveSleepTime = TimeSpan.Zero;
    }

    internal static void Verify(byte[]? file = null)
    {
        using NativeDx12BattlePreloadProbe probe = new(file ?? CreateFixture());
        probe.Run();
        Require(probe.completed, "The Direct3D 12 decoded preload check did not finish.");
    }

    protected override void Draw(GameTime gameTime)
    {
        using GpuTriangleRenderer gpu = GpuTriangleRenderer.CreateBattleRenderer(GraphicsDevice);
        gpu.RequestedMsaaSamples = 8;
        object fileVersion = new();
        DecodedTextureImage initial = Retain(file, fileVersion);
        DecodedTextureImage reopened = Retain(file, fileVersion);
        DecodedTextureImage nextVersion = Retain(file, new object());
        DecodedTextureImage expected = TextureImageDecoder.Decode(file, FixtureName);
        Require(!gpu.ContainsTexture(initial.Image), "The authored source was cached before preparation.");
        var uploads = PreparedBc7Upload.Prepare(initial.MipLevels) ?? throw new InvalidDataException("The selected BC7 file did not prepare decoded pixels.");
        gpu.BeginBattleTexturePreload(initial.MipLevels, uploads);
        while (gpu.HasBattleTexturePreload)
        {
            gpu.AdvanceBattleTexturePreload();
        }
        Require(uploads.Count == 0, "The completed preparation retained worker pixel arrays.");
        Require(gpu.CachedTextureBytes == expected.MipLevels.Sum(image => (long)image.Width * image.Height * 4), "The cache did not account for expanded RGBA bytes.");
        for (int level = 0; level < reopened.MipLevels.Count; level++)
        {
            PixelImage alias = reopened.MipLevels[level];
            Require(!initial.MipLevels[level].HasExposedPixels && gpu.ContainsTexture(alias) && !gpu.ContainsTexture(nextVersion.MipLevels[level]), "Preload did not retain the exact immutable file and mip version.");
            Color[] pixels = DrawTexture(gpu, expected.MipLevels[level]);
            Require(pixels.Distinct().Count() >= 5, "The fixture did not render a distinguishable color pattern.");
            Require(DrawTexture(gpu, alias).AsSpan().SequenceEqual(pixels) && gpu.FrameTextureUploadBytes == 0, "The reopened mip failed to bind the prepared pixels.");
            Array.Fill(alias.Pixels, new Rgba32(0, 255, 0, 255));
            Require(DrawTexture(gpu, alias).All(pixel => pixel == Color.Lime) && gpu.FrameTextureUploadBytes == (long)alias.Width * alias.Height * 4, "Writable access reused immutable pixels.");
            Require(DrawTexture(gpu, initial.MipLevels[level]).AsSpan().SequenceEqual(pixels) && gpu.FrameTextureUploadBytes == 0, "Writing to one image changed the original file version.");
        }

        PixelImage partial = Retain(CreateLargeFixture(), new object()).Image;
        gpu.BeginBattleTexturePreload([partial], PreparedBc7Upload.Prepare([partial]));
        gpu.AdvanceBattleTexturePreload();
        Require(gpu.HasBattleTexturePreload && !gpu.ContainsTexture(partial), "A partial native upload was published as a complete texture.");
        Array.Fill(partial.Pixels, new Rgba32(0, 255, 0, 255));
        gpu.AdvanceBattleTexturePreload();
        Require(!gpu.HasBattleTexturePreload && !gpu.ContainsTexture(partial), "A mutable image retained a stale staged upload.");
        Require(DrawTexture(gpu, partial).All(pixel => pixel == Color.Lime), "The mutable fallback did not upload current pixels.");
        CheckUnpreparedRgba(gpu);
        CheckStagePriority(gpu);
        GraphicsDevice.Clear(Color.Black);
        completed = true;
        Exit();
    }

    private static void CheckStagePriority(GpuTriangleRenderer gpu)
    {
        PixelImage stage = new(1024, 1280);
        PixelImage optional = new(16, 16);
        gpu.BeginBattleTexturePreload([stage, optional], stageImageCount: 1);
        gpu.AdvanceBattleTexturePreload();
        Require(gpu.HasBattleStageTexturePreload && !gpu.ContainsTexture(stage) && !gpu.ContainsTexture(optional), "A partial stage destination was presented as ready.");
        gpu.AdvanceBattleTexturePreload();
        Require(!gpu.HasBattleStageTexturePreload && gpu.HasBattleTexturePreload && gpu.ContainsTexture(stage) && !gpu.ContainsTexture(optional), "Optional images delayed readiness after the stage upload completed.");
        gpu.CancelBattleTexturePreload();
        Require(!gpu.HasBattleStageTexturePreload && !gpu.HasBattleTexturePreload && gpu.ContainsTexture(stage) && !gpu.ContainsTexture(optional), "Canceling optional uploads changed a completed stage binding.");

        PixelImage replacedStage = new(1024, 1280);
        gpu.BeginBattleTexturePreload([replacedStage], stageImageCount: 1);
        gpu.AdvanceBattleTexturePreload();
        gpu.CancelBattleTexturePreload();
        Require(!gpu.HasBattleStageTexturePreload && !gpu.ContainsTexture(replacedStage), "Canceling the stage left a partial texture eligible to draw.");
    }

    private static void CheckUnpreparedRgba(GpuTriangleRenderer gpu)
    {
        // The odd dimensions exercise the RGBA fallback regardless of compressed hardware support.
        byte[] file = CreateFile(7, 5, 1, 64);
        CreateFixture().AsSpan(148, 64).CopyTo(file.AsSpan(148));
        object fileVersion = new();
        PixelImage authored = Retain(file, fileVersion).Image;
        PixelImage alias = Retain(file, fileVersion).Image;
        Color[] expected = DrawTexture(gpu, TextureImageDecoder.Decode(file, FixtureName).Image);
        long bytes = (long)authored.Width * authored.Height * 4;
        Require(DrawTexture(gpu, authored).AsSpan().SequenceEqual(expected) && !authored.HasExposedPixels && gpu.FrameTextureUploadBytes == bytes, "A cold immutable RGBA upload changed the authored mip or exposed its writable pixels.");
        Require(DrawTexture(gpu, alias).AsSpan().SequenceEqual(expected) && gpu.FrameTextureUploadBytes == 0, "A reopened immutable RGBA mip reuploaded its pixels.");
        Array.Fill(alias.Pixels, new Rgba32(0, 255, 0, 255));
        Require(DrawTexture(gpu, alias).All(pixel => pixel == Color.Lime) && gpu.FrameTextureUploadBytes == bytes, "A mutable RGBA alias reused the immutable upload.");
        Require(DrawTexture(gpu, authored).AsSpan().SequenceEqual(expected) && gpu.FrameTextureUploadBytes == 0, "Updating one RGBA alias changed the original file version.");

        PixelImage dynamicImage = Retain(file, fileVersion).Image;
        Require(DrawTexture(gpu, dynamicImage, dynamic: true).AsSpan().SequenceEqual(expected) && gpu.FrameTextureUploadBytes == bytes, "A dynamic draw bound the immutable RGBA cache entry.");
        Array.Fill(dynamicImage.Pixels, new Rgba32(0, 255, 0, 255));
        Require(DrawTexture(gpu, dynamicImage, dynamic: true).All(pixel => pixel == Color.Lime) && gpu.FrameTextureUploadBytes == bytes, "Dynamic refresh left a stale RGBA texture.");
        Require(DrawTexture(gpu, authored).AsSpan().SequenceEqual(expected) && gpu.FrameTextureUploadBytes == 0, "A dynamic refresh overwrote an immutable RGBA entry.");
    }

    private static Color[] DrawTexture(GpuTriangleRenderer gpu, PixelImage image, bool dynamic = false)
    {
        gpu.Begin(32, 32, new(1, 0, 1, 1));
        TriangleVertex a = new(new(0, 0), 0.5f, 1, new(0, 0), Vector4.One);
        TriangleVertex b = new(new(32, 0), 0.5f, 1, new(1, 0), Vector4.One);
        TriangleVertex c = new(new(32, 32), 0.5f, 1, new(1, 1), Vector4.One);
        TriangleVertex d = new(new(0, 32), 0.5f, 1, new(0, 1), Vector4.One);
        TriangleMaterial material = new(image, MinimumAlpha: 0, Sampler: TriangleSampler.PointClamp) { PreserveTargetAlpha = false, DynamicTexture = dynamic };
        gpu.Draw(a, b, d, material);
        gpu.Draw(b, c, d, material);
        gpu.End();
        Color[] pixels = new Color[32 * 32];
        gpu.Target.GetData(pixels);
        return pixels;
    }

    internal static byte[] CreateFixture()
    {
        byte[] file = CreateFile(16, 16, 2, 256 + 64);
        int offset = 148;
        for (int level = 0; level < 2; level++)
        {
            int width = 16 >> level;
            Rgba32[] pixels = new Rgba32[width * width];
            for (int index = 0; index < pixels.Length; index++)
            {
                pixels[index] = new((byte)(index * (2 * level + 1)), (byte)(index * 13 + level), (byte)(index * 5), (byte)(index % 5 == 0 ? 0 : index));
            }
            BcEncoder encoder = new(CompressionFormat.Bc7);
            byte[] blocks = encoder.EncodeToRawBytes(MemoryMarshal.AsBytes(pixels.AsSpan()), width, width, PixelFormat.Rgba32, 0, out _, out _);
            blocks.CopyTo(file, offset);
            offset += blocks.Length;
        }
        return file;
    }

    private static byte[] CreateLargeFixture()
    {
        const int width = 1024;
        const int height = 1028;
        byte[] bytes = CreateFile(width, height, 1, width * height);
        for (int offset = 148; offset < bytes.Length; offset += 16)
        {
            bytes[offset] = 0x40;
        }
        return bytes;
    }

    private static byte[] CreateFile(int width, int height, int mipCount, int payloadBytes)
    {
        byte[] file = new byte[148 + payloadBytes];
        foreach ((int offset, uint value) in new (int, uint)[] { (0, 0x20534444), (4, 124), (12, (uint)height), (16, (uint)width), (28, (uint)mipCount), (76, 32), (80, 4), (84, 0x30315844), (128, 99), (132, 3), (140, 1) })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset), value);
        }
        return file;
    }

    private static DecodedTextureImage Retain(byte[] bytes, object version) => TextureImageDecoder.RetainBc7Levels(bytes, FixtureName, version)!;

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
#endif
