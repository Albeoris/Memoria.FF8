#if MEMORIA_DX12
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeDx12BattlePreloadTests
{
    [Fact]
    public void Worker_budgets_expanded_bytes_and_keeps_versioned_mips_immutable()
    {
        byte[] file = NativeDx12BattlePreloadProbe.CreateFixture();
        DecodedTextureImage retained = TextureImageDecoder.RetainBc7Levels(file, "fixture.dds", new object())!;
        DecodedTextureImage decoded = TextureImageDecoder.Decode(file, "fixture.dds");
        PixelImage smaller = retained.MipLevels[1];
        Assert.Null(PreparedBc7Upload.Prepare(retained.MipLevels, 255));
        var prepared = Assert.Single(PreparedBc7Upload.Prepare([retained.Image, smaller, smaller], 256)!);
        Assert.Same(smaller, prepared.Key);
        Assert.Equal(decoded.MipLevels[1].Pixels, prepared.Value.Pixels);
        Assert.False(smaller.HasExposedPixels);

        _ = smaller.Pixels;
        Assert.Null(PreparedBc7Upload.Prepare([smaller], 256));
        Assert.Null(PreparedBc7Upload.Prepare([TextureImageDecoder.RetainBc7Levels(file, "fixture.dds")!.Image]));
    }

    [Fact]
    public void Native_preload_publishes_exact_pixels_and_respects_mip_version_and_writable_access()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run this Direct3D 12 graphics host check.");
        NativeDx12BattlePreloadProbe.Verify();
    }
}
#endif
