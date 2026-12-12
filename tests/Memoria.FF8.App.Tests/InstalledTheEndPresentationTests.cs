using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class InstalledTheEndPresentationTests(InstalledBattleResourceFixture fixture, ITestOutputHelper output) : IClassFixture<InstalledBattleResourceFixture>
{
    [Theory]
    [InlineData(640, 480)]
    [InlineData(960, 540)]
    public void OriginalTheEndRendersItsStagesContinuesPrivatelyAndReturnsToBattle(int width, int height)
    {
        Run(width, height, true);
    }

    [Theory]
    [InlineData(640, 480)]
    [InlineData(960, 540)]
    public void OriginalTheEndComponentRendersItsStagesContinuesPrivatelyAndReturnsToBattle(int width, int height)
    {
        Run(width, height, false);
    }

    private void Run(int width, int height, bool slots)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory, resources: fixture.Host.Resources);
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: fixture.Host.Resources, sharedAssets: game, modelOverrides: fixture.Host);
        using BattleAssets assets = new(directory, game.Resources, fixture.Host);
        BattleSession battle;
        if (slots)
        {
            BattleDefinition original = NativeBattleTestDefinitions.CreateGuestLimitDefinition(game, assets, 5, 85, out NativeBattleGraphicsDefinition graphics);
            BattleDefinition definition = original with { Combatants = [original.Combatants[0] with { CurrentHp = 1, Level = 100 }, original.Combatants[1]], ActionDefinitions = [assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == 56)] };
            battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
            for (int callback = 0; callback < 1000 && !battle.CanChoosePlayerCommand("party"); callback++)
            {
                battle.Tick();
            }
            Assert.True(battle.CanChoosePlayerCommand("party"));
            BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party");
            bool selectedRoll = false;
            foreach (int hp in new[] { 1, Math.Max(1, caster.MaximumHp / 4), Math.Max(1, caster.MaximumHp / 2) })
            {
                caster.CurrentHp = hp;
                for (int choice = 0; choice < 256 && !selectedRoll; choice++)
                {
                    if (battle.RefreshNativeLimit("party") != 0)
                    {
                        selectedRoll = NativeBattleSlotsContinuationTests.SelectRollAtAuthenticPhase(battle, caster, roll => roll.MagicId == 56);
                    }
                }
                if (selectedRoll)
                {
                    output.WriteLine($"Original Slots admission: level={caster.Level}, HP={caster.CurrentHp}/{caster.MaximumHp}, crisis={battle.GetNativeLimitLevel(caster.Id)}.");
                    break;
                }
            }
            Assert.True(selectedRoll, "The selected native Slots table must admit The End through its own level, crisis and original random cursor.");
            battle.QueueNativePlayerCommand("party", "enemy", 16, 56);
        }
        else
        {
            battle = NativeBattleComponentSourceTests.PrepareComponentSource(world, NativeBattleComponentSourceTests.CreateComponentRequest(85));
        }
        BattleScenePresentation scene = new(assets, battle.ReadDefinition());
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        PixelBounds viewport = ViewportLayout.Fit(320, 240, width, height);
        using IDisposable scope = BattleSceneVisibleArea.Begin(BattleSceneVisibleArea.FromViewport(width, height, viewport.X, viewport.Y, viewport.Width, viewport.Height));
        HashSet<int> stages = [];
        HashSet<int> rendered = [];
        BattleSession? restored = null;
        BattleScenePresentation? restoredScene = null;
        bool selected = false;
        try
        {
            for (int callback = 0; callback < 1400; callback++)
            {
                battle.Tick();
                restored?.Tick();
                if (battle.Presentation!.Graphics.OriginalEffect is not { Binding.Effect: 85 } effect)
                {
                    continue;
                }
                selected = true;
                if (battle.Presentation.Memory.TheEnd85 is { } state)
                {
                    int stage = state.Word(0x25C1C60 + 64);
                    int age = unchecked((short)state.Word(0x25C1C60 + 70));
                    stages.Add(stage);
                    if (stage == 5 && age == 10)
                    {
                        restored = battle.ForkForContinuation();
                        restoredScene = new(assets, restored.ReadDefinition());
                    }
                    if (stage is 3 or 5 or 6 && age == 20 && rendered.Add(stage))
                    {
                        scene.Render(battle, width, height, gpu);
                        var pixels = GpuTestDevice.Read(gpu.Target);
                        Assert.True(pixels.Count(pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0) > width * height / 8);
                        Assert.False(battle.Presentation.UiState.VitalsVisible);
                        foreach (UiTheme theme in new UiTheme[] { new(), new VectorUiTheme() })
                        {
                            BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { });
                            UiView view = hud.BuildView();
                            view.Resize(width, height);
                            BattleUiTests.TestCanvas canvas = new();
                            view.Draw(canvas, theme);
                            Assert.DoesNotContain("Guest", canvas.Texts);
                            Assert.DoesNotContain(canvas.Texts, text => text.Contains('/'));
                        }
                        var scenery = battle.PreparedPresentation!.Primitives.LastCommands.Where(command => command.Command.PilotGeometry is { Identity: { Effect: 85, Bank: 0x25C0F40 }, ScreenSpace: false }).ToArray();
                        Assert.NotEmpty(scenery);
                        foreach (var command in scenery)
                        {
                            NativeBattlePilotVisualGeometry geometry = command.Command.PilotGeometry!;
                            int stride = 1 + ((command.Command.Opcode & 4) != 0 ? 1 : 0) + ((command.Command.Opcode & 16) != 0 ? 1 : 0);
                            int[] cornersX = Enumerable.Range(0, geometry.CornerCount).Select(corner => (int)unchecked((short)command.Command.Words[1 + corner * stride])).ToArray();
                            int[] cornersY = Enumerable.Range(0, geometry.CornerCount).Select(corner => (int)unchecked((short)(command.Command.Words[1 + corner * stride] >> 16))).ToArray();
                            Assert.False(cornersX.Any(x => x < 0) && cornersX.Any(x => x > 2560) && cornersX.All(x => x < 0 || x > 2560) || cornersY.Any(y => y < 0) && cornersY.Any(y => y > 1728) && cornersY.All(y => y < 0 || y > 1728), "An authored sky cap outside both sides of an axis must not obscure the distant scenery.");
                        }
                        if (stage == 5)
                        {
                            Assert.Contains(battle.PreparedPresentation.Primitives.LastCommands, command => command.Command.Opcode == 0x3E && command.Command.PilotGeometry is { ScreenSpace: true, Identity: { Effect: 85, Bank: 0x25BC580 } });
                            int titlePixels = pixels.Where((pixel, index) => index / width > height * 0.7 && index / width < height * 0.9 && index % width > width * 0.55 && index % width < width * 0.9 && pixel.R > 220 && pixel.G > 220 && pixel.B > 220).Count();
                            Assert.True(titlePixels > 200, "The original title must remain visible in the lower scene while the live HUD is hidden.");
                        }
                        output.WriteLine($"stage={stage} age={age} callback={callback} flags={battle.Presentation.Graphics.UiServices!.Flags942:X4}");
                        if (restored is not null)
                        {
                            Assert.Equal(scene.Render(battle, width, height), restoredScene!.Render(restored, width, height));
                        }
                        string? evidence = Environment.GetEnvironmentVariable("MEMORIA_FF8_MOD_EVIDENCE_DIRECTORY");
                        if (!string.IsNullOrEmpty(evidence))
                        {
                            Directory.CreateDirectory(evidence);
                            using FileStream image = File.Create(Path.Combine(evidence, $"the-end-{width}x{height}-stage{stage}.png"));
                            gpu.Target.SaveAsPng(image, width, height);
                        }
                    }
                }
                if (effect.ReturnedDescriptor == 0)
                {
                    Assert.NotNull(restored);
                    Assert.Equal(0u, restored.Presentation!.Graphics.OriginalEffect!.ReturnedDescriptor);
                    Assert.Equal(battle.Presentation.UiState.VitalsVisible, restored.Presentation.UiState.VitalsVisible);
                    Assert.True(battle.Presentation.UiState.VitalsVisible);
                    scene.Render(battle, width, height, gpu);
                    Assert.Contains(GpuTestDevice.Read(gpu.Target), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
                    break;
                }
            }
            Assert.True(selected);
            Assert.Contains(3, rendered);
            Assert.Contains(5, rendered);
            Assert.Contains(6, stages);
            Assert.Equal(0u, battle.Presentation!.Graphics.OriginalEffect!.ReturnedDescriptor);
        }
        finally
        {
            scene.ReleaseBattleContent();
            restoredScene?.ReleaseBattleContent();
        }
    }
}
