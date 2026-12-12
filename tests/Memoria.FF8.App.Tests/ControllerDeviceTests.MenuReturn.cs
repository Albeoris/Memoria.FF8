using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Platform;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SDL3;

namespace Memoria.FF8.App.Tests;

public sealed partial class ControllerDeviceTests
{
    [Theory]
    [InlineData(false, MenuPresentation.Classic, .4f)]
    [InlineData(false, MenuPresentation.Vector, 1f)]
    [InlineData(true, MenuPresentation.Classic, .4f)]
    [InlineData(true, MenuPresentation.Vector, 1f)]
    public void HeldSdlStickResumesOnTheFirstPlayableFieldOrWorldUpdate(bool worldMap, MenuPresentation presentation, float radius)
    {
        VerifyMenuReturn(worldMap, presentation, radius, requireDemaster: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MountedContinuousStickReturnsToFieldOrWorld(bool worldMap)
    {
        VerifyMenuReturn(worldMap, MenuPresentation.Vector, 1, requireDemaster: true);
    }

    private static void VerifyMenuReturn(bool worldMap, MenuPresentation presentation, float radius, bool requireDemaster)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Select an installed-game graphics host to exercise menu return.");
        using SdlSession sdl = new();
        using VirtualGamepad pad = new("PS5");
        using ControllerDevice device = new();
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture resources = new(directory, ApplicationInstallation.DataDirectory);
        Assert.SkipUnless(!requireDemaster || resources.HasInstalledDemaster, "Select installed Demaster resources.");
        using GameAssets assets = new(directory, resources: resources.Host.Resources, modelOverrides: resources.Host);
        GameplaySaveComponentDocument initial = worldMap ? GameplaySaveFieldPartyResumeTests.ThreePartyDocument(assets) : OpenFieldDocument(assets);
        GameSession session = new(GameplaySaveSessionLoader.Restore(initial, directory, assets));
        if (worldMap)
        {
            session.Restore(session.State with { Scene = SceneKind.WorldMap, EventState = null, WorldArrival = new WorldTransition(0, 0, 0), WorldEntryMemory = session.State.WorldEntryMemory!.WriteBytes(256, 2, 17) });
            using WorldMapScene initialization = new(session, directory, resources: resources.Host.Resources, modelOverrides: resources.Host);
        }
        DirectoryInfo settings = Directory.CreateTempSubdirectory("memoria-menu-stick-");
        SynchronizationContext? context = SynchronizationContext.Current;
        try
        {
            LaunchOptions options = new()
            {
                GameDirectory = directory,
                InitialState = session.State,
                MuteAudio = true,
                AchievementsLocalOnly = true,
                SettingsDirectory = settings.FullName,
                IsolatedMods = true,
                ModsDirectory = resources.ModLocations.Primary,
                ModLocations = resources.ModLocations,
                SavePath = Path.Combine(settings.FullName, "unused.sav")
            };
            KeyboardState keys = default;
            HostPhysicalInput source = new(true, () => true, () => keys, device.Read, () => default);
            using RecreateGame host = new(options, session, inputSource: source);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            host.RunOneFrame();
            GameResourceHost runningResources = Assert.IsType<GameResourceHost>(typeof(RecreateGame).GetField("resourceHost", flags)!.GetValue(host));
            Assert.Equal(resources.Host.Mods.Catalog.Packages.Select(package => (package.Id, package.Status)).OrderBy(package => package.Id), runningResources.Mods.Catalog.Packages.Select(package => (package.Id, package.Status)).OrderBy(package => package.Id));
            host.SetWindowActive(true);
            typeof(RecreateGame).GetField("uiPreferences", flags)!.SetValue(host, new UiPreferences { MenuPresentation = presentation });
            MethodInfo update = typeof(RecreateGame).GetMethod("Update", flags)!;
            TimeSpan total = TimeSpan.Zero;
            TimeSpan step = TimeSpan.FromSeconds(1d / EventEngine.SimulationFps);
            void Frame(params Keys[] pressed)
            {
                keys = new KeyboardState(pressed);
                total += step;
                update.Invoke(host, [new GameTime(total, step)]);
                Assert.False((bool)typeof(RecreateGame).GetField("fieldFaulted", flags)!.GetValue(host)!, (string?)typeof(RecreateGame).GetField("error", flags)!.GetValue(host));
            }
            for (int tick = 0; tick < 25; tick++)
            {
                Frame();
            }
            GameWorld world = Assert.IsType<GameWorld>(typeof(RecreateGame).GetField("world", flags)!.GetValue(host));
            if (!worldMap)
            {
                session.SetFieldFade(session.FieldFade!.ResetPhysicalForLoader());
                for (int tick = 0; tick < 12; tick++)
                {
                    Frame();
                }
                Assert.True(world.Events.CanOpenFieldMenu);
            }
            MenuController menu = Assert.IsType<MenuController>(typeof(RecreateGame).GetField("gameMenus", flags)!.GetValue(host));
            NativePlayerMovementQuery? groundTruthQuery = null;
            NativePlayerMovementResult? groundTruthResult = null;
            var originalResolver = worldMap ? null : world.Events.ResolveNativePlayerMovement;
            if (originalResolver is not null)
            {
                world.Events.ResolveNativePlayerMovement = query =>
                {
                    groundTruthQuery = query;
                    groundTruthResult = originalResolver(query);
                    return groundTruthResult;
                };
            }
            pad.Axis(SDL.GamepadAxis.LeftX, (short)(-radius * .9486833f * short.MaxValue));
            pad.Axis(SDL.GamepadAxis.LeftY, (short)(radius * .3162278f * short.MaxValue));
            pad.Axis(SDL.GamepadAxis.RightX, 12000);
            Vector3 neutral = worldMap ? new(session.State.World!.X, session.State.World.NativeHeight, session.State.World.Z) : new(world.Events.PlayerActor!.X, world.Events.PlayerActor.Y, world.Events.PlayerActor.Z);
            Frame();
            Vector3 groundTruth = worldMap ? new(session.State.World!.X, session.State.World.NativeHeight, session.State.World.Z) : new(world.Events.PlayerActor!.X, world.Events.PlayerActor.Y, world.Events.PlayerActor.Z);
            Assert.NotEqual(neutral, groundTruth);
            if (!worldMap)
            {
                world.Events.ResolveNativePlayerMovement = originalResolver;
                Assert.NotNull(groundTruthQuery);
                Assert.NotNull(groundTruthResult);
                Console.WriteLine($"Field neutral movement: direction={groundTruthQuery.Direction} speed={groundTruthQuery.Speed} attempts={groundTruthResult.Proposals.Count} accepted={groundTruthResult.Accepted}");
                Assert.Single(groundTruthResult.Proposals);
            }
            Frame(Keys.V);
            for (int tick = 0; tick < 32; tick++)
            {
                Frame();
            }
            Assert.True(menu.IsOpen);
            Frame(Keys.C);
            Assert.NotNull(typeof(RecreateGame).GetField("playerMenuTransition", flags)!.GetValue(host));
            GameState paused = session.State;
            for (int tick = 0; tick < 40 && typeof(RecreateGame).GetField("playerMenuTransition", flags)!.GetValue(host) is not null; tick++)
            {
                Frame();
            }
            Assert.Null(typeof(RecreateGame).GetField("playerMenuTransition", flags)!.GetValue(host));
            Assert.False(menu.IsOpen);
            Assert.Same(paused, session.State);
            long before = worldMap ? session.State.World!.Frame : world.Events.Frame;
            Vector3 position = worldMap ? new(session.State.World!.X, session.State.World.NativeHeight, session.State.World.Z) : new(world.Events.PlayerActor!.X, world.Events.PlayerActor.Y, world.Events.PlayerActor.Z);
            List<(NativePlayerMovementQuery Query, NativePlayerMovementResult? Result)> movement = [];
            if (!worldMap)
            {
                var resolve = world.Events.ResolveNativePlayerMovement!;
                world.Events.ResolveNativePlayerMovement = query =>
                {
                    NativePlayerMovementResult? result = resolve(query);
                    movement.Add((query, result));
                    return result;
                };
            }
            Frame();
            KeyboardInput input = Assert.IsType<KeyboardInput>(typeof(RecreateGame).GetField("keyboard", flags)!.GetValue(host));
            Assert.Equal(0, input.HeldControlButtons & 0xF0);
            Assert.False((bool)typeof(RecreateGame).GetField("drainUiButtons", flags)!.GetValue(host)!);
            Assert.True((worldMap ? session.State.World!.Frame : world.Events.Frame) > before);
            Vector3 moved = worldMap ? new(session.State.World!.X, session.State.World.NativeHeight, session.State.World.Z) : new(world.Events.PlayerActor!.X, world.Events.PlayerActor.Y, world.Events.PlayerActor.Z);
            if (worldMap)
            {
                Assert.NotEqual(position, moved);
            }
            else
            {
                Assert.NotEqual(position, moved);
                Assert.NotEmpty(movement);
                Console.WriteLine($"Field resumed movement: direction={movement[^1].Query.Direction} speed={movement[^1].Query.Speed} attempts={movement[^1].Result?.Proposals.Count} accepted={movement[^1].Result?.Accepted}");
                Assert.All(movement, sample => Assert.Equal(radius < .5f ? 2696 : 7929, sample.Query.Speed));
                Assert.All(movement, sample => Assert.Equal(groundTruthQuery!.Direction, sample.Query.Direction));
                NativePlayerMovementResult result = Assert.IsType<NativePlayerMovementResult>(movement[^1].Result);
                Assert.Equal(new Vector3(result.FixedX / 4096f, result.FixedY / 4096f, result.FixedZ / 4096f), moved);
                Assert.Equal(radius < .5f ? 2696 : 7929, world.Events.PlayerActor!.MovementSpeed);
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
            settings.Delete(recursive: true);
        }
    }

    private static GameplaySaveComponentDocument OpenFieldDocument(GameAssets assets)
    {
        FieldAssets field = assets.LoadField(165);
        var selected = field.Walkmesh.Triangles.Select((triangle, index) => new { Triangle = triangle, Index = index, Center = (triangle.A + triangle.B + triangle.C) / 3 }).Where(entry => entry.Triangle.A.Z == entry.Triangle.B.Z && entry.Triangle.A.Z == entry.Triangle.C.Z && Math.Abs(entry.Center.Z - 567) < 32 && Math.Abs(entry.Center.X + 700) < 2000 && Math.Abs(entry.Center.Y + 8593) < 2000).OrderByDescending(entry => Math.Abs((entry.Triangle.B.X - entry.Triangle.A.X) * (entry.Triangle.C.Y - entry.Triangle.A.Y) - (entry.Triangle.B.Y - entry.Triangle.A.Y) * (entry.Triangle.C.X - entry.Triangle.A.X))).First();
        FieldTransition arrival = new(165, (short)selected.Center.X, (short)selected.Center.Y, selected.Index, 128);
        return GameplaySaveSessionLoaderTests.Document(assets, false, arrival);
    }
}
