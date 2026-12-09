using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleAssistTests
{
    [Theory]
    [InlineData(BattleAtbMode.Normal)]
    [InlineData(BattleAtbMode.TurnBased)]
    public void RemasteredRefillsLivingPartyAndForcesLimitsAcrossNativeContinuation(BattleAtbMode mode)
    {
        string directory = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory);
        world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { BattleAssist = BattleAssistMode.Remastered });
        DiagnosticCharacterPreparation squall = new(0, 0, [], [0]) { HitPoints = 50 };
        DiagnosticCharacterPreparation zell = new(1, 1, [], [1]) { HitPoints = 50 };
        BattleSession battle = world.StartDiagnosticBattle(new(89, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            AtbMode = mode,
            Fixture = new([new(0, true), new(1, true)], [squall, zell], true) { CombatParty = [0, 1, 255] }
        });
        Assert.Equal(BattleAssistMode.Remastered, battle.ReadDefinition().BattleAssist);
        for (int tick = 0; tick < 600 && battle.ReadyPlayerCommandOrder.Count < 2; tick++)
        {
            battle.Tick();
        }
        Assert.Equal(2, battle.ReadyPlayerCommandOrder.Count);
        Assert.All(battle.ReadyPlayerCommandOrder, actor =>
        {
            Assert.Equal(actor.MaximumHp, actor.CurrentHp);
            Assert.Equal(actor.NativeAtb!.Maximum, actor.NativeAtb.Current);
        });
        BattleCombatant caster = battle.ReadyPlayerCommandOrder.First();
        NativeBattleRandomState random = battle.Capture().Random!;
        Assert.Equal(4, battle.RefreshNativeLimit(caster.Id));
        Assert.Equal(random, battle.Capture().Random);

        BattleCombatant fallen = battle.ReadyPlayerCommandOrder.Last();
        fallen.CurrentHp = 0;
        fallen.NativeStatus0 |= 1;
        fallen.Atb = 0;
        caster.CurrentHp = caster.MaximumHp - 1;
        caster.Atb = 0;

        BattleSession restored = battle.ForkForContinuation();
        battle.Tick();
        restored.Tick();
        Assert.Equal(caster.MaximumHp, caster.CurrentHp);
        Assert.Equal(BattleSession.AtbMaximum, caster.Atb);
        Assert.False(fallen.IsAlive);
        Assert.Equal(0, fallen.CurrentHp);
        Assert.Equal(0, fallen.Atb);
        Assert.Equal(battle.Combatants.Select(actor => (actor.CurrentHp, actor.Atb)), restored.Combatants.Select(actor => (actor.CurrentHp, actor.Atb)));

        world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { BattleAssist = BattleAssistMode.Off });
        Assert.Equal(BattleAssistMode.Off, session.State.PendingGameplayPreferences!.BattleAssist);
        Assert.Equal(BattleAssistMode.Remastered, battle.ReadDefinition().BattleAssist);
    }

    [Fact]
    public void PreferenceDefaultsOffInOlderSavesAndPersistsAnExplicitChoice()
    {
        Assert.Equal(BattleAssistMode.Off, JsonSerializer.Deserialize<GameplayPreferences>("{}")!.BattleAssist);
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameplaySaveComponentDocument initial = GameplaySaveFieldPartyResumeTests.ThreePartyDocument(assets);
        GameSession session = new(GameplaySaveSessionLoader.Restore(initial, directory, assets));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        world.EnsureField();
        world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { BattleAssist = BattleAssistMode.ImmortalPhoenix });
        string path = Path.GetTempFileName();
        try
        {
            GameState restored = world.WriteGameplaySave(path);
            Assert.Equal(BattleAssistMode.ImmortalPhoenix, restored.GameplayPreferences.BattleAssist);
            Assert.Equal(session.State.FieldId, restored.FieldId);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
