using Memoria.FF8.TitleScene;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class TitleSceneGraphicsHostTests
{
    [Fact]
    public void FabricRemainsContinuousAcrossRadialCellsAfterTwentyMinutes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run this graphics host check on a graphical Unix desktop.");
        using TitleGame game = new();
        game.Run();
        Assert.InRange(game.MeanRedJump, 0, 20);
    }

    private sealed class TitleGame : Game
    {
        private readonly GraphicsDeviceManager graphics;

        internal TitleGame()
        {
            graphics = new(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180, GraphicsProfile = GraphicsProfile.HiDef, SynchronizeWithVerticalRetrace = false };
            Window.Title = "Memoria title fabric validation";
        }

        internal double MeanRedJump { get; private set; } = double.NaN;

        protected override void Draw(GameTime gameTime)
        {
            const int width = 3400;
            const int height = 1440;
            const double seconds = 1200;
            using TitleSceneRenderer scene = new(GraphicsDevice);
            using RenderTarget2D target = new(GraphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            GraphicsDevice.SetRenderTarget(target);
            scene.Draw(new Rectangle(0, 0, width, height), seconds);
            Color[] pixels = GpuTestDevice.Read(target);

            // Row 23 of the coarsest warp noise forms an arc on each side of the vortex.
            // Sample across the left arc, far enough apart to straddle the surface filter.
            double radius = Math.Exp(23 / 1.7 - TitleSceneAnimation.VortexTravel(seconds)) - 0.018;
            const int firstRow = 80;
            const int endRow = 700;
            int totalJump = 0;
            int totalRed = 0;
            for (int y = firstRow; y < endRow; y++)
            {
                double dy = (y + 0.5 - 0.245 * height) * 1.36;
                double dx = Math.Sqrt(Math.Pow(radius * height, 2) - dy * dy);
                int x = (int)Math.Round(width / 2.0 - 0.035 * height - dx - 0.5);
                int left = pixels[y * width + x - 3].R;
                int right = pixels[y * width + x + 3].R;
                totalJump += Math.Abs(left - right);
                totalRed += left + right;
            }

            Assert.True(totalRed > 40 * (endRow - firstRow), "The sampled arc must include the visible fabric.");
            MeanRedJump = (double)totalJump / (endRow - firstRow);
            Exit();
        }
    }
}
