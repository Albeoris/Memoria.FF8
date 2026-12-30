using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class BattleRuntimeTests
{
    public static void Run(string? gameRoot)
    {
        TestSavedRandom();
        TestImpactCompatibility();
        TestVisualDirectory();
        BattleProgressTests.TestSelectors();
        if (gameRoot == null)
        {
            return;
        }

        using Ff9Resources resources = new(gameRoot);
        BattleResources opening = resources.LoadBattle(336);
        TestSlotsAndGauges(opening, resources.Party);
        TestPhysicalTargets(opening, resources.Party);
        TestRevival(opening, resources.Party);
        TestBlindRecovery(opening, resources.Party);
        BattleScriptTests.TestDialog(resources);
        BattleScriptTests.TestRestrictions(resources);
        foreach (int ability in new[] { 39, 40 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_DRAIN_{ability}") == "1")
            {
                BattleScriptTests.TestMagicTransfer(resources, ability);
            }
        }
        foreach (int encounter in new[] { 116, 246 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_DRAIN_{encounter}") == "1")
            {
                BattleScriptTests.TestDrain(resources, encounter);
            }
        }
        BattleSkillTests.CheckSummonCost(resources);
        BattleSkillTests.CheckSpellPlanning(resources);
        BattleSkillTests.CheckEatPlanning(resources);
        BattleSkillTests.CheckRejectedOrders(resources);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_835") == "1")
        {
            BattleScriptTests.TestSummonRay(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_132") == "1")
        {
            BattleScriptTests.TestSoloRecovery(resources);
            BattleProgressTests.TestDuelRoute(resources);
        }
        BattleSkillTests.Selected(resources);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_QUIZ") == "1")
        {
            BattleQuizTests.Run(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_FRIENDLY") == "1")
        {
            BattleGiftTests.Run(resources);
        }
        for (int id = 224; id <= 254; id++)
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_ITEM_{id}") == "1")
            {
                BattleItemTests.Run(resources, id);
            }
        }
        TestOpening(opening, resources.Party);
        TestControls(opening, resources.Party);
        TestCommandMenu(opening, resources.Party);
        TestSpellMenu(opening, resources.Party);
        TestSpellChoice(resources);
        TestGuestCommands(resources);
        TestReadyQueue(resources);
        BattleStanceTests.TestStances(resources);
        BattleSnapshotTests.TestEntryCamera(resources, 336);
        BattleProgressTests.TestCounterReserve(resources);
        BattleProgressTests.TestDelayedOrders(resources);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_STOP") == "1")
        {
            BattleProgressTests.TestStatusRecovery(resources, true, BattleCondition.Stop);
            BattleProgressTests.TestStatusRecovery(resources, false, BattleCondition.Stop);
            BattleProgressTests.TestStatusRecovery(resources, false, BattleCondition.Venom);
            BattleProgressTests.TestStatusRecovery(resources, false, BattleCondition.Mini);
        }
        BattleScriptTests.TestConditions(resources);
        BattleScriptTests.TestPeriodicFigures(resources);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_TRANCE") == "1")
        {
            BattleScriptTests.TestTranceStatus(resources);
        }
        BattleScriptTests.TestIncapacitatedVictory(resources);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_SYMBOLS") == "1")
        {
            BattleScriptTests.TestImpactSymbols(resources);
        }
        TestResultMessage(opening, resources.Party);
        TestDefeat(opening, resources.Party);
        BattleProgressTests.TestInstalled(resources);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_FACING") == "1")
        {
            BattleSupportTests.CheckFacingAtContact(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_HEALER") == "1")
        {
            BattleSupportTests.CheckAllyAttacks(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_SUPPORT") == "1")
        {
            BattleSupportTests.Run(resources);
        }
        foreach (int effect in new[] { 8, 141 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                BattleEffectStatusTests.CheckPotion(resources, effect);
            }
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_237") == "1")
        {
            BattleEffectStatusTests.CheckRoulette(resources);
        }
        foreach (int effect in new[] { 431, 432, 438, 439, 497 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                BattleEffectStatusTests.Check(resources, effect);
            }
        }
        foreach (int effect in new[] { 393, 388, 389 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                BattleSupportTests.CheckJump(resources, effect);
            }
        }
        foreach (int effect in new[] { 265, 266, 267, 268, 269, 270, 271, 272, 277 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                BattleSupportTests.CheckThrow(resources, effect);
            }
        }
        foreach (int effect in new[] { 85, 86 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                BattleSupportTests.CheckChakra(resources, effect == 86);
            }
        }
        foreach (int effect in new[] { 19, 20, 119, 200, 273 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                BattleStealTests.TestSteal(resources, effect);
            }
        }
        foreach (int effect in new[] { 131, 250, 229, 312 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                BattleStealTests.TestSkill(resources, effect);
            }
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_231") == "1")
        {
            BattleStealTests.TestThievery(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_484") == "1")
        {
            TestOverlappingEffects(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_294") == "1")
        {
            BattleProgressTests.TestMagicTeam(resources, 294);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_296") == "1")
        {
            BattleProgressTests.TestMagicTeam(resources, 296);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_REFLECTION_73") == "1")
        {
            TestReflection(resources, 1);
            TestReflection(resources, 7);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_167") == "1")
        {
            TestEnemyProgram(resources, 1, 100, 7, 1620);
            // The camera request consumes one random byte before the accuracy and strength rolls.
            TestEnemyProgram(resources, 2, 8, 1, 1170);
            TestEnemyProgram(resources, 4, 18, 7, 2625);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_496") == "1")
        {
            BattleSignalTests.CheckEntranceVisibility(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_435") == "1")
        {
            BattleSignalTests.CheckFinalSequence(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_418") == "1")
        {
            BattleSignalTests.Run(gameRoot);
        }
    }

    private static void TestVisualDirectory()
    {
        byte[] directory = [4, 0, 0, 0, 1, 0, 0, 0, 7, 0, 0];
        byte[] program = [6, 12, 1, 3, 4, 1, 3, 8, 37, 1, 2, 0, 7, 0, 8, 0, 9, 10, 2, 11, 0];
        BattleVisualSequence sequence = BattleVisualSequence.Read([.. directory, .. program], 0);
        Require(sequence.Effects.SequenceEqual([new BattleEffectCue(268, 3, Delay: 5), new BattleEffectCue(293, 2, 7, 8)]), "independent delayed and loaded battle effects");
        Require(sequence.Steps.Where(step => step.Operation == BattleVisualOperation.Effect).Select(step => step.Value).SequenceEqual([0, 1]), "sequence indexes both effects");
        Require(sequence.Steps.Skip(3).Select(step => step.Operation).SequenceEqual([BattleVisualOperation.WaitLoaded, BattleVisualOperation.Start, BattleVisualOperation.Calculate, BattleVisualOperation.Finish, BattleVisualOperation.WaitAnimation]), "loaded effect, calculation and recovery instructions retain their order");
        directory[8] = 0;
        Require(BattleVisualSequence.Read(directory, 0).Effects.Count == 0, "missing sequence slot is empty");
    }

    private static void TestOverlappingEffects(Ff9Resources resources)
    {
        BattleVisualSequence script = BattleVisualSequence.Read(resources.BattleSequence(104).Span, 0);
        Require(script.Effects.Select(cue => cue.Id).SequenceEqual([484, 484, 484]), "three resident effect requests in the attack");
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        PartyMember target = progress.Party.Members[1];
        target.MaxHp = 3000;
        target.Hp = target.MaxHp;
        Ff9Battle battle = new(resources.LoadBattle(104), progress, resources.Party, new byte[2048], 1);
        while (battle.CurrentTiming == null && battle.Frame < 100)
        {
            battle.Tick();
        }
        BattleCommandTiming timing = battle.CurrentTiming ?? throw new InvalidOperationException("The attacker did not start.");
        Require(timing is { Kind: BattleActionKind.EnemyCommand, Slot: 4, TargetMask: 2, Ability: 0 }, "the first attacker targets Vivi");
        Require(timing.Impact - timing.Start == 37 && timing.End - timing.Start == 59, "only the third effect carries the impact, with recovery after the hit");
        while (battle.Frame <= timing.Impact)
        {
            Require(battle.Actions.Count == 0 && battle.Units[1].Hp == target.MaxHp, "windup leaves target health unchanged");
            battle.Tick();
        }
        BattleAction hit = battle.Actions.Single();
        Require(hit.Frame == timing.Impact && hit.Damage > 0 && battle.Units[1].Hp == target.MaxHp - hit.Damage, "impact delivers damage on its own frame");
        Require(battle.Units[1].LastImpact is { } display && display.Frame == hit.Frame && display.Damage == hit.Damage && display.Critical == hit.Critical, "target feedback shares the actual command impact");
        while (battle.Frame < timing.End)
        {
            battle.Tick();
            Require(battle.CurrentTiming == timing && battle.Actions.Count == 1, "overlapping effects do not double the hit or release the command early");
        }
        battle.Tick();
        Require(battle.CurrentTiming is { Slot: 5 } next && next.Start == timing.End, "second attacker waits for recovery");
    }

    private static void TestEnemyProgram(Ff9Resources resources, int seed, int program, int mask, int damage)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        foreach (PartyMember member in progress.Party.Members.Take(3))
        {
            member.MaxHp = 3000;
            member.Hp = member.MaxHp;
        }

        Ff9Battle battle = new(resources.LoadBattle(167), progress, resources.Party, new byte[2048], seed);
        while (battle.Actions.Count == 0 && battle.Frame < 400)
        {
            battle.Tick();
        }
        BattleAction action = battle.Actions.Single();
        Require(action.Kind == BattleActionKind.EnemyCommand && action.Program == program && action.TargetMask == mask, "AI selected the expected attack and targets");
        Require(action.Damage == damage && battle.Units.Where(unit => unit.IsPlayer).Sum(unit => unit.MaxHp - unit.Hp) == damage, $"program {program} delivers the expected damage across the indicated targets, expected {damage}, got {action.Damage}");
        Require(action.Frame == battle.CurrentTiming?.Impact, "program and effect share one impact");
    }

    private static void TestReflection(Ff9Resources resources, int mask)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        for (int i = 0; i < 3; i++)
        {
            PartyMember player = progress.Party.Members[i];
            player.MaxHp = 1500;
            player.Hp = player.MaxHp;
            if ((mask & (1 << i)) != 0)
            {
                player.Status = 1 << 29;
            }
        }

        BattleResources encounter = resources.LoadBattle(296);
        Ff9Battle battle = new(encounter, progress, resources.Party, new byte[2048], 1);
        BattleUnit caster = battle.Units.Single(unit => unit.Slot == 4);
        int mp = caster.Mp;
        // Use the ordinary attack command for the setup, even when the script grants trance.
        while (battle.Frame < 700 && battle.CurrentTiming?.Ability != 10)
        {
            battle.Tick(new FieldInput(battle.AutoPlayInput().Buttons));
        }
        BattleCommandTiming spell = battle.CurrentTiming ?? throw new InvalidOperationException("The reflected spell did not begin.");
        Require(spell is { Kind: BattleActionKind.EnemyCommand, Ability: 10, TargetMask: 7 }, "the group spell starts with the original target list");
        int hp = caster.Hp;
        while (battle.Frame < spell.End)
        {
            Require(battle.CurrentTiming == spell, "one command owns the direct and reflected effects");
            battle.Tick(new FieldInput(battle.AutoPlayInput().Buttons));
        }

        BattleAction[] hits = battle.Actions.Where(action => action.Ability == 10).ToArray();
        Require(caster.Mp == mp - encounter.Scene.Attacks[10].MpCost, "the caster pays MP only once");
        Require(hits[0].Frame == spell.Impact && hits[^1].TargetMask == 16 && caster.Hp == hp - hits[^1].Damage, "the reflected amount reaches the original caster");
        Require(battle.Units[0].Hp == 1500, "the reflector takes no damage");
        if (mask == 7)
        {
            Require(hits.Length == 1 && hits[0].Damage == 270 && battle.Units.Take(3).All(unit => unit.Hp == 1500), "three reflections on the same actor combine into one hit");
        }
        else
        {
            Require(hits.Length == 2 && hits[0].TargetMask == 6 && hits[0].Damage == 170 && hits[1].Damage == 99 && hits[1].Frame > hits[0].Frame, "partial reflection uses a second effect pass after the direct targets");
        }
    }

    private static void TestImpactCompatibility()
    {
        BattleImpact legacy = JsonSerializer.Deserialize<BattleImpact>("""{"Frame":12,"Damage":null,"Critical":false,"Motion":2}""");
        Require(legacy.Symbols == BattleImpactSymbol.Miss && legacy.Frame == 12, "an older impact with no amount still shows a miss");
        BattleImpact hit = JsonSerializer.Deserialize<BattleImpact>("""{"Frame":12,"Damage":321,"Critical":false,"Motion":2}""");
        Require(hit.HasHitMotion && !legacy.HasHitMotion, "older impacts derive the pose from positive damage");
        BattleImpact covered = hit with { HasHitMotion = false };
        Require(JsonSerializer.Deserialize<BattleImpact>(JsonSerializer.Serialize(covered)) == covered, "an explicit cover pose takes priority over numeric damage");
        BattleImpact guarded = legacy with { Symbols = BattleImpactSymbol.Guard };
        Require(JsonSerializer.Deserialize<BattleImpact>(JsonSerializer.Serialize(guarded)) == guarded, "an immune target keeps the distinct guard marker");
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

    private static void TestRevival(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        int stock = progress.ItemCount(240);
        const int poison = 1 << 16;
        const int virus = 1 << 2;
        progress.Party.Members[progress.Party.Slots[2]].Status = poison | virus;
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048], seed: 1);
        IBattleEventHost host = battle;
        Require((battle.Units[2].Status & poison) != 0, "poison active before knockout");
        host.WriteMember(2, 36, 0);
        Require(!battle.Units[2].Alive && (battle.Units[2].Status & (poison | virus)) == virus, "knockout removes poison and preserves virus");
        while (battle.Actions.Count == 0 && battle.Frame < 400)
        {
            Require(progress.ItemCount(240) == stock && !battle.Units[2].Alive, "restorative is reserved until impact");
            battle.Tick(battle.AutoPlayInput());
        }
        BattleAction item = battle.Actions.Single();
        Require(item is { Kind: BattleActionKind.Item, TargetMask: 4, Program: 72, Damage: >= -10 and <= -1 }, "revival item targets the fallen party member");
        Require(battle.Units[2].Alive && battle.Units[2].Hp == -item.Damage && progress.ItemCount(240) == stock - 1, "revival restores health and consumes one item");
    }

    private static void TestBlindRecovery(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        progress.Party.Members[0].Status = 16;
        progress.AddItem(244, 1);
        int stock = progress.ItemCount(244);
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048], seed: 1);
        int hp = battle.Units[0].Hp;
        for (int tick = 0; tick < 400 && (battle.Units[0].Status & 16) != 0; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.Actions.LastOrDefault() is { Kind: BattleActionKind.Item, Program: 73, TargetMask: 1 }, "blinded attacker selects a dedicated curative");
        Require((battle.Units[0].Status & 16) == 0 && battle.Units[0].Hp == hp && progress.ItemCount(244) == stock - 1, "blind recovery clears only the ailment");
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
        OrderedDictionary<int, int> inventory = new(progress.Inventory);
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
        BattleUnit absent = battle.Units.First(unit => unit.Hidden);
        (int, int) frozen = (absent.AnimationFrame, absent.TextureFrame);
        battle.Tick(battle.AutoPlayInput());
        Require(absent.Active && absent.Hidden && (absent.AnimationFrame, absent.TextureFrame) == frozen, "hidden actors remain in the script list with both animation clocks paused");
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
        foreach (BattleAction item in battle.Actions.Where(action => action.Kind == BattleActionKind.Item))
        {
            inventory[item.Ability]--;
        }
        Require(inventory.SequenceEqual(progress.Inventory) && progress.Gil == gil, "scripted victory preserves inventory except for items spent during battle");
        int lastFrame = battle.Frame;
        int actionCount = battle.Actions.Count;
        battle.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(battle.Frame == lastFrame && battle.Actions.Count == actionCount && progress.Gil == gil, "completion is final and the after-event grants no normal defeat loot");
    }

    private static void TestCommandMenu(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        progress.Party.Members[0].Hp = 1;
        progress.AddItem(236, 1);
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048], seed: 0);
        for (int i = 0; i < 1000 && battle.ReadySlot == null; i++)
        {
            battle.Tick();
        }
        int ready = battle.ReadySlot ?? throw new InvalidOperationException("The opening actor did not charge.");
        Press(Ff9Session.MenuButton);
        Require(battle.Choices[0].Kind == BattleActionKind.Attack && battle.SelectedMask == 0, "command list before target selection");
        Press(Ff9Session.ConfirmButton);
        Require(battle.ChoosingTarget && battle.SelectedTarget == 4 && battle.SelectedMask == 16, "opening attack defaults to the enemy");
        Press(Ff9Session.CancelButton);
        Require(!battle.ChoosingTarget && battle.Choices.Count > 0 && battle.ReadySlot == ready, "back to list without spending ATB");
        Press(Ff9Session.CancelButton);
        Require(battle.Choices.Count == 0 && battle.ReadySlot == ready, "back to shortcuts without defending");
        Press(Ff9Session.MenuButton);
        int stock = progress.ItemCount(236);
        int index = battle.Choices.ToList().FindIndex(choice => choice.Kind == BattleActionKind.Item && choice.Ability == 236);
        Require(index >= 2 && battle.Choices[index].Count == stock, "known stock displayed by item entry");
        for (int i = 0; i < index; i++)
        {
            Press(0x40);
        }
        Press(Ff9Session.ConfirmButton);
        Require(battle.SelectedMask == 1 && battle.SelectedAbility == 236 && battle.ChoosingTarget, "item selection starts on an ally");
        Press(Ff9Session.ConfirmButton);
        Require(battle.Choices.Count == 0 && battle.AvailableItemCount(236) == stock - 1, "reserve the potion when queuing a command");
        for (int i = 0; i < 300 && progress.ItemCount(236) == stock; i++)
        {
            battle.Tick();
        }
        Require(progress.ItemCount(236) == stock - 1 && battle.Units[0].Hp > 1 && battle.Actions.Any(action => action is { Kind: BattleActionKind.Item, Ability: 236, TargetMask: 1 }), "menu entry reaches item impact exactly once");

        void Press(int buttons)
        {
            battle.Tick(new FieldInput(buttons));
            battle.Tick();
        }
    }

    internal static void TestGuestCommands(Ff9Resources resources)
    {
        PartyCatalog catalog = resources.Party;
        GameProgress progress = new();
        PartyState.Initialize(catalog, progress);
        // Isolate spell selection. With the starting inventory, auto-play uses Phoenix Down on the undead opponent first.
        progress.Inventory.Clear();
        progress.Party.Slots = [8, -1, -1, -1];
        PartyMember guest = progress.Party.Members[8];
        guest.Abilities = [];
        guest.Mp = guest.MaxMp = 99;
        guest.Hp = 1;
        Require(!guest.UsesAbilityPoints && progress.Party.Members[1].UsesAbilityPoints, "only the regular menu requires AP");
        Ff9Battle battle = new(resources.LoadBattle(915), progress, catalog, new byte[2048], seed: 1);
        IBattleEventHost host = battle;
        host.WriteMember(0, 40, ushort.MaxValue);
        while (battle.Frame < 20 && battle.ReadySlot == null)
        {
            battle.Tick();
        }
        FieldInput input = battle.AutoPlayInput();
        Require(battle.ReadySlot == 0 && input.Z == 1, "the injured guest can choose a healing spell");
        battle.Tick(input);
        Require(battle.SelectedAbility == 2, "the quick selection offers Cura without learned abilities");
        battle.Tick(new FieldInput(Ff9Session.MenuButton));
        int[] spells = battle.Choices.Where(choice => choice.Kind == BattleActionKind.Spell && choice.CommandId != 7).Select(choice => choice.Ability).ToArray();
        Require(spells.SequenceEqual(catalog.Menus[guest.MenuType].SelectMany(id => catalog.Commands[id].Abilities)), "both guest command lists follow the installed preset");
        battle.Tick(new FieldInput(Ff9Session.CancelButton));
        host.WriteMember(0, 38, 0);
        battle.Tick(new FieldInput(Ff9Session.MenuButton));
        Require(!battle.Choices.Any(choice => choice.Ability == 2), "guest magic still requires MP");
    }

    private static void TestSpellChoice(Ff9Resources resources)
    {
        BattleResources encounter = resources.LoadBattle(226);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [1, -1, -1, -1];
        progress.Party.Members[1].Abilities = [25, 33, 34];
        Ff9Battle battle = Ready(encounter);
        IBattleEventHost host = battle;
        host.WriteMember(4, 51, 4);
        host.WriteMember(4, 76, 8);
        host.WriteMember(5, 52, 0);
        Require(Select() == 34, "strongest affordable spell exploits a weakness");
        host.WriteMember(0, 38, 6);
        Require(Select() == 33, "weaker spell when MP is low");
        host.WriteMember(0, 38, 30);
        host.WriteMember(4, 49, 4);
        Require(Select() == 25, "do not heal an absorbing target");
        host.WriteMember(4, 48, 1);
        Require(Select() == -1, "no safe spell against immunity and absorption");
        host.WriteMember(4, 49, 0);
        host.WriteMember(4, 36, 1);
        Require(Select() == 33, "avoid paying for excess damage");

        // Supply a monster with permanent Reflect before the script starts.
        byte[] formation = new byte[8 + 56 + 116];
        formation[0] = 7;
        formation[1] = formation[2] = formation[9] = 1;
        formation[64 + 7] = 0x20;
        formation[64 + 12] = 100;
        BattleMonster mirror = BattleScene.Read(formation).Monsters.Single();
        battle = Ready(encounter with { Scene = encounter.Scene with { Monsters = encounter.Scene.Monsters.Select(_ => mirror).ToArray() } });
        Require(Select() == -1 && battle.AutoPlayInput().Z == 0, "avoid casting reflected magic at the party");

        Ff9Battle Ready(BattleResources scene)
        {
            Ff9Battle next = new(scene, progress, resources.Party, new byte[2048], seed: 1);
            ((IBattleEventHost)next).WriteMember(0, 40, ushort.MaxValue);
            while (next.Frame < 20 && next.ReadySlot == null)
            {
                next.Tick();
            }
            Require(next.ReadySlot == 0, "available black mage");
            return next;
        }

        int Select()
        {
            battle.Tick(new FieldInput(0, 0, 1));
            ulong before = progress.Random.State;
            int id = battle.SelectedAbility;
            Require(id == battle.SelectedAbility && progress.Random.State == before, "preview preserves random state");
            return id;
        }
    }

    private static void TestSpellMenu(BattleResources resources, PartyCatalog catalog)
    {
        GameProgress progress = OpeningParty(catalog);
        progress.Party.Slots = [0, 2, -1, -1];
        progress.Party.Members[2].Hp = 60;
        progress.Party.Members[0].Hp = 20;
        Ff9Battle battle = new(resources, progress, catalog, new byte[2048], seed: 0);
        ChooseFirstSpell();
        Require(battle.SelectedAbility == 1 && battle.CanGroup && !battle.GroupSelected && battle.SelectedMask == 1, "Cure starts on one friend");
        Press(0x400);
        Require(battle.GroupSelected && battle.MenuSwitchTarget == null && battle.SelectedMask == 3, "left shoulder selects the entire party during targeting");
        Press(0x800);
        Require(!battle.GroupSelected && battle.SelectedMask == 1, "right shoulder returns to the original target");
        Press(Ff9Session.SpecialButton);
        Require(battle.SelectedMask == 3, "group selection matches the allied party");
        Press(Ff9Session.ConfirmButton);
        ResolveCasts(1);
        Require(battle.Actions.Any(action => action is { Kind: BattleActionKind.Spell, Ability: 1, TargetMask: 3, Damage: < 0 }), "group Cure from the command list");

        progress = OpeningParty(catalog);
        progress.Party.Slots = [1, -1, -1, -1];
        PartyMember caster = progress.Party.Members[1];
        caster.Trance = 255;
        caster.Status = 1 << 14;
        caster.Abilities = [25, 29];
        caster.Hp = caster.MaxHp = 300;
        caster.Mp = caster.MaxMp = 60;
        byte[] globals = new byte[2048];
        globals[16] = 1;
        battle = new Ff9Battle(resources, progress, catalog, globals, seed: 0);
        ChooseFirstSpell();
        Press(Ff9Session.ConfirmButton);
        Require(battle.SecondCast && battle.Choices.Count == 2 && battle.Units[0].Mp == 60, "first target waits for the second order");
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        ResolveCasts(2);
        Require(battle.Actions.Where(action => action.Kind == BattleActionKind.Spell).Select(action => action.Ability).SequenceEqual([25, 29]), "different spells in a single double-cast turn");
        Require(battle.Units[0].Mp == 60 - catalog.Abilities[25].MpCost - catalog.Abilities[29].MpCost, "pay for both spells once");

        void ChooseFirstSpell()
        {
            for (int i = 0; i < 800 && battle.ReadySlot == null; i++)
            {
                battle.Tick(battle.AutoPlayInput());
            }
            Press(Ff9Session.MenuButton);
            Press(0x40);
            Press(0x40);
            Press(Ff9Session.ConfirmButton);
            Require(battle.ChoosingTarget && battle.SelectedAction == BattleActionKind.Spell, "choose learned magic");
        }

        void ResolveCasts(int count)
        {
            for (int i = 0; i < 600 && battle.Actions.Count(action => action.Kind == BattleActionKind.Spell) < count; i++)
            {
                battle.Tick(battle.Message == null ? default : new FieldInput(Ff9Session.ConfirmButton));
            }
        }

        void Press(int buttons)
        {
            battle.Tick(new FieldInput(buttons));
            battle.Tick();
        }
    }

    private static void TestReadyQueue(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 915 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(915), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        IBattleEventHost host = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            host.WriteMember(unit.Slot, 40, 0);
        }
        while (battle.Frame < 6)
        {
            battle.Tick();
        }
        foreach (int slot in new[] { 2, 1, 0 })
        {
            host.WriteMember(slot, 40, ushort.MaxValue);
            battle.Tick();
        }
        Require(battle.ReadySlot == 2, "the first charged actor keeps the cursor");
        Require(battle.MenuSwitchTarget == null, "Menu first opens the command list");
        Press(Ff9Session.MenuButton);
        Require(battle.MenuSwitchTarget?.Slot == 1, "the next charged actor is visible in the command list");
        progress.Ticks = battle.Frame;
        Ff9Battle.Snapshot saved = battle.Capture(false);
        Ff9Battle legacy = Ff9Battle.Restore(resources, progress, globals, saved with { Input = saved.Input with { ReadyOrder = null } }, retainEffectGraphics: false);
        Require(legacy.ReadySlot == 2 && legacy.Capture(false).Input.ReadyOrder is [2, 0, 1], "older snapshots keep the active cursor ahead of other full gauges");

        battle = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
        Require(battle.MenuSwitchTarget?.Slot == 1, "restoring the menu keeps the next charged actor");
        Press(Ff9Session.MenuButton);
        Require(battle.ReadySlot == 1 && battle.Choices.Count > 0 && battle.Actions.Count == 0, "Menu rotates charged actors in saved arrival order without spending a turn");
        Require(battle.MenuSwitchTarget?.Slot == 0, "the hint follows the ready queue");
        Press(Ff9Session.MenuButton);
        Require(battle.ReadySlot == 0 && battle.Choices.Count > 0, "the last waiting actor gets the next turn");
        ((IBattleEventHost)battle).WriteMember(2, 36, 0);
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.CancelButton);
        Require(battle.Units[0].CommandIdle && battle.ReadySlot == 1 && battle.Actions.Count == 0, "handoff skips the knocked-out waiting actor while the defender readies");
        BattleTestInput.WaitForCommand(battle, "The defender did not take the turn.");
        Require(battle.Actions is [{ Kind: BattleActionKind.Defend, Slot: 0 }] && battle.ReadySlot == 1, "the next cursor survives command dispatch");
        ((IBattleEventHost)battle).WriteMember(1, 33, 0);
        Require(battle.ReadySlot == null && battle.AutoPlayInput() == default, "removing the selected actor also removes its pending input");

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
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
        Require(battle.Units[ready].CommandIdle && battle.Actions.All(action => action.Kind != BattleActionKind.Defend), "the actor prepares before guarding");
        BattleTestInput.WaitForCommand(battle, "The defender did not take the turn.");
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
