using Memoria.FF8.TitleScene;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class TitleArtworkGraphicsHostTests
{
    [Fact]
    public void Multisampled_artwork_retains_the_backdrop_and_restores_backbuffer_state()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run this graphics host check on a graphical Unix desktop.");
        using ArtworkGame game = new();
        game.Run();
        Assert.True(game.Completed);
    }

    [Fact]
    public void Localized_wordmark_draws_with_the_existing_artwork_and_switches_back()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Set MEMORIA_FF8_GRAPHICS_HOST_TEST=1 to run this graphics host check on a graphical Unix desktop.");
        using ArtworkGame game = new(checkWordmark: true);
        game.Run();
        Assert.True(game.Completed);
    }

    private sealed class ArtworkGame : Game
    {
        private const string Russian = "ПОСЛЕДНЯЯ ФАНТАЗИЯ VIII";
        private static readonly string?[] Wordmarks = [Russian, null, new string('W', 56), "\U0010FFFF", Russian, Russian];

        private readonly GraphicsDeviceManager graphics;
        private readonly bool checkWordmark;
        private readonly List<Color[]> wordmarkFrames = [];
        private TitleArtworkRenderer? wordmarkArtwork;

        internal ArtworkGame(bool checkWordmark = false)
        {
            this.checkWordmark = checkWordmark;
            graphics = new(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180, GraphicsProfile = GraphicsProfile.HiDef, SynchronizeWithVerticalRetrace = false, PreferMultiSampling = false };
            graphics.PreparingDeviceSettings += (_, settings) => settings.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = 0;
            IsFixedTimeStep = false;
            InactiveSleepTime = TimeSpan.Zero;
            Window.Title = "Memoria title artwork validation";
        }

        internal bool Completed { get; private set; }

        protected override void Draw(GameTime gameTime)
        {
            if (Completed)
            {
                return;
            }
            if (checkWordmark)
            {
                DrawWordmarkFrame();
                return;
            }
            GraphicsDevice.Adapter.QueryRenderTargetFormat(GraphicsProfile.HiDef, SurfaceFormat.Color, DepthFormat.None, 8, out _, out _, out int samples);
            Assert.True(samples > 1, "This graphics check requires a multisampled color target.");
            using TitleArtworkRenderer artwork = new(GraphicsDevice);
            Viewport viewport = new(9, 7, 300, 160);
            Rectangle bounds = new(0, 0, viewport.Width, viewport.Height);
            Color background = new(19, 43, 67, 255);
            Color[] direct = new Color[GraphicsDevice.PresentationParameters.BackBufferWidth * GraphicsDevice.PresentationParameters.BackBufferHeight];
            Color[] multisampled = new Color[direct.Length];
            GraphicsDevice.Clear(background);
            GraphicsDevice.Viewport = viewport;
            artwork.Draw(bounds, 3.25);
            GraphicsDevice.GetBackBufferData(direct);
            GraphicsDevice.Clear(background);
            GraphicsDevice.Viewport = viewport;
            Rectangle scissor = new(11, 12, 270, 140);
            GraphicsDevice.ScissorRectangle = scissor;
            RenderTargetUsage usage = GraphicsDevice.PresentationParameters.RenderTargetUsage;
            BlendState blend = GraphicsDevice.BlendState;
            DepthStencilState depth = GraphicsDevice.DepthStencilState;
            RasterizerState rasterizer = GraphicsDevice.RasterizerState;
            SamplerState sampler = GraphicsDevice.SamplerStates[0];
            artwork.Draw(bounds, 3.25, samples);
            Assert.Equal(viewport, GraphicsDevice.Viewport);
            Assert.Equal(scissor, GraphicsDevice.ScissorRectangle);
            Assert.Equal(usage, GraphicsDevice.PresentationParameters.RenderTargetUsage);
            Assert.Same(blend, GraphicsDevice.BlendState);
            Assert.Same(depth, GraphicsDevice.DepthStencilState);
            Assert.Same(rasterizer, GraphicsDevice.RasterizerState);
            Assert.Same(sampler, GraphicsDevice.SamplerStates[0]);
            Assert.Empty(GraphicsDevice.GetRenderTargets());
            GraphicsDevice.GetBackBufferData(multisampled);
            Assert.Equal(background, multisampled[0]);
            Assert.Equal(background, multisampled[^1]);
            Assert.Equal(background, multisampled[viewport.Y * GraphicsDevice.PresentationParameters.BackBufferWidth + viewport.X]);
            Assert.True(multisampled.Where((pixel, index) => pixel != direct[index]).Any(), "Multisampled triangle edges must differ from the direct single-sample artwork.");
            Assert.True(multisampled.Any(pixel => pixel != background), "The artwork must remain visible over the retained backdrop.");
            Completed = true;
            Exit();
        }

        private void DrawWordmarkFrame()
        {
            // On DX12 a second draw after backbuffer readback can return only the clear color until the next present.
            Rectangle bounds = GraphicsDevice.Viewport.Bounds;
            string? wordmark = Wordmarks[wordmarkFrames.Count];
            if (wordmarkArtwork is null)
            {
                wordmarkArtwork = new TitleArtworkRenderer(GraphicsDevice, wordmark: wordmark);
            }
            else
            {
                wordmarkArtwork.SetWordmark(wordmark);
            }

            GraphicsDevice.Clear(Color.Black);
            wordmarkArtwork.Draw(bounds, 4);
            Color[] pixels = new Color[bounds.Width * bounds.Height];
            GraphicsDevice.GetBackBufferData(pixels);
            int wordmarkStart = bounds.Width * (bounds.Height / 2);
            Assert.Contains(pixels.Take(wordmarkStart), pixel => pixel != Color.Black);
            Assert.Contains(pixels.Skip(wordmarkStart), pixel => pixel != Color.Black);
            wordmarkFrames.Add(pixels);
            if (wordmarkFrames.Count < Wordmarks.Length)
            {
                return;
            }

            Color[] localized = wordmarkFrames[0];
            Color[] original = wordmarkFrames[1];
            Assert.True(original.Take(wordmarkStart).Zip(localized).All(pair =>
                Math.Abs(pair.First.R - pair.Second.R) <= 1 && Math.Abs(pair.First.G - pair.Second.G) <= 1 && Math.Abs(pair.First.B - pair.Second.B) <= 1 && pair.First.A == pair.Second.A));
            Assert.NotEqual(original[wordmarkStart..], localized[wordmarkStart..]);
            Assert.NotEqual(original[wordmarkStart..], wordmarkFrames[2][wordmarkStart..]);
            Assert.Equal(original[wordmarkStart..], wordmarkFrames[3][wordmarkStart..]);
            Assert.Equal(localized[wordmarkStart..], wordmarkFrames[4][wordmarkStart..]);
            Assert.Equal(localized[wordmarkStart..], wordmarkFrames[5][wordmarkStart..]);
            Completed = true;
            Exit();
        }

        protected override void UnloadContent()
        {
            wordmarkArtwork?.Dispose();
            base.UnloadContent();
        }
    }
}
