using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class DolletEncounterAiTests
{
    [Theory]
    [InlineData(8, 0, 17, false, ExpandedAiAdmission.Supported)]
    [InlineData(9, 0, 17, false, ExpandedAiAdmission.Supported)]
    [InlineData(9, 3, 17, false, ExpandedAiAdmission.RequiresUnsupportedService)]
    [InlineData(9, 0, 17, true, ExpandedAiAdmission.RequiresUnsupportedService)]
    [InlineData(9, 3, 17, true, ExpandedAiAdmission.RequiresUnsupportedService)]
    [InlineData(9, 0, 1, false, ExpandedAiAdmission.RequiresUnsupportedService)]
    public void OnlyProvedAbsentModelsFoldNativePresenceConditions(byte subject, byte comparison, byte operand, bool enemyOneAvailable, ExpandedAiAdmission expected)
    {
        byte[] turn = [2, subject, 200, comparison, operand, 0, 2, 0, 12, 1, 0];
        NativeBattleAiAbility[] bank = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        bank[1] = new(4, 11, 20);
        NativeBattleAiDefinition ai = new([[0], turn, [0], [0], [0]], bank, 0, []);
        HashSet<int> models = [0, 1, 87, 88];
        if (enemyOneAvailable)
        {
            models.Add(17);
        }
        Assert.Equal(expected, NativeBattleExpandedAi.EvaluateForRoster(ai, [], 5, models, originalEnemySlots: true));
        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(ai, [], 5, originalEnemySlots: true));
    }

    [Fact]
    public void InstalledDolletEliteSoldierFormationsStartAndContinueTheirOriginalTurns()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(Path.Combine(directory, "DEMASTER_EXP")), "The Elite Soldier case requires the installed Remastered loose-data package.");
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-dollet-ai-");
        try
        {
            string isolated = temporary.FullName;
            using GameResourceHost host = new(directory, watch: false, modLocations: new(isolated, [isolated], isolated, isolated), connectEncounterMods: true);
            using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
            VerifyInstalledEncounter(directory, assets, host, 342, 5, 12);
            VerifyInstalledEncounter(directory, assets, host, 344, 6, 8);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    private static void VerifyInstalledEncounter(string directory, GameAssets assets, GameResourceHost host, int sourceField, ushort formation, int level)
    {
        NativeFieldEncounterDefinition table = Assert.IsType<NativeFieldEncounterDefinition>(assets.LoadField(sourceField).RandomEncounters);
        Assert.Contains(formation, table.Formations);
        using BattleAssets battleAssets = new(directory, assets.Resources);
        BattleEncounter encounter = battleAssets.LoadEncounter(formation);
        Assert.DoesNotContain(encounter.Slots, slot => slot.NativeModelId == 17);
        NativeBattleAiDefinition program = battleAssets.ReadEnemyAi(72, level);
        Assert.SkipUnless(program.Abilities[7] is { Command: 4, Id: 20 }, "The selected loose data does not include the installed Elite Soldier Aura Stone script.");
        Assert.Equal(new NativeBattleAiAbility(4, 11, 20), program.Abilities[7]);
        Assert.Equal(new byte[] { 2, 9, 200, 3, 17, 0, 46, 0 }, program.Scripts[1][810..818]);
        Assert.Equal(new byte[] { 38, 0, 17, 3, 24, 12, 7 }, program.Scripts[1][943..950]);
        List<string> withoutRoster = [];
        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(program, battleAssets.NativeActions, formation, withoutRoster, originalEnemySlots: true));
        Assert.Contains("command:4/20", withoutRoster);

        GameSession initial = host.CreateColdSession();
        initial.StartNewGame();
        using (GameWorld bootstrap = new(initial, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host))
        {
            bootstrap.EnsureField();
            initial.SetEventState(bootstrap.Events.Capture());
        }
        GameSession session = new(initial.State with { FieldId = 133, EventState = null, DepartingFieldState = initial.State.EventState, FieldLoadContext = null, FieldRequestPacket = null });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 4)).Accepted);
        world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { AdditionalEnemies = 0 });
        string programHash = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
        session.SetRandomEncounters(new(true, NativeRandomEncounterState.FromColdProcess(), new(SceneKind.Field, 133, world.Events.Frame, formation, programHash)));
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.Normal, NativeSeed: 4));

        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant elite = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.ModelId == 72);
        Assert.Equal(level, elite.Level);
        ExpandedBattleEntryAdmissionTests.ReachReady(world, battle);
        for (int callback = 0; callback < 420 && !IsEliteTurn(battle); callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(IsEliteTurn(battle));

        BattleSession restored = battle.ForkForContinuation();
        Assert.True(IsEliteTurn(restored));
        battle.Tick();
        restored.Tick();
        Assert.Equal(battle.Frame, restored.Frame);
        Assert.Equal(battle.ActiveAction, restored.ActiveAction);
        Assert.Equal(battle.QueuedActions, restored.QueuedActions);

        bool IsEliteTurn(BattleSession current)
        {
            return current.ActiveAction?.ExpandedAiCallback is { Stage: 1 } turn && turn.Actor.ActorId == elite.Id;
        }
    }
}
