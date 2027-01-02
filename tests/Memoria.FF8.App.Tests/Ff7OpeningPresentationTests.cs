using System.Diagnostics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7OpeningPresentationTests
{
    [Fact]
    public void TheFirstCancelBypassesEvenAnUnpreparedMovieAndCannotStartAGame()
    {
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, GameInstallation(), "", new(50, 32000), null, audioEnabled: false);
        scene.BeginOpeningCredits();
        scene.Update(new GameTime(), new KeyboardState(Keys.Escape));
        Assert.Null(scene.Error);
        Assert.Equal(Ff7OpeningStage.Complete, scene.OpeningStage);
        Assert.True(scene.IsTitle);
        Assert.Null(scene.Session);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ControllerCancelDrawsTheSelectedTitleAndAcceptsTheNextMenuAction(bool withFf8)
    {
        string? ff8 = withFf8 ? Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") : "";
        Assert.SkipUnless(!withFf8 || Directory.Exists(ff8), "Select installed FFVIII resources.");
        Ff7Installation original = GameInstallation();
        string placeholder = original.GetRequired(Ff7ResourceRole.Window).Path;
        Dictionary<string, string> replacements = new()
        {
            ["menu/buster_00.png"] = placeholder,
            ["menu/btl_win_b_l_01.png"] = original.GetRequired(Ff7ResourceRole.MenuArchive).Path
        };
        Ff7Installation installation = original.WithReplacements(replacements, decodeTexture: path => path == placeholder
            ? new PcTextureImage(4, 3, Enumerable.Repeat(0xFF007766u, 12).ToArray())
            : new PcTextureImage(256, 256, Enumerable.Repeat(0xFFFF00FFu, 256 * 256).ToArray()));
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            using GpuTestDevice device = new();
            using SpriteBatch batch = new(device.Device);
            using RenderTarget2D target = device.CreateTarget(640, 480);
            using Ff7Scene scene = new(device.Device, installation, Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS") ?? "", new(50, 32000), null, audioEnabled: false);
            scene.ConfigureSharedDialogueDefaults(batch, ff8!, directory.FullName);
            bool continued = false;
            scene.ContinueRequested += () => continued = true;
            scene.BeginOpeningCredits();
            scene.Update(new GameTime(), default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, 0));
            scene.Update(new GameTime(), default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.B));
            Assert.Equal(Ff7OpeningStage.Complete, scene.OpeningStage);
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, 640, 480));
            Assert.Null(scene.Error);
            Color[] pixels = GpuTestDevice.Read(target);
            Assert.Equal(new Color(0, 119, 102), pixels[8 * 640 + 8]);
            Assert.Contains(Color.Magenta, pixels);
            Assert.False(continued);
            Tick(scene, 16, Keys.Down);
            Tick(scene, 16, Keys.Enter);
            Assert.True(continued);
            Assert.Null(scene.Session);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void NativeAndReplacedTilesStayWithinTheSameViewportAndConfirmDoesNotLeakIntoNewGame()
    {
        Ff7Installation original = GameInstallation();
        string placeholder = original.GetRequired(Ff7ResourceRole.Window).Path;
        int reads = 0;
        Ff7Installation modified = original.WithReplacements(new Dictionary<string, string> { ["cr/opback_a_00.dds"] = placeholder }, decodeTexture: _ =>
        {
            reads++;
            return new PcTextureImage(512, 512, Enumerable.Repeat(0xFFFF0000u, 512 * 512).ToArray());
        });
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(960, 540);
        Color[] first = Sample(original);
        Assert.Contains(first, pixel => pixel.R + pixel.G + pixel.B > 0);
        Color[] second = Sample(modified);
        Assert.Equal(1, reads);
        Assert.Equal(Color.Red, second[100 * 960 + 150]);
        Assert.NotEqual(first[100 * 960 + 150], second[100 * 960 + 150]);
        Assert.True(first.AsSpan(300 * 960).SequenceEqual(second.AsSpan(300 * 960)));

        Color[] Sample(Ff7Installation installation)
        {
            using Ff7Scene scene = new(device.Device, installation, Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS") ?? "", new(50, 32000), null, audioEnabled: false);
            ReachCredits(scene);
            Assert.True(Draw().All(pixel => pixel == Color.Black));
            scene.SetFocusPaused(true);
            Tick(scene, 5000);
            Assert.True(Draw().All(pixel => pixel == Color.Black));
            scene.SetFocusPaused(false);
            Tick(scene, 7800);
            Color[] pixels = Draw();
            Assert.Equal(Color.Black, pixels[100 * 960 + 119]);
            Assert.Equal(Color.Black, pixels[100 * 960 + 840]);
            Assert.True(pixels.AsSpan().SequenceEqual(Draw()));
            Tick(scene, 16, Keys.Enter);
            Tick(scene, 16, Keys.Enter);
            Assert.True(scene.IsTitle);
            Assert.Equal(Ff7OpeningStage.Complete, scene.OpeningStage);
            Assert.Null(scene.Error);
            return pixels;

            Color[] Draw()
            {
                device.Device.SetRenderTarget(target);
                device.Device.Clear(Color.Magenta);
                scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
                Assert.Null(scene.Error);
                return GpuTestDevice.Read(target);
            }
        }
    }

    [Fact]
    public void PublisherAndExplosionMoviesDecodeAndTheNextLoopOmitsThePublisher()
    {
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(tools), "Select media tools for the startup movies.");
        Ff7Installation installation = GameInstallation();
        Assert.SkipUnless(Ff7MovieResources.FindOpeningMovie(installation, "eidoslogo") is not null, "Select a release with a publisher movie.");
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, tools!, new(50, 32000), null, audioEnabled: false);
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(320, 240);
        scene.BeginOpeningCredits();
        AwaitFrame(Ff7OpeningStage.PublisherMovie);
        Tick(scene, 0, Keys.Enter);
        if (Ff7MovieResources.FindOpeningMovie(installation, "sqlogo") is not null)
        {
            AwaitFrame(Ff7OpeningStage.SquareMovie);
            SkipSquare(scene);
        }
        else
        {
            WaitFor(scene, () => scene.OpeningStage == Ff7OpeningStage.Credits);
        }
        Ff7OpeningCredits resources = Ff7OpeningCredits.Load(installation);
        Tick(scene, resources.ExplosionStartMilliseconds);
        Assert.Equal(Ff7OpeningStage.ExplosionMovie, scene.OpeningStage);
        AwaitFrame(Ff7OpeningStage.ExplosionMovie);
        WaitFor(scene, () => scene.OpeningStage == Ff7OpeningStage.Logo);
        Color[] logo = Draw();
        Assert.Contains(logo, pixel => pixel.R + pixel.G + pixel.B > 0);
        Tick(scene, 4500);
        Color[] caption = Draw();
        Assert.False(logo.AsSpan(200 * 320).SequenceEqual(caption.AsSpan(200 * 320)));
        Tick(scene, resources.LogoDurationMilliseconds - 4500);
        Assert.Equal(Ff7OpeningStage.SquareMovie, scene.OpeningStage);
        SkipSquare(scene);
        Tick(scene, 0, Keys.Escape);
        Assert.Equal(Ff7OpeningStage.Complete, scene.OpeningStage);

        void AwaitFrame(Ff7OpeningStage stage)
        {
            WaitFor(scene, () => scene.OpeningStage == stage && Draw().Any(pixel => pixel.R + pixel.G + pixel.B > 30));
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
            Assert.Null(scene.Error);
            return GpuTestDevice.Read(target);
        }
    }

    private static Ff7Installation GameInstallation()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(root), "Select installed FFVII resources.");
        return Ff7Installation.Discover(root!, "en");
    }

    private static void ReachCredits(Ff7Scene scene)
    {
        scene.BeginOpeningCredits();
        Tick(scene, 0, Keys.Enter);
        SkipSquare(scene);
    }

    private static void SkipSquare(Ff7Scene scene)
    {
        Tick(scene, 0);
        if (scene.OpeningStage == Ff7OpeningStage.SquareMovie)
        {
            Tick(scene, 0, Keys.Enter);
            Tick(scene, 0);
        }
        Assert.Equal(Ff7OpeningStage.Credits, scene.OpeningStage);
    }

    private static void WaitFor(Ff7Scene scene, Func<bool> ready)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(15), $"Waiting for FFVII opening movie in {scene.OpeningStage}.");
            Thread.Sleep(10);
            Tick(scene, 10);
        }
    }

    private static void Tick(Ff7Scene scene, int elapsed, params Keys[] keys)
    {
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(elapsed)), new KeyboardState(keys));
        Assert.Null(scene.Error);
    }
}
