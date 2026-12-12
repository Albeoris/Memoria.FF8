using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class InstalledCardCommandTests(InstalledBattleResourceFixture fixture, ITestOutputHelper output) : IClassFixture<InstalledBattleResourceFixture>
{
    [Fact]
    public void OrdinaryCardCommandRendersContinuesAndReturnsToBattle()
    {
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, selectedResources: fixture.Host.Resources);
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 87, requireMaximumParty: false, allies: 3, additionalEnemies: 0, selectedResources: fixture.Host.Resources, prepareVitals: vitals =>
        {
            int command = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(29);
            Assert.True(command >= 0);
            NativeCharacterVital[] records = vitals.Records.ToArray();
            records[0] = records[0] with { Junction = records[0].Junction with { Commands = checked((uint)(20 + command)) } };
            return vitals with { Records = records };
        });
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(true);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "party-0");
        caster.Atb = BattleSession.AtbMaximum;
        for (int callback = 0; callback < 1200 && !battle.CanChoosePlayerCommand(caster.Id); callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(battle.CanChoosePlayerCommand(caster.Id));
        BattleCombatant target = battle.Combatants.First(actor => !actor.IsPlayer && actor.NativeSpecial is { CommonCard: < 255 });
        target.CurrentHp = 1;
        NativeCardInventory cardsBefore = battle.Capture().NativeCards!;
        int originalCards = Enumerable.Range(0, NativeCardInventory.CardCount).Sum(id => Math.Max(0, cardsBefore.AvailableCount(id)));
        BattleHudController hud = new(battle, battle.QueueAttack, () => Assert.Fail("Unexpected debug selection."), () => battle.AdvanceTurn(), execute: input => GameWorld.ExecuteBattleCommand(battle, input));
        hud.SelectParty(caster.Id);
        int commandIndex = hud.Commands.ToList().IndexOf(BattleAbility.NativeCommand);
        Assert.InRange(commandIndex, 0, hud.Commands.Count - 1);
        hud.Choose(commandIndex);
        Assert.True(hud.SelectingTarget);
        hud.SelectTarget(target.Id, false);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(caster.IsBusy);
        using BattleAssets assets = new(directory, fixture.Host.Resources, fixture.Host);
        BattleScenePresentation scene = new(assets, battle.ReadDefinition());
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        bool entered = false;
        bool rendered = false;
        BattleSession? restored = null;
        for (int callback = 0; callback < 4096 && (caster.IsBusy || battle.Presentation!.HasActiveAction); callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            restored?.Tick();
            if (battle.Presentation!.Graphics.OriginalEffect is not { RequestedEffect: 182, ReturnedDescriptor: > 0 })
            {
                continue;
            }
            entered = true;
            if (restored is null)
            {
                restored = battle.ForkForContinuation();
            }
            if (!rendered && battle.PreparedPresentation!.Primitives.LastCommands.Any(command => command.Command.PilotGeometry?.Identity.Effect == 182))
            {
                scene.Render(battle, 640, 480, gpu);
                Assert.Contains(GpuTestDevice.Read(gpu.Target), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
                rendered = true;
            }
        }
        Assert.True(entered);
        Assert.True(rendered);
        Assert.NotNull(restored);
        Assert.False(caster.IsBusy);
        Assert.False(battle.Presentation!.HasActiveAction);
        Assert.Equal(0u, battle.Presentation.Graphics.OriginalEffect!.ReturnedDescriptor);
        Assert.Equal(battle.Combatants.Select(actor => actor.CurrentHp), restored.Combatants.Select(actor => actor.CurrentHp));
        NativeCardInventory cardsAfter = battle.Capture().NativeCards!;
        Assert.Equal(cardsAfter.Cards, restored.Capture().NativeCards!.Cards);
        Assert.Equal(0, target.CurrentHp);
        Assert.Equal(originalCards + 1, Enumerable.Range(0, NativeCardInventory.CardCount).Sum(id => Math.Max(0, cardsAfter.AvailableCount(id))));
        int acquiredCard = Assert.Single(Enumerable.Range(0, NativeCardInventory.CardCount), id => cardsAfter.AvailableCount(id) > cardsBefore.AvailableCount(id));
        Assert.Contains(acquiredCard, new[] { (int)target.NativeSpecial!.CommonCard, target.NativeSpecial.RareCard });
        Assert.Contains(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == caster.Id);
        scene.Render(battle, 640, 480, gpu);
        output.WriteLine($"Ordinary Card command completed effect 182 against model {target.ModelId}; card {acquiredCard} gained once, target removed, native cards and continuation agree.");
    }
}
