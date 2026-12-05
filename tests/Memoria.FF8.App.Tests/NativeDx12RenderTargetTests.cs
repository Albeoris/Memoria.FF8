#if MEMORIA_DX12
namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeDx12RenderTargetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_scene_targets_keep_their_requested_samples_across_presentations(bool reuseResolvedTarget)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run this Direct3D 12 graphics host check.");
        NativeDx12RenderTargetProbe.Verify(reuseResolvedTarget);
    }
}
#endif
