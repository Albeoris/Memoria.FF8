using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldMapFadeTests
{
    [Theory]
    [InlineData(SceneKind.Field, SceneKind.WorldMap)]
    [InlineData(SceneKind.WorldMap, SceneKind.Field)]
    public void SwitchesAtBlackAndFinishesInHalfASecond(SceneKind from, SceneKind to)
    {
        WorldMapFade fade = new();
        fade.Observe(from, to);
        Assert.True(fade.HoldOutgoingFrame);
        Assert.Equal(0f, fade.BlackOpacity);
        TimeSpan step = TimeSpan.FromMilliseconds(125);
        fade.Advance(step, from);
        fade.Observe(from, to);
        Assert.Equal(0.5f, fade.BlackOpacity);
        fade.Advance(step, from);
        Assert.False(fade.HoldOutgoingFrame);
        Assert.Equal(1f, fade.BlackOpacity);
        fade.Observe(to, to);
        fade.Advance(step, to);
        Assert.Equal(0.5f, fade.BlackOpacity);
        fade.Advance(step, to);
        Assert.Equal(0f, fade.BlackOpacity);
    }

    [Fact]
    public void WaitsForDestinationAndIgnoresUnrelatedScenes()
    {
        WorldMapFade fade = new();
        fade.Observe(SceneKind.WorldMap, SceneKind.Field);
        fade.Advance(TimeSpan.FromSeconds(1), SceneKind.WorldMap);
        Assert.Equal(1f, fade.BlackOpacity);
        fade.Advance(TimeSpan.FromSeconds(1), SceneKind.WorldMap);
        Assert.Equal(1f, fade.BlackOpacity);
        fade.Observe(SceneKind.Field, SceneKind.Title);
        Assert.Equal(0f, fade.BlackOpacity);
        fade.Observe(null, SceneKind.WorldMap);
        Assert.False(fade.HoldOutgoingFrame);
        fade.Observe(SceneKind.Field, SceneKind.Field);
        Assert.False(fade.HoldOutgoingFrame);
    }
}
