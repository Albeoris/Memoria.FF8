using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[CollectionDefinition("GPU rendering", DisableParallelization = true)]
public sealed class GpuRenderingCollection;

internal sealed class GpuTestDevice : IDisposable
{
    private readonly Game game;
    private readonly WindowModeController? windowMode;

    public GpuTestDevice(int multiSampleCount = 0)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run GPU rendering checks on a graphical Unix desktop.");
        if (OperatingSystem.IsMacOS())
        {
            Environment.SetEnvironmentVariable("SDL_VULKAN_LIBRARY", Path.Combine(AppContext.BaseDirectory, "libMoltenVK.dylib"));
        }
        game = new Game { IsFixedTimeStep = false, InactiveSleepTime = TimeSpan.Zero };
        try
        {
            game.Window.Title = "Memoria offscreen rendering validation";
            GraphicsDeviceManager graphics = new(game)
            {
                PreferredBackBufferWidth = 64,
                PreferredBackBufferHeight = 64,
                GraphicsProfile = GraphicsProfile.HiDef,
                PreferredBackBufferFormat = SurfaceFormat.Color,
                PreferredDepthStencilFormat = DepthFormat.Depth24,
                PreferMultiSampling = multiSampleCount > 0,
                SynchronizeWithVerticalRetrace = false
            };
            graphics.PreparingDeviceSettings += (_, settings) =>
            {
                settings.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = GraphicsDeviceSettings.LimitSceneMsaaSamples(multiSampleCount);
            };
            if (OperatingSystem.IsWindows())
            {
                windowMode = WindowModeController.PrepareTransferChild(game.Window, graphics);
            }
            game.SuppressDraw();
            game.RunOneFrame();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public GraphicsDevice Device => game.GraphicsDevice;
    public IGraphicsDeviceService GraphicsService => (IGraphicsDeviceService)game.Services.GetService(typeof(IGraphicsDeviceService))!;

    public RenderTarget2D CreateTarget(int width, int height)
    {
        return new RenderTarget2D(Device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
    }

    public static Color[] Read(RenderTarget2D target)
    {
        target.GraphicsDevice.SetRenderTarget(null);
        Color[] pixels = new Color[target.Width * target.Height];
        target.GetData(pixels);
        return pixels;
    }

    public void Dispose()
    {
        game.Dispose();
        GC.KeepAlive(windowMode);
    }
}
