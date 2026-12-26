using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class BattleRuntimeTests
{
    public static void Run(string? gameRoot)
    {
        TestSavedRandom();
        BattleProgressTests.TestSelectors();
        if (gameRoot == null)
        {
            return;
        }

        using Ff9Resources resources = new(gameRoot);
        BattleResources opening = resources.LoadBattle(336);
        TestSlotsAndGauges(opening, resources.Party);
        TestPhysicalTargets(opening, resources.Party);
        TestOpening(opening, resources.Party);
        TestControls(opening, resources.Party);
        TestResultMessage(opening, resources.Party);
        TestDefeat(opening, resources.Party);
        BattleProgressTests.TestInstalled(resources);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_418") == "1")
        {
            BattleSignalTests.Run(gameRoot);
        }
    }

    private static void TestSavedRandom()
    {
        GameProgress progress = new();
        progress.Random.Byte();
        progress.Random.Word();
        GameProgress copy = JsonSerializer.Deserialize<GameProgress>(JsonSerializer.Serialize(progress))!;
        for (int i = 0; i < 32; i++)
        {
            int value = progress.Random.Byte();
            int wide = progress.Random.Word();
            Require(value is >= 0 and < 256 && wide is >= 0 and < 65536 && copy.Random.Byte() == value && copy.Random.Word() == wide, "shared event random stream survives a field save");
        }
    }

    private static void TestSlotsAndGauges(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        progress.Party.Slots = [0, -1, -1, 7];
        progress.Random.Byte();
        GameplayRandom expected = new() { State = progress.Random.State };
        expected.Range(100);
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048]);
        Require(battle.ActiveMask == 0x73 && battle.Units[1] is { Slot: 1, Position: 3, Member.Slot: 7 }, "packed battle ID retains the original party position");
        Require(((IBattleEventHost)battle).ReadMember(1, 65) == 3 && ((IBattleEventHost)battle).ReadMember(1, 70) == 7, "script line and party member address different identifiers");
        foreach (int slot in new[] { 4, 5, 6, 0, 1 })
        {
            BattleUnit unit = battle.Units.Single(unit => unit.Slot == slot);
            Require(unit.Atb == expected.Word() % ((60 - unit.Dexterity) * 160), "enemy gauges precede player gauges");
        }

        Require(progress.Random.State == expected.State, "battle continues the same random stream as field events");
        Complete(battle);
        Require(progress.Party.Members[7].Hp == battle.Units[1].Hp, "packed slot returns health to its original owner");
    }

    private static void TestPhysicalTargets(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress front = OpeningParty(catalog);
        GameProgress back = OpeningParty(catalog);
        GameProgress unavailable = OpeningParty(catalog);
        back.Party.Members[5].Row = 0;
        unavailable.Party.Members[5].Hp = 0;
        BattleAction first = FirstEnemyAction(resources, catalog, front);
        BattleAction second = FirstEnemyAction(resources, catalog, back);
        BattleAction redirected = FirstEnemyAction(resources, catalog, unavailable);
        Require(first is { Kind: BattleActionKind.EnemyCommand, Slot: 4, TargetMask: 2, Program: 8, Damage: 72 }, "physical damage applies the targeted guest's defense");
        Require(second is { TargetMask: 2, Damage: 32 }, "back row halves the attack multiplier before applying power");
        Require(redirected.Ability == first.Ability && redirected.TargetMask == 4 && redirected.Damage == 22, "a fallen target is replaced by a living member on the same side");
    }

    private static BattleAction FirstEnemyAction(BattleResources resources, PartyCatalog catalog, GameProgress progress)
    {
        // Formation initialization consumes random values while enemy actors load.
        // This stream then selects the guest in slot one for the first attack.
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048], seed: 3);
        for (int i = 0; i < 1000 && battle.Actions.Count == 0; i++)
        {
            battle.Tick();
        }

        return battle.Actions.Single();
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
        byte[] inventory = JsonSerializer.SerializeToUtf8Bytes(progress.Inventory);
        int[] points = progress.Party.Members.SelectMany(member => member.AbilityPoints).ToArray();
        int[] experience = progress.Party.Members.Select(member => member.Experience).ToArray();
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

        Require(points.SequenceEqual(progress.Party.Members.SelectMany(member => member.AbilityPoints)) && experience.SequenceEqual(progress.Party.Members.Select(member => member.Experience)), "after-event victory does not apply formation AP or experience");
        Require(inventory.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(progress.Inventory)) && progress.Gil == gil, "scripted victory without a defeated enemy does not award loot");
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
        IBattleEventHost host = battle;
        host.WriteMember(4, 52, 0);
        battle.Tick();
        Require(battle.ReadySlot == ready && battle.SelectedTarget == -1, "an unavailable enemy is removed from the open command menu");
        host.WriteMember(4, 52, 1);
        battle.Tick();
        Require(battle.ReadySlot == ready && battle.SelectedTarget == 4, "a newly available target can be selected without losing the turn");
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
