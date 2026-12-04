using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class SettingsBattleTextureGpuPreviewTests
{
    [Fact]
    public void InstalledGunbladeTextureShowsRealSamplerDifference()
    {
        string gameDirectory = TestResources.GameDirectory;
        using GpuTestDevice device = new();
        using var preview = new SettingsBattleTexturePreview(device.Device, gameDirectory, null);
        Assert.True(preview.IsAvailable);

        const int size = 96;
        RenderTarget2D? off = preview.Render(size, enabled: false);
        RenderTarget2D? on = preview.Render(size, enabled: true);
        Assert.NotNull(off);
        Assert.NotNull(on);
        Assert.NotSame(off, on);
        Assert.Same(off, preview.Render(size, enabled: false));
        Assert.Same(on, preview.Render(size, enabled: true));

        Color[] nearest = new Color[size * size];
        Color[] linear = new Color[size * size];
        off.GetData(nearest);
        on.GetData(linear);
        Assert.True(nearest.Distinct().Count() > 5);
        int changed = nearest.Zip(linear).Count(pixel => pixel.First != pixel.Second);
        Assert.True(changed > size * size / 25, "Filtering should visibly change the enlarged installed texture.");
    }
}
