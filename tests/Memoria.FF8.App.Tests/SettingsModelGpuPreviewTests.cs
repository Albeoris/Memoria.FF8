using Memoria.FF7.Resources;
using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class SettingsModelGpuPreviewTests
{
    [Fact]
    public void BattleModelResolvesRequestedMsaaAtOutputResolution()
    {
        string gameDirectory = TestResources.GameDirectory;
        using GpuTestDevice device = new();
        using SettingsModelPreviewHost preview = new(device.Device, gameDirectory);
        VerifyBattleModel(device, preview, SettingsModelKind.BattleSquall);
    }

    [Fact]
    public void Ff7BattleModelResolvesRequestedMsaaWithoutFf8()
    {
        Ff7Installation installation = SelectedFf7Installation();
        using GpuTestDevice device = new();
        using SettingsModelPreviewHost preview = new(device.Device, installation);
        Assert.False(preview.IsAvailable(SettingsModelKind.BattleSquall));
        Assert.False(preview.IsAvailable(SettingsModelKind.FieldSquall));
        VerifyBattleModel(device, preview, SettingsModelKind.BattleCloud);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ff7TitlePreviewUsesItsOwnInstallationOnASharedCanvas(bool withFf8)
    {
        Ff7Installation installation = SelectedFf7Installation();
        string directory = withFf8 ? TestResources.GameDirectory : string.Empty;
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Texture2D pixel = new(device.Device, 1, 1);
        using SystemTextRenderer text = new(device.Device);
        using MonoGameUiCanvas canvas = new(device.Device, batch, pixel, text, directory);
        using Ff7Scene scene = new(device.Device, installation, string.Empty, new(50, 32000), null, audioEnabled: false);
        MenuController ff8 = new();
        canvas.ConnectSettingsModel(ff8);
        scene.ConfigureDialoguePresentation(() => new UiPreferences(), text, canvas);
        GameTime tick = new(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60));
        foreach (Keys key in new[] { Keys.Down, Keys.Down, Keys.X })
        {
            scene.Update(tick, default);
            scene.Update(tick, new KeyboardState(key));
        }
        Assert.Null(scene.Error);
        MenuController ff7 = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        ff7.Push("config-graphics");
        ff7.SelectEntry("config-graphics", "Anti-aliasing");
        ff7.BuildView();
        ff7.Navigate(MenuInput.Alternate);
        Assert.True(ff7.IsSettingsModalOpen);
        Assert.NotNull(ff7.IsSettingsModelAvailable);
        Assert.NotNull(ff8.IsSettingsModelAvailable);
        Assert.True(ff7.IsSettingsModelAvailable(SettingsModelKind.BattleCloud));
        Assert.False(ff7.IsSettingsModelAvailable(SettingsModelKind.BattleSquall));
        Assert.Equal(withFf8, ff8.IsSettingsModelAvailable(SettingsModelKind.BattleSquall));
        Assert.False(ff8.IsSettingsModelAvailable(SettingsModelKind.BattleCloud));
        Assert.True(ff7.IsSettingsModelAvailable(SettingsModelKind.BattleCloud));
    }

    private static Ff7Installation SelectedFf7Installation()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select original FFVII presentation resources.");
        return Ff7Installation.Discover(directory!);
    }

    private static void VerifyBattleModel(GpuTestDevice device, SettingsModelPreviewHost preview, SettingsModelKind kind)
    {
        int samples = GraphicsDeviceSettings.EffectiveSceneMsaaSamples(device.Device, 8);
        Assert.SkipUnless(samples > 1, "This graphics device does not offer a multisampled scene target.");
        using RenderTarget2D reference = new(device.Device, 1, 1, false, SurfaceFormat.Color, DepthFormat.Depth24, samples, RenderTargetUsage.PreserveContents);
        using RenderTarget2D callerTarget = device.CreateTarget(80, 60);
        using SpriteBatch batch = new(device.Device);
        using Texture2D pixel = new(device.Device, 1, 1);
        using IndexBuffer callerIndices = new(device.Device, IndexElementSize.SixteenBits, 3, BufferUsage.WriteOnly);
        using RasterizerState callerRasterizer = new() { CullMode = CullMode.None, ScissorTestEnable = true };
        pixel.SetData(new[] { Color.White });
        Viewport callerViewport = new(3, 5, 65, 50);
        Rectangle callerClip = new(7, 9, 45, 37);
        const int width = 1280;
        const int height = 720;
        const float pose = 0.25f;
        RenderTarget2D unfiltered = CaptureInBatch(0);
        Assert.Equal(0, preview.TargetSampleRequest);
        Assert.Equal(0, unfiltered.MultiSampleCount);
        Color[] off = Read(unfiltered);
        RenderTarget2D filtered = CaptureInBatch(8);
        // MonoGame can report four samples for a native eight-sample Direct3D 12 target.
        Assert.Equal(samples, preview.TargetSampleRequest);
        Assert.Equal(reference.MultiSampleCount, filtered.MultiSampleCount);
        Color[] on = Read(filtered);
        Assert.Same(filtered, CaptureInBatch(8));
        AssertOpaqueBattleSilhouette(off, width, height);
        AssertOpaqueBattleSilhouette(on, width, height);
        int changed = off.Zip(on).Count(pixel => pixel.First != pixel.Second);
        Assert.InRange(changed, 50, on.Length / 8);
        if (samples == 8)
        {
            RenderTarget2D four = CaptureInBatch(4);
            Assert.Equal(4, preview.TargetSampleRequest);
            Assert.NotSame(filtered, four);
            Assert.InRange(Read(four).Zip(on).Count(pixel => pixel.First != pixel.Second), 50, on.Length / 8);
        }

        Color[] close = Read(CaptureInBatch(8, closeUp: true));
        Assert.Equal(samples, preview.TargetSampleRequest);
        Assert.True(close.Count(IsModelColor) > on.Count(IsModelColor), "Closing in should visibly enlarge the original model.");

        RenderTarget2D CaptureInBatch(int requestedSamples, bool closeUp = false)
        {
            device.Device.SetRenderTarget(callerTarget);
            device.Device.Clear(Color.Blue);
            device.Device.Viewport = callerViewport;
            device.Device.ScissorRectangle = callerClip;
            device.Device.BlendState = BlendState.AlphaBlend;
            device.Device.DepthStencilState = DepthStencilState.None;
            device.Device.RasterizerState = callerRasterizer;
            device.Device.Indices = callerIndices;
            batch.Begin(rasterizerState: callerRasterizer);
            batch.Draw(pixel, new Rectangle(12, 12, 4, 4), Color.Red);
            batch.Draw(pixel, new Rectangle(0, 0, 4, 4), Color.Yellow);
            RenderTarget2D model = Capture(preview, kind, width, height, requestedSamples, shadows: false, closeUp, pose);
            Assert.Same(callerTarget, Assert.Single(device.Device.GetRenderTargets()).RenderTarget);
            Assert.Equal(callerViewport, device.Device.Viewport);
            Assert.Equal(callerClip, device.Device.ScissorRectangle);
            Assert.Same(BlendState.AlphaBlend, device.Device.BlendState);
            Assert.Same(DepthStencilState.None, device.Device.DepthStencilState);
            Assert.Same(callerRasterizer, device.Device.RasterizerState);
            Assert.Same(callerIndices, device.Device.Indices);
            batch.Draw(model, new Rectangle(12, 21, 30, 16), Color.White);
            batch.Draw(pixel, new Rectangle(24, 12, 4, 4), Color.Lime);
            batch.Draw(pixel, new Rectangle(10, 0, 4, 4), Color.Magenta);
            batch.End();
            device.Device.SetRenderTarget(null);

            // Readback can interrupt a pending Direct3D 12 batch. Submit the menu before inspecting either target.
            Color[] outer = Read(callerTarget);
            var background = SettingsModelAppearance.Background;
            Assert.Contains(new Color(background.R, background.G, background.B), outer);
            Assert.Contains(Color.Red, outer);
            Assert.Contains(Color.Lime, outer);
            Assert.Contains(Color.Blue, outer);
            Assert.DoesNotContain(Color.Yellow, outer);
            Assert.DoesNotContain(Color.Magenta, outer);
            return model;
        }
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
