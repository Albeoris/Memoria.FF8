using System.Diagnostics;
using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldSurfaceResetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Device_reset_rebuilds_the_view_while_the_menu_holds_gameplay(bool worldMap)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "A graphical desktop is required.");
        string gameDirectory = TestResources.GameDirectory;
        using GameAssets assets = new(gameDirectory);
        string directory = TestResources.ArtifactDirectory;
        string save = Path.Combine(directory, $"reset-{worldMap}.json");
        using (FileStream destination = File.Create(save))
        {
            GameplaySaveCodec.Write(destination, GameplaySaveSessionLoaderTests.Document(assets, worldMap));
        }
        GameSession session = new(PlayerStateLoader.Load(save, gameDirectory, assets));
        string mods = Directory.CreateDirectory(Path.Combine(directory, "mods")).FullName;
        LaunchOptions options = new()
        {
            GameDirectory = gameDirectory,
            ResourceLanguage = "en",
            MuteAudio = true,
            AchievementsLocalOnly = true,
            Width = 480,
            Height = 360,
            ResolutionSpecified = true,
            StatePath = save,
            SavePath = Path.Combine(directory, "unused.json"),
            SettingsDirectory = Path.Combine(directory, "settings"),
            ModLocations = new(mods, [mods], mods, mods),
            ControlExclusive = true
        };
        HostPhysicalInput input = new(true, () => true, () => default, () => default, () => default);
        using RecreateGame game = new(options, session, inputSource: input);
        game.IsFixedTimeStep = true;
        game.MaxElapsedTime = game.TargetElapsedTime;
        game.RunOneFrame();
        GpuTriangleRenderer renderer = ReadField<GpuTriangleRenderer>(game, "fieldGpu");
        Stopwatch timeout = Stopwatch.StartNew();
        while (!renderer.IsCurrentPresentation(renderer.PresentationVersion))
        {
            Assert.True(timeout.Elapsed < TimeSpan.FromSeconds(15), "The initial scene was not rendered.");
            game.RunOneFrame();
        }
        RenderTarget2D original = renderer.Target;
        MenuController menus = ReadField<MenuController>(game, "gameMenus");
        menus.Open();
        game.RunOneFrame();
        Assert.Same(original, renderer.Target);

        GameWorld world = ReadField<GameWorld>(game, "world");
        long frame = world.Events.Frame;
        game.GraphicsDevice.Reset();
        Assert.True(original.IsDisposed);
        game.RunOneFrame();

        Assert.True(menus.IsOpen);
        Assert.Equal(frame, world.Events.Frame);
        RenderTarget2D recovered = renderer.Target;
        Assert.False(recovered.IsDisposed);
        Assert.Equal(original.Width, recovered.Width);
        Assert.Equal(original.Height, recovered.Height);
        game.RunOneFrame();
        Assert.Same(recovered, renderer.Target);
    }

    private static T ReadField<T>(RecreateGame game, string name)
    {
        return (T)typeof(RecreateGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(game)!;
    }
}
