using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class SettingsModelGpuPreviewTests
{
    [Fact]
    public void BattleModelResolvesRequestedMsaaAtOutputResolution()
    {
        string gameDirectory = TestResources.GameDirectory;
        using GpuTestDevice device = new();
        int samples = GraphicsDeviceSettings.EffectiveSceneMsaaSamples(device.Device, 8);
        Assert.SkipUnless(samples > 1, "This graphics device does not offer a multisampled scene target.");
        using SettingsModelPreviewHost preview = new(device.Device, gameDirectory);
        using RenderTarget2D callerTarget = device.CreateTarget(80, 60);
        using SpriteBatch batch = new(device.Device);
        using Texture2D pixel = new(device.Device, 1, 1);
        using IndexBuffer callerIndices = new(device.Device, IndexElementSize.SixteenBits, 3, BufferUsage.WriteOnly);
        pixel.SetData(new[] { Color.White });
        device.Device.SetRenderTarget(callerTarget);
        device.Device.Clear(Color.Blue);
        Viewport callerViewport = new(3, 5, 65, 50);
        Rectangle callerClip = new(7, 9, 45, 37);
        device.Device.Viewport = callerViewport;
        device.Device.ScissorRectangle = callerClip;
        device.Device.BlendState = BlendState.AlphaBlend;
        device.Device.DepthStencilState = DepthStencilState.None;
        device.Device.Indices = callerIndices;
        batch.Begin();
        batch.Draw(pixel, new Rectangle(0, 0, 4, 4), Color.Red);
        const int width = 1280;
        const int height = 720;
        const float pose = 0.25f;
        RenderTarget2D unfiltered = Capture(preview, SettingsModelKind.BattleSquall, width, height, samples: 0, shadows: false, closeUp: false, pose);
        Assert.Same(callerTarget, Assert.Single(device.Device.GetRenderTargets()).RenderTarget);
        Assert.Equal(callerViewport, device.Device.Viewport);
        Assert.Equal(callerClip, device.Device.ScissorRectangle);
        Assert.Same(BlendState.AlphaBlend, device.Device.BlendState);
        Assert.Same(DepthStencilState.None, device.Device.DepthStencilState);
        Assert.Same(callerIndices, device.Device.Indices);
        Assert.Equal(0, unfiltered.MultiSampleCount);
        Color[] off = Read(unfiltered);
        RenderTarget2D filtered = Capture(preview, SettingsModelKind.BattleSquall, width, height, samples: 8, shadows: false, closeUp: false, pose);
        Assert.Equal(samples, filtered.MultiSampleCount);
        Color[] on = Read(filtered);
        Assert.Same(filtered, Capture(preview, SettingsModelKind.BattleSquall, width, height, samples: 8, shadows: false, closeUp: false, pose));
        AssertOpaqueBattleSilhouette(off, width, height);
        AssertOpaqueBattleSilhouette(on, width, height);
        int changed = off.Zip(on).Count(pixel => pixel.First != pixel.Second);
        Assert.InRange(changed, 50, on.Length / 8);

        Color[] close = Read(Capture(preview, SettingsModelKind.BattleSquall, width, height, samples: 8, shadows: false, closeUp: true, pose));
        Assert.True(close.Count(IsModelColor) > on.Count(IsModelColor), "Closing in should visibly enlarge the original model.");
        batch.Draw(pixel, new Rectangle(10, 0, 4, 4), Color.Lime);
        batch.End();
        device.Device.SetRenderTarget(null);
        Color[] outer = Read(callerTarget);
        Assert.Contains(Color.Red, outer);
        Assert.Contains(Color.Lime, outer);
        Assert.Contains(Color.Blue, outer);
    }

    [Fact]
    public void FieldShadowSettingChangesTheResolvedGroundPixels()
    {
        string gameDirectory = TestResources.GameDirectory;
        using GpuTestDevice device = new();
        using SettingsModelPreviewHost preview = new(device.Device, gameDirectory);
        const int width = 640;
        const int height = 480;
        const float pose = 0.25f;
        Color[] off = Read(Capture(preview, SettingsModelKind.FieldSquall, width, height, samples: 0, shadows: false, closeUp: false, pose));
        Color[] on = Read(Capture(preview, SettingsModelKind.FieldSquall, width, height, samples: 0, shadows: true, closeUp: false, pose));
        Assert.True(off.Zip(on).Count(pixel => pixel.First != pixel.Second) > 20, "The installed field pose must visibly shade the ground when enabled.");
        Assert.Equal(off.Take(width * height / 2), on.Take(width * height / 2));
    }

    private static RenderTarget2D Capture(SettingsModelPreviewHost preview, SettingsModelKind kind, int width, int height, int samples, bool shadows, bool closeUp, float pose)
    {
        RenderTarget2D? result = preview.Render(kind, width, height, samples, shadows, closeUp, pose);
        Assert.NotNull(result);
        Assert.Equal(width, result.Width);
        Assert.Equal(height, result.Height);
        return result;
    }

    private static Color[] Read(RenderTarget2D target)
    {
        Color[] pixels = new Color[target.Width * target.Height];
        target.GetData(pixels);
        return pixels;
    }

    private static void AssertOpaqueBattleSilhouette(Color[] pixels, int width, int height)
    {
        var background = SettingsModelAppearance.Background;
        Assert.Equal(new Color(background.R, background.G, background.B), pixels[0]);
        Assert.DoesNotContain(pixels, pixel => pixel.A != byte.MaxValue);
        Assert.True(pixels.Take(width * height / 3).Count(IsModelColor) > 500, "The fitted model must include the upper body and raised weapon.");
        Assert.True(pixels.Skip(width * height * 2 / 3).Count(IsModelColor) > 500, "The fitted model must include the lower body and legs.");
    }

    private static bool IsModelColor(Color pixel)
    {
        var background = SettingsModelAppearance.Background;
        return Math.Abs(pixel.R - background.R) + Math.Abs(pixel.G - background.G) + Math.Abs(pixel.B - background.B) > 18;
    }
}
