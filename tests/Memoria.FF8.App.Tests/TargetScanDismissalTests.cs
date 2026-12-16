using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class TargetScanDismissalTests
{
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void A_single_press_survives_multiple_callbacks_and_is_cleared_on_exit(bool confirm, bool cancel, bool pointer)
    {
        TargetScanDismissal dismissal = new();
        InputFrame press = new() { Confirm = confirm, Cancel = cancel };

        Assert.Equal(0x2040, dismissal.Sample(0x2000, visible: true, exiting: false, press, pointer));
        Assert.Equal(0x2040, dismissal.Sample(0x2000, visible: true, exiting: false, default, false));
        Assert.Equal(0x2000, dismissal.Sample(0x2040, visible: true, exiting: true, default, false));
        Assert.Equal(0x2040, dismissal.Sample(0x2040, visible: false, exiting: false, default, false));
        Assert.Equal(0x2000, dismissal.Sample(0x2040, visible: true, exiting: false, default, false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_button_press_closes_the_installed_scan_viewer(bool confirm)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null && Directory.Exists(directory), "Select the original FFVIII installation.");
        using BattleAssets assets = new(directory!);
        BattleActionDefinition scan = Assert.Single(assets.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.NativeAction is { AttackType: 12, MagicId: 40 });
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory!, GameWorld.CreateColdProcess(directory!).State.NativeBattleMemory);
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory!, field, 338, scan, additionalEnemies: 0);
        BattleSession battle = OpenScan(world, scan);
        TargetScanDismissal dismissal = new();
        InputFrame input = new() { Confirm = confirm, Cancel = !confirm };
        TimeSpan callback = TimeSpan.FromTicks((TimeSpan.TicksPerSecond + 29) / 30);

        bool exitObserved = false;
        for (int frame = 0; frame < 60; frame++)
        {
            bool visible = Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan) is not null;
            bool exiting = battle.Presentation?.Memory?.Scan?.Presentation.Exit269CE2C is > 0;
            exitObserved |= exiting;
            if (!visible && exitObserved)
            {
                break;
            }
            battle.PublishNativeScanMappedButtons(dismissal.Sample(0, visible, exiting, input, false));
            battle.AdvanceNativeGraphicsPresentation(callback, TimeSpan.Zero);
            input = default;
        }

        Assert.True(exitObserved);
        Assert.Null(Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan));
    }

    [Theory]
    [InlineData(640, 480, false)]
    [InlineData(1280, 720, true)]
    public void F1_toggles_speed_while_the_scan_viewer_stays_open(int width, int height, bool fieldEncounter)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string gameDirectory = TestResources.GameDirectory;
        using BattleAssets assets = new(gameDirectory);
        int formation = 338;
        int modelId = 53;
        if (fieldEncounter)
        {
            modelId = assets.EnemyModelIds.First(id => assets.ReadEnemyName(id).Contains("Anacondaur", StringComparison.OrdinalIgnoreCase));
            formation = Enumerable.Range(0, 1024).First(id => assets.LoadEncounter(id).Enemies.Any(enemy => enemy.ModelId == modelId));
            TestContext.Current.TestOutputHelper!.WriteLine($"Selected original Anacondaur model {modelId}, formation {formation}.");
        }
        BattleActionDefinition scan = Assert.Single(assets.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.NativeAction is { AttackType: 12, MagicId: 40 });
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-scan-speed-");
        try
        {
            string mods = Directory.CreateDirectory(Path.Combine(directory.FullName, "mods")).FullName;
            File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1\n");
            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = width,
                Height = height,
                ResolutionSpecified = true,
                SettingsDirectory = directory.FullName,
                ModLocations = new(mods, [mods], mods, mods),
                SavePath = Path.Combine(directory.FullName, "unused.json")
            };
            using GameResourceHost selected = GameResourceHost.OpenForPlayerLoad(options);
            GameState field = ExpandedBattleEffectMatrixTests.PrepareField(gameDirectory, selected.CreateColdSession().State.NativeBattleMemory, selected.Resources);
            using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(gameDirectory, field, checked((ushort)formation), scan, additionalEnemies: 0, selectedResources: selected.Resources);
            BattleSession battle = OpenScan(world, scan, modelId);
            using RecreateGame game = new(options, new GameSession(field));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            KeyboardState keys = default;
            typeof(RecreateGame).GetField("physicalInput", flags)!.SetValue(game, new HostPhysicalInput(true, () => true, () => keys, () => default, () => default));
            game.RunOneFrame();
            typeof(RecreateGame).GetMethod("EndStartup", flags)!.Invoke(game, null);
            typeof(RecreateGame).GetField("debugBattle", flags)!.SetValue(game, battle);
            game.RunOneFrame();
            System.Diagnostics.Stopwatch preparation = System.Diagnostics.Stopwatch.StartNew();
            while (typeof(RecreateGame).GetField("targetScanRenderer", flags)!.GetValue(game) is null && preparation.Elapsed < TimeSpan.FromMinutes(2))
            {
                TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
                game.RunOneFrame();
            }
            Assert.True(ReferenceEquals(battle, typeof(RecreateGame).GetField("presentedBattle", flags)!.GetValue(game)));
            Assert.NotNull(Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan));
            GpuTriangleRenderer scanRenderer = Assert.IsType<GpuTriangleRenderer>(typeof(RecreateGame).GetField("targetScanRenderer", flags)!.GetValue(game));
            Microsoft.Xna.Framework.Color[] modelPixels = new Microsoft.Xna.Framework.Color[scanRenderer.Target.Width * scanRenderer.Target.Height];
            scanRenderer.Target.GetData(modelPixels);
            NativeBattlePreparedScanActor observedActor = Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan)!;
            BattleScanDrops observedDrops = Assert.IsType<BattleScanDrops>(observedActor.Drops);
            Assert.Equal(3, observedDrops.Bands.Length);
            Assert.All(observedDrops.Bands, band =>
            {
                Assert.NotEmpty(band.Entries);
                Assert.All(band.Entries, entry => Assert.Null(entry.KnownName));
            });
            Assert.Contains(modelPixels, pixel => pixel.A > 0);
            GameplayClock clock = (GameplayClock)typeof(RecreateGame).GetField("gameplayClock", flags)!.GetValue(game)!;

            Assert.Equal(1, clock.SpeedMultiplier);
            keys = new(Keys.F1);
            AwaitUpdate();
            Assert.Equal(3, clock.SpeedMultiplier);
            game.RunOneFrame();
            Assert.Equal(3, clock.SpeedMultiplier);
            keys = default;
            AwaitUpdate();
            keys = new(Keys.F1);
            AwaitUpdate();
            Assert.Equal(1, clock.SpeedMultiplier);
            Assert.NotNull(Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan));

            NativeBattleGraphicsModel beforeRotation = Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan)!.Model!;
            Hold(0x8000);
            Assert.NotEqual(beforeRotation.Rotation14, Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan)!.Model!.Rotation14);
            game.RunOneFrame();
            uint beforeZoom = Viewer().ReadDword(0x30);
            Hold(0x4004);
            Assert.True(Viewer().ReadDword(0x30) > beforeZoom);
            game.RunOneFrame();

            keys = new(Keys.Escape);
            AwaitUpdate();
            keys = default;
            for (int callback = 0; callback < 120 && Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan) is not null; callback++)
            {
                game.RunOneFrame();
            }
            Assert.Null(Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan));
            for (int callback = 0; callback < 240 && battle.ActiveAction is not null; callback++)
            {
                battle.Tick();
            }
            Assert.Null(battle.ActiveAction);
            BattleHudController hud = (BattleHudController)typeof(RecreateGame).GetField("battleHud", flags)!.GetValue(game)!;
            battle.Combatants.First(actor => actor.IsPlayer).Atb = BattleSession.AtbMaximum;
            hud.Navigate(MenuInput.Left);
            hud.Navigate(MenuInput.Confirm);
            BattleCombatant known = battle.Combatants.First(actor => !actor.IsPlayer && actor.ModelId == modelId);
            hud.SelectTarget(known.Id, confirm: true);
            Assert.Same(known, hud.KnownScanTarget);
            BattleScanDrops rescanned = Assert.IsType<BattleScanDrops>(battle.ReadKnownEnemyScan(known)!.Drops);
            Assert.Equal(observedDrops.Bands.SelectMany(band => band.Entries), rescanned.Bands.SelectMany(band => band.Entries));
            game.RunOneFrame();
            Assert.NotNull(typeof(RecreateGame).GetField("targetScanRenderer", flags)!.GetValue(game));
            hud.Navigate(MenuInput.Cancel);
            Assert.Null(hud.KnownScanTarget);
            MenuController menus = (MenuController)typeof(RecreateGame).GetField("gameMenus", flags)!.GetValue(game)!;
            menus.Open("tutorial");
            menus.SelectEntry("tutorial", "category-6");
            menus.Navigate(MenuInput.Confirm);
            menus.SelectEntry(menus.ScreenId, "information-2");
            Assert.True(menus.IsOpen);

            NativeBattleModulePoolTask Viewer() => battle.Presentation!.Graphics.OriginalEffect!.Pools.SelectMany(pool => pool.Slots).Single(task => (task.Flags & 1) != 0 && task.Callback == 0x84F860);
            void AwaitUpdate()
            {
                long? callbacks = battle.NativeHostCallbacks;
                System.Diagnostics.Stopwatch wait = System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    game.RunOneFrame();
                }
                while (battle.NativeHostCallbacks == callbacks && wait.Elapsed < TimeSpan.FromSeconds(5));
                Assert.NotEqual(callbacks, battle.NativeHostCallbacks);
            }
            void Hold(ushort buttons)
            {
                battle.PublishNativeScanMappedButtons(buttons);
                for (int callback = 0; callback < 8; callback++)
                {
                    battle.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
                }
                battle.PublishNativeScanMappedButtons(0);
            }

        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static BattleSession OpenScan(GameWorld world, BattleActionDefinition scan, int modelId = 53)
    {
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.Id == "party-10");
        BattleCombatant target = battle.Combatants.First(actor => !actor.IsPlayer && actor.ModelId == modelId);
        for (int frame = 0; frame < 480 && !battle.NativeEntryReady; frame++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        caster.Atb = BattleSession.AtbMaximum;
        battle.QueueAction(caster.Id, target.Id, BattleAbility.Magic, scan.Id);
        for (int frame = 0; frame < 480 && Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan) is null; frame++)
        {
            battle.Tick();
        }
        Assert.True(Ff8TargetScan.VisibleActor(battle.PreparedPresentation?.Scan) is not null, $"Scan reached callback {battle.NativeHostCallbacks}, actor {battle.PreparedPresentation?.Scan?.Actor?.Name}, input ready {battle.CanQueueNativeScanInput}.");
        return battle;
    }
}
