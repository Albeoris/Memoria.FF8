using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class BattleRuntimeTests
{
    public static void Run(string? gameRoot)
    {
        if (gameRoot == null)
        {
            return;
        }

        using Ff9Resources resources = new(gameRoot);
        BattleResources opening = resources.LoadBattle(336);
        TestOpening(opening, resources.Party);
        TestControls(opening, resources.Party);
        TestResultMessage(opening, resources.Party);
        TestDefeat(opening, resources.Party);
    }

    private static GameProgress OpeningParty(PartyCatalog catalog)
    {
        GameProgress progress = new();
        PartyState.Initialize(catalog, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        Require(progress.Party.TryAdd(9) && progress.Party.TryAdd(10) && progress.Party.TryAdd(11), "guest party setup");
        return progress;
    }

    private static void TestOpening(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        int gil = progress.Gil;
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources, progress, catalog, globals, seed: 1);
        BattleUnit lead = battle.Units.Single(unit => unit.Slot == 4);
        Require(lead.Hp == 10188 && lead.Defense == 10 && battle.ActiveMask == 127, "installed formation");
        for (int i = 0; i < 6; i++)
        {
            battle.Tick();
        }

        Require(battle.Phase == 4 && battle.Units.Where(unit => unit.Slot >= 5).All(unit => unit.Hidden && !unit.Targetable && !unit.ShadowVisible), "script setup preceding command input");
        Complete(battle);
        Require(battle.Result == 1 && lead.Hp is > 0 and <= 10000, "scripted victory before a lethal hit");
        BattleAction[] attacks = battle.Actions.Where(action => action.Kind == BattleActionKind.Attack).ToArray();
        Require(attacks.Length > 0 && attacks.All(action => action.TargetMask == lead.Mask), "target selection excludes hidden enemies");
        Require(lead.MaxHp - lead.Hp == attacks.Sum(action => action.Damage), "damage accounts for the complete HP transition");
        Require(battle.Actions.Any(action => action is { Kind: BattleActionKind.EnemyCommand, Slot: 4, Program: 8, Damage: > 0 }), "enemy AI completed an attack");
        Require(battle.Actions.Where(action => action.Kind == BattleActionKind.ScriptSequence).Select(action => action.Ability).SequenceEqual([3, 5, 7]), "battle script executes the three closing sequences");
        Require(battle.Units.Where(unit => unit.Slot >= 5).All(unit => !unit.Hidden && unit.Hp == unit.MaxHp), "scripted sequence did not issue another combat command");
        foreach (BattleUnit player in battle.Units.Where(unit => unit.IsPlayer))
        {
            PartyMember member = progress.Party.Members[progress.Party.Slots[player.Slot]];
            Require(member.Hp == player.Hp && member.Mp == player.Mp, "party health persisted to the next field");
        }

        int lastFrame = battle.Frame;
        int actionCount = battle.Actions.Count;
        battle.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(battle.Frame == lastFrame && battle.Actions.Count == actionCount && progress.Gil == gil, "completion is final and the after-event grants no normal defeat loot");
    }

    private static void TestControls(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048], seed: 0);
        for (int i = 0; i < 1000 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }

        Require(battle.ReadySlot.HasValue && battle.SelectedTarget == 4, "manual attack target");
        int ready = battle.ReadySlot!.Value;
        battle.Tick(new FieldInput(Ff9Session.CancelButton));
        Require(battle.Actions.Any(action => action.Kind == BattleActionKind.Defend && action.Slot == ready), "defend command");
        Complete(battle);
        Require(battle.Result == 1 && battle.Actions.Any(action => action.Kind == BattleActionKind.Attack && action.Slot == ready), "defender returns to the command queue");
    }

    private static void TestResultMessage(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        progress.Party.Members[0].Hp = 1;
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources, progress, catalog, globals, seed: 2);
        for (int i = 0; i < 4000 && battle.Message == null; i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }

        Require((globals[199] & 2) != 0 && battle.Message == resources.Messages[19], "low HP selects the installed result message");
        for (int i = 0; i < 10; i++)
        {
            battle.Tick();
        }

        Require(!battle.Finished && battle.Message != null, "result dialog waits for input");
        Complete(battle);
        Require(battle.Message == null && battle.Result == 1, "result event returns after confirmation");
    }

    private static void TestDefeat(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        progress.Party.Slots = [0, -1, -1, -1];
        progress.Party.Members[0].Hp = 1;
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048], seed: 1);
        for (int i = 0; i < 4000 && !battle.Finished; i++)
        {
            battle.Tick(battle.Message == null ? default : battle.AutoPlayInput());
        }

        Require(battle.Finished && battle.Result == 3 && progress.Party.Members[0].Hp == 0, "scripted no-game-over defeat without player input");
    }

    private static void Complete(Ff9Battle battle)
    {
        for (int i = 0; i < 4000 && !battle.Finished; i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }

        Require(battle.Finished, "battle completed within the turn budget");
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Battle runtime test failed: {name}.");
        }
    }
}
