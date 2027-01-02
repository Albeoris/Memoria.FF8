using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Assets.Tests;

public sealed class UnityTextureCacheTests
{
    [Fact]
    public void PartialMipChainsKeepAuthoredLevelsAndFilterTheRemainingTail()
    {
        byte[] source = new byte[40];
        byte[] authored = [250, 4, 5, 0, 10, 20, 30, 255];
        authored.CopyTo(source, 32);
        PixelImage image = UnityTextureCache.Decode(new("partial", 4, 2, 4, 2, source));
        IReadOnlyList<PixelImage> levels = TextureMipmaps.Get(image);
        Assert.Equal(2, levels.Count);
        Assert.Equal(authored, MemoryMarshal.AsBytes(levels[0].Pixels.AsSpan()).ToArray());
        Assert.Equal(new byte[] { 10, 20, 30, 128 }, MemoryMarshal.AsBytes(levels[1].Pixels.AsSpan()).ToArray());
        Assert.Equal(44, TextureMipmaps.RgbaBytes(image));
    }

    [Fact]
    public void AnimatedModelTexturesReplaceTheSameRegionAtEveryMip()
    {
        byte[] source = new byte[20];
        source.AsSpan(0, 16).Fill(255);
        new byte[] { 1, 2, 3, 255 }.CopyTo(source, 16);
        PixelImage original = UnityTextureCache.Decode(new("target", 2, 2, 4, 2, new byte[20]));
        PixelImage frame = UnityTextureCache.Decode(new("source", 2, 2, 4, 2, source));
        FieldTextureTrack track = new(0, 1, 1, 0, 0, default, new(128, 128), [default]);
        PixelImage animated = Ff9ModelTextures.CopyFrame(original, frame, track, 0);
        Assert.Equal(frame.Pixels, animated.Pixels);
        PixelImage mip = Assert.Single(TextureMipmaps.Get(animated));
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, MemoryMarshal.AsBytes(mip.Pixels.AsSpan()).ToArray());
        Assert.Equal(default(Rgba32), Assert.Single(TextureMipmaps.Get(original))[0, 0]);
    }

    [Fact]
    public void AuthoredMipPixelsKeepTheirOrientationAndFollowTheCachedImage()
    {
        byte[] source = new byte[44];
        byte[] tail = [1, 2, 3, 4, 5, 6, 7, 8, 201, 202, 203, 204];
        tail.CopyTo(source, 32);
        UnityTexture2D texture = new("portrait", 2, 4, 4, 3, source);
        UnityTextureCache cache = new();
        PixelImage image = cache.Get(texture);
        IReadOnlyList<PixelImage> levels = TextureMipmaps.Get(image);
        Assert.Equal(2, levels.Count);
        Assert.Equal((1, 2), (levels[0].Width, levels[0].Height));
        Assert.Equal((1, 1), (levels[1].Width, levels[1].Height));
        Assert.Equal(new byte[] { 5, 6, 7, 8, 1, 2, 3, 4 }, MemoryMarshal.AsBytes(levels[0].Pixels.AsSpan()).ToArray());
        Assert.Equal(tail[8..], MemoryMarshal.AsBytes(levels[1].Pixels.AsSpan()).ToArray());
        Assert.Same(image, cache.Get(texture));
        cache.Clear();
        PixelImage replacement = cache.Get(texture);
        Assert.NotSame(image, replacement);
        Assert.NotSame(levels[0], TextureMipmaps.Get(replacement)[0]);
        Assert.Same(levels[0], TextureMipmaps.Get(image)[0]);
    }

    [Fact]
    public void FilterModeDistinguishesNearestMipFromTrilinearWhenLevelsArePresent()
    {
        UnityTexture2D texture = new("chain", 2, 2, 4, 2, new byte[20]) { Settings = new UnityTextureSettings(1, 1, 0, 1) };
        Assert.Equal(TriangleSampler.BilinearClamp, texture.Sampler());
        Assert.Equal(TriangleSampler.BilinearWrap, texture.Sampler(repeat: true));

        UnityTexture2D trilinear = texture with { Settings = texture.Settings with { FilterMode = 2 } };
        Assert.Equal(TriangleSampler.LinearClamp, trilinear.Sampler());
        Assert.Equal(TriangleSampler.LinearWrap, trilinear.Sampler(repeat: true));

        UnityTexture2D single = texture with { MipCount = 1, Data = new byte[16] };
        Assert.Equal(TriangleSampler.LinearClamp, single.Sampler());
        Assert.Empty(TextureMipmaps.Get(UnityTextureCache.Decode(single)));
    }
}
