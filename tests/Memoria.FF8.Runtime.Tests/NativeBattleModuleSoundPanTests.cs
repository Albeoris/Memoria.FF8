namespace Memoria.FF8.Runtime.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class NativeBattleModuleSoundPanTests
{
    [Theory]
    [InlineData(-10000, 80)]
    [InlineData(0, 128)]
    [InlineData(10000, 175)]
    public void AnchorOnlySoundResolvesTheOriginalProjectedPanAndPreservesItsOtherOperands(short x, byte expected)
    {
        NativeBattleModuleSound source = new(300092, 0x101, new(x, -234, 0, 123)) { Volume = 47, PlaybackSampleIndex = 5, SelectedOgg = [1, 2, 3] };
        NativeBattleModuleSound resolved = source.ResolvePan(Projection(0));
        Assert.Equal(expected, resolved.Pan);
        Assert.Equal(source with { Pan = expected }, resolved);
        Assert.Null(source.Pan);
    }

    [Fact]
    public void SpatialPanUsesTheCurrentCameraRatherThanTheTargetsWorldXAlone()
    {
        NativeBattleModuleSound source = new(300092, 0x101, new(100, 0, 0, 0));
        Assert.Equal((byte)128, source.ResolvePan(Projection(-100)).Pan);
        Assert.Equal((byte)153, source.ResolvePan(Projection(100)).Pan);
    }

    [Fact]
    public void ExplicitCenteredAndPreprojectedPansRemainAuthoritativeWithoutACamera()
    {
        NativeBattleModuleSound centered = new(300092, 0, null) { Pan = 128 };
        NativeBattleModuleSound projected = new(300092, 0x101, new(10000, 0, 0, 0)) { Pan = 96 };
        NativeBattleModuleSound raw = new(300092, 0x101, new(-10000, 0, 0, 0)) { RawPan = 144 };
        NativeBattleModuleSound deferred = new(300092, 0, null);
        Assert.Same(centered, centered.ResolvePan(null));
        Assert.Same(projected, projected.ResolvePan(Projection(0)));
        Assert.Same(raw, raw.ResolvePan(null));
        Assert.Same(deferred, deferred.ResolvePan(null));
    }

    [Fact]
    public void AnchoredSoundRequiresTheCurrentCameraBeforeSoundAllocation()
    {
        NativeBattleModuleSound missingCamera = new(300092, 0x101, new(100, 0, 0, 0));
        Assert.Throws<NotSupportedException>(() => missingCamera.ResolvePan(null));
        Assert.Null(missingCamera.Allocation);
    }

    private static NativeBattleCameraProjection Projection(int x) => new(new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], x, 0, 4096, 4096), 216, 20, 108);
}
