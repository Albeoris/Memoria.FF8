using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleProgressTests
{
    internal static void TestSelectors()
    {
        // Use another selected member as the right operand, then combine the
        // resulting masks. This exercises the common AI predicate for allies
        // of the same monster type in a formation with gaps.
        byte[] body =
        [
            5, 0xD4, 0, 121, 3, 41, 57, 125, 64, 0, 41, 57, 34, 44, 127,
            5, 0xD4, 1, 121, 3, 41, 57, 125, 16, 0, 41, 57, 35, 44, 127,
            5, 0xD4, 2, 121, 3, 41, 36, 125, 64, 0, 41, 36, 30, 44, 127,
            5, 0xD4, 3, 122, 42, 125, 1, 0, 32, 44, 127,
            5, 0xD4, 4, 122, 38, 125, 1, 0, 36, 44, 127,
            5, 0xD4, 5, 122, 39, 125, 1, 0, 36, 44, 127,
            5, 0xD4, 6, 122, 28, 125, 14, 0, 32, 44, 127,
            5, 0xD4, 7, 122, 29, 125, 254, 0, 32, 44, 127,
            4
        ];
        byte[] program = new byte[142 + body.Length];
        "EV"u8.CopyTo(program);
        program[2] = 2;
        program[3] = 1;
        program[128] = 8;
        BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(130), (ushort)(body.Length + 6));
        program[137] = 1;
        program[140] = 4;
        body.CopyTo(program, 142);
        SelectorHost host = new();
        EventMachine machine = new(EventProgram.Parse(program), host, new byte[2048], host);
        var snapshot = machine.Capture();
        machine.Tick();
        Require(machine.Globals[0] == 64 && machine.Globals[1] == 64 && machine.Globals[2] == 192, "nested member comparison and operand order");
        Require(machine.Globals[3] == 0, "inactive Last Phoenix does not satisfy the script comparison");
        Require(machine.Globals[4] == 1 && machine.Globals[5] == 0, "the weapon fire bit comes from the attacker");
        Require(machine.Globals[6] == 1 && machine.Globals[7] == 1, "item reaction compares the command and unsigned gem id independently");
        host.Reaction = 0x01FE;
        host.Phoenix = true;
        host.Weapon = 4;
        host.Magic = 65;
        machine.Restore(snapshot);
        machine.Tick();
        Require(machine.Globals[4] == 0 && machine.Globals[5] == 1, "the current spell has a separate elemental mask");
        Require(machine.Globals[3] == 1, "the restored script sees a newly queued Last Phoenix");
        Require(machine.Globals[6] == 0 && machine.Globals[7] == 1, "the same sub-command of a different action does not count as an item");
        Require(machine.Globals[0] == 64 && machine.Globals[1] == 64 && machine.Globals[2] == 192, "nested comparison restored before execution");
    }

    private sealed class SelectorHost : IEventHost, IBattleEventHost
    {
        public int ActiveMask => 0xD0;

        public int ReadMember(int slot, int property)
        {
            return property switch
            {
                57 => slot == 6 ? 123 : 456,
                36 => 100 - slot,
                _ => throw new InvalidOperationException()
            };
        }

        public void WriteMember(int slot, int property, int value) => throw new InvalidOperationException();
        public EventResult Execute(EventObject actor, int opcode, EventArguments args) => throw new InvalidOperationException();
        public int Evaluate(EventObject actor, int operation, int[] operands) => throw new InvalidOperationException();
        public bool Phoenix { get; set; }
        public ushort Reaction { get; set; } = 0x0EFE;
        public int Weapon { get; set; } = 3;
        public int Magic { get; set; }

        public int ReadSystem(int index) => index switch
        {
            28 => Reaction >> 8,
            29 => Reaction & 255,
            38 => Weapon,
            39 => Magic,
            42 => Convert.ToInt32(Phoenix),
            _ => throw new InvalidOperationException()
        };

        public int ReadObject(int id, int property) => throw new InvalidOperationException();
    }

    internal static void TestScriptedFormation(Ff9Resources resources)
    {
        BattleResources scene = resources.LoadBattle(298);
        Ff9Battle weighted = Start(-1, out ulong normalState);
        Ff9Battle explicitGroup = Start(7, out _);
        Ff9Battle fallback = Start(scene.Scene.Patterns.Count, out ulong fallbackState);
        Require(weighted.PatternIndex == 5 && fallback.PatternIndex == 0 && normalState == fallbackState, "the sub-map still consumes the regular roll and falls back to group zero out of range");
        Require(explicitGroup.PatternIndex == 7 && explicitGroup.Units.Count == 2 && explicitGroup.Units[1].Monster == scene.Scene.Monsters[1], "the scripted group uses its own spawn list");
        Require(((IEventHost)explicitGroup).ReadSystem(31) == 7 && explicitGroup.Rewards.AbilityPoints == 1, "scripts and rewards see the same effective group");
        Require(Start(2, out _).PatternIndex == 2, "a zero-weight group may be selected explicitly");

        Ff9Battle Start(int pattern, out ulong state)
        {
            GameProgress progress = new();
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [0, -1, -1, -1];
            Ff9Battle battle = new(scene, progress, resources.Party, new byte[2048], seed: 1, pattern: pattern);
            state = progress.Random.State;
            return battle;
        }
    }

    internal static void TestRemovedEnemy(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [3, 6, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(271), progress, resources.Party, new byte[2048], 1);
        IBattleEventHost script = battle;
        for (int tick = 0; tick < 60 && battle.Phase != 4; tick++)
        {
            battle.Tick();
        }
        Require(battle.Phase == 4 && battle.ActiveMask == 51, "both Alexandria soldiers joined the fight");
        script.WriteMember(4, 36, 39);
        script.WriteMember(4, 33, 1);
        battle.Tick();
        Require(battle.ActiveMask == 35 && !battle.Finished && battle.Units[2].Alive, "one soldier left the battle while the other can still fight");
        script.WriteMember(5, 36, 0);
        for (int tick = 0; tick < 100 && !battle.Finished; tick++)
        {
            battle.Tick();
        }
        Require(battle.Finished && battle.Result == 1, "the only remaining soldier was defeated");
        Require(battle.Rewards.Experience == battle.Units[3].Monster!.Experience, "an escaped enemy neither prevents victory nor awards experience");
    }

    internal static void TestInterrupt(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [3, 0, 1, 4];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 600;
            member.Level = 12;
        }
        Ff9Battle battle = new(resources.LoadBattle(74), progress, resources.Party, new byte[2048], 1);
        string neutralized = battle.Resources.Messages[24];
        for (int tick = 0; tick < 300 && battle.BattleMessage != neutralized && !battle.Finished; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.Actions.Any(action => action is { Slot: 4, TargetMask: 32, Program: 64 }), "one enemy has transferred power to its partner");
        Require(battle.Actions.Last() is { Slot: < 4, TargetMask: 32, Damage: > 0 } && battle.BattleMessage == neutralized, "the attack reached the recipient and triggered the enemy script's interruption");
    }

    internal static void TestGuardedStance(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 600;
            member.Mp = member.MaxMp = 84;
            member.Level = 12;
        }
        progress.Party.Members[1].Abilities = [25, 30];
        progress.Party.Members[2].Abilities = [1];
        Ff9Battle battle = new(resources.LoadBattle(75), progress, resources.Party, new byte[2048], 1);
        bool readyWhileGuarded = false;
        for (int tick = 0; tick < 4000 && !battle.Finished; tick++)
        {
            readyWhileGuarded |= battle.ReadySlot != null && battle.Units[3].Defense == 255;
            battle.Tick(battle.AutoPlayInput());
        }
        Require(readyWhileGuarded && battle.Result == 1, "the party retains its turn until the temporary defense drops and wins");
        Require(!battle.Actions.Any(action => action is { Slot: 4, Ability: 3 }), "no attacks triggered the guarded earthquake counter");
    }

    internal static void TestMotionCounter(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 5];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 8000;
            member.Level = 15;
            member.Abilities = [];
        }
        Ff9Battle battle = new(resources.LoadBattle(83), progress, resources.Party, new byte[2048], 1);
        BattleUnit enemy = battle.Units.Single(unit => !unit.IsPlayer);
        for (int tick = 0; tick < 1400 && !battle.Finished; tick++)
        {
            int before = enemy.Hp;
            battle.Tick(battle.AutoPlayInput());
            if (battle.CurrentTiming is not { Kind: BattleActionKind.Counter, Ability: 2 } counter)
            {
                continue;
            }

            Require(battle.Actions.Last() is { Program: 8, Damage: 0 } && battle.BattleMessage != null, "the counter announces its message without invoking the physical program");
            while (battle.Frame < counter.End && !battle.Finished)
            {
                battle.Tick();
            }
            Require(enemy.Hp == before && counter.End - counter.Start == 54, "the motion plays to completion without a self-hit");
            battle.Tick();
            Require(battle.CurrentTiming != counter, "the actor leaves the motion-only sequence");
            return;
        }
        throw new InvalidOperationException("The scripted motion counter did not trigger.");
    }

    internal static void TestInstalled(Ff9Resources resources)
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_271") == "1")
        {
            TestLastAttacker(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_66") == "1")
        {
            TestMagicReserve(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_83") == "1")
        {
            TestMotionCounter(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_75") == "1")
        {
            TestGuardedStance(resources);
        }
        foreach (int id in new[] { 0, 15, 23, 24, 71, 136, 191, 300, 612, 935 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_{id}") == "1")
            {
                TestEnemyTurns(resources, id);
                BattleScriptTests.TestEnemySkill(resources, id);
            }
        }
        foreach (int id in new[] { 300, 326, 933 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_{id}") == "1")
            {
                TestTentRetry(resources, id);
            }
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_0") == "1")
        {
            TestOeilvertRoute(resources);
            TestSealSupplies(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_525") == "1")
        {
            TestProjectileChoice(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_935") == "1")
        {
            BattleStanceTests.TestMissingSequenceClip(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_882") == "1")
        {
            TestReverseSword(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_962") == "1")
        {
            TestEscapeHeat(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_933") == "1")
        {
            TestQueuedHeat(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_934") == "1")
        {
            TestLifeRecovery(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_932") == "1")
        {
            TestHeatAndRevival(resources);
            TestLastHit(resources);
            TestFailedRevivals(resources);
            TestMemoriaSupplies(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_70") == "1")
        {
            TestPendingEat(resources);
            TestFinishingStrike(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_107") == "1")
        {
            TestCasterSupport(resources);
            TestPotionChoice(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_116") == "1")
        {
            TestUndeadTarget(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_300") == "1")
        {
            TestPotionDiscipline(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_890") == "1")
        {
            TestConsecutiveRevival(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_160") == "1")
        {
            TestLastSurvivor(resources);
        }
        foreach (int id in new[] { 155, 160, 163 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_{id}") == "1")
            {
                TestEnemyTurns(resources, id);
                TestReturningParty(resources, id);
            }
        }
        foreach (int id in new[] { 915, 933, 938 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_{id}") == "1")
            {
                TestEnemyTurns(resources, id);
                BattleScriptTests.TestImpactStatus(resources, id);
                if (id == 938)
                {
                    BattleSnapshotTests.TestEntryCamera(resources, id);
                }
            }
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_915") == "1")
        {
            BattleSkillTests.CheckEmergencyRevival(resources, false);
            BattleSkillTests.CheckEmergencyRevival(resources, true);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_930") == "1")
        {
            TestEnemyTurns(resources, 930);
            TestOpeningDefense(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_74") == "1")
        {
            TestInterrupt(resources);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_112") == "1")
        {
            TestEnemyTurns(resources, 112);
        }
        if (Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_116") == "1")
        {
            TestEnemyTurns(resources, 116);
            TestElementReaction(resources);
        }
        foreach (int id in new[] { 316, 317, 318, 865, 866, 867, 892, 893, 934 })
        {
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_{id}") == "1")
            {
                TestEnemyTurns(resources, id);
                TestMultipleParts(resources, id);
            }
        }
        TestScriptedFormation(resources);
        TestRemovedEnemy(resources);
        BattleSkillTests.CheckShoulderEscape(resources);
        TestRewardItems(resources);
        TestMasteryOrder(resources);
        BattleSkillTests.Check(resources, 182);
        TestRewards(resources);
        TestSupportRewards(resources);
        TestStoryBattles(resources);
        TestAreaFormations(resources);
        TestSoloProgress(resources);
        TestTranceProgress(resources);
    }

    internal static void TestRewardItems(Ff9Resources resources)
    {
        GameProgress progress = new();
        progress.AddItem(240, 98);
        int[] drops = [240, 241, 242, 243, 244, 245, 240, 242, 246, 243];
        BattleRewards.Snapshot pending = new(0, 0, 0, 7, drops, []);
        BattleRewards rewards = BattleRewards.Restore(resources.LoadBattle(305).Scene, pending);
        Require(rewards.Items.SequenceEqual(drops), "pending slots survive restoration until the battle result");
        rewards.Pay(progress, resources.Party, [], new byte[2048]);
        Require(rewards.Items.SequenceEqual(drops.Take(8)), "the seventh distinct drop ends the result list after counting earlier duplicates");
        Require(progress.ItemCount(240) == 99 && rewards.OverflowGroups == 1, "a partial stack overflow is reported once");
        Require(progress.ItemCount(242) == 2 && progress.ItemCount(243) == 1 && progress.ItemCount(246) == 0, "inventory receives only the displayed quantities");
        Require(rewards.AwardedCard == 7 && progress.Cards.SequenceEqual([7]), "card delivery is independent of the item limit");
    }

    internal static void TestMasteryOrder(Ff9Resources resources)
    {
        PartyMember leader = Party(resources, 0).Party.Members[0];
        PartyCatalog catalog = resources.Party;
        leader.Equipment = [1, 116, 88, 149, 194];
        // The weapon and accessory both teach 101. Its last point comes from
        // the accessory, after the helmet and the accessory's first ability.
        foreach (int id in new[] { 101, 208, 238, 230, 233 })
        {
            int index = leader.AbilityIndex(catalog, id);
            int missing = id is 208 or 233 ? 1 : 2;
            leader.AbilityPoints[index] = catalog.Learnable[leader.MenuType][index].MaxAp - missing;
        }

        BattleMemberReward reward = BattleRewards.Award(leader, catalog, new byte[2048], 0, 2);
        Require(reward.Mastered.SequenceEqual([208, 233, 101, 238, 230]), "mastery notices follow the equipment slot that actually finishes each ability");
        Require(reward.MasteryTicks.SequenceEqual([1, 1, 1, 2, 2]), "each equipped copy contributes one point per AP tick");
        Require(reward.Mastered.All(id => leader.Learning(catalog, id) is { Mastered: true }), "mastery notices agree with ability progress");
        Require(BattleRewards.Award(leader, catalog, new byte[2048], 0, int.MaxValue).Mastered.Length == 0, "capped skills earn no duplicate notices");
    }

    private static void TestSupportRewards(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 1, 5);
        PartyCatalog catalog = resources.Party;
        progress.Party.Join(catalog, 5, true, 5, catalog.Categories[5], 5);
        PartyMember leader = progress.Party.Members[0];
        PartyMember blueMage = progress.Party.Members[5];
        Learn(leader, SupportAbility.LevelUp);
        Learn(leader, SupportAbility.AbilityUp);
        Learn(blueMage, SupportAbility.Millionaire);
        blueMage.Hp = 0;
        int gil = progress.Gil;
        int skill = Array.FindIndex(catalog.Learnable[leader.MenuType], row => row.Id == 101);
        Ff9Battle battle = Fight(resources, 305, progress, 26);
        Require(battle.Result == 1 && battle.Rewards.Paid, "support reward encounter completed");
        Require(battle.Rewards.Members[0].Experience == 34 && battle.Rewards.Members[1].Experience == 23, "bonus uses the truncated individual experience share");
        Require(leader.AbilityPoints[skill] == 2, "double equipment AP");
        Require(!battle.Rewards.Members.ContainsKey(5) && progress.Gil == gil + 270 && battle.Rewards.Gil == 270, "party gil bonus includes a KO member without awarding them AP or experience");
        progress.Party.ValidateAndRestore(catalog);
        Require(leader.Capacity == leader.MaxCapacity - 10 && leader.HasSupport(SupportAbility.LevelUp), "level growth preserves both support costs");

        void Learn(PartyMember member, SupportAbility ability)
        {
            PartyAbility[] skills = catalog.Learnable[member.MenuType];
            int index = Array.FindIndex(skills, row => row.Id == catalog.Abilities.Length + (int)ability);
            member.AbilityPoints[index] = skills[index].MaxAp;
            progress.Party.Join(catalog, member.Slot, false, 255, 255, 255);
            Require(member.ToggleSupport(catalog, ability), $"equip {ability}");
        }
    }

    private static void TestRewards(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 1, 2);
        progress.Party.Members[2].Hp = 0;
        PartyMember leader = progress.Party.Members[0];
        leader.Capacity = 0;
        leader.MagicGrowth = 31;
        int magic = leader.Magic;
        int gil = progress.Gil;
        int inventory = progress.ItemCount(240);
        int cards = progress.Cards.Count;
        // The optional action camera and enemy status roll precede the loot rolls.
        Ff9Battle battle = Fight(resources, 305, progress, 26);
        Require(battle.Result == 1 && battle.PatternIndex == 4 && battle.Rewards.Paid, "ordinary victory in a weighted formation");
        Require(battle.Rewards is { Experience: 46, AbilityPoints: 1, Gil: 180, Card: 1 }, "two defeated monsters and formation AP");
        Require(battle.VictoryPose && battle.Rewards.Members.Count == 2 && battle.Rewards.Members[0] is { Experience: 23, Levels: 1 } && !battle.Rewards.Members.ContainsKey(2), "result screen uses the actual experience recipients");
        Require(progress.Gil == gil + 180 && progress.ItemCount(240) == inventory + 1 && progress.Cards.Count == cards + 1 && progress.Cards[^1] == 1, "treasure, gil and card delivered");
        Require(progress.Party.Members.Take(2).All(member => member is { Level: 2, Experience: 23 } && member.AbilityPoints.Sum() > 0), "shared experience crosses a level and advances equipped skills");
        Require(leader.MagicGrowth >= 34 && leader.Magic == magic + 1 && leader.CapacityGrowth == 5, "fractional growth and capacity bonus across level-up");
        Require(progress.Party.Members[2].Experience == 0 && progress.Party.Members[2].AbilityPoints.Sum() == 0, "incapacitated member excluded");
        byte[] paid = JsonSerializer.SerializeToUtf8Bytes(progress);
        battle.Tick(battle.AutoPlayInput());
        Require(paid.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(progress)), "payout finality");

        GameProgress restored = JsonSerializer.Deserialize<GameProgress>(paid)!;
        restored.Party.ValidateAndRestore(resources.Party);
        Ff9Battle next = new(resources.LoadBattle(67), restored, resources.Party, new byte[2048]);
        Require(next.Units[0].Magic == leader.Magic && restored.Party.Members[0].MagicGrowth == leader.MagicGrowth, "saved fractional growth");
        Require(next.Units[0].Level == 2 && next.Units[0].Hp == progress.Party.Members[0].Hp && restored.Cards.SequenceEqual(progress.Cards), "field save restores rewards for the next formation");
        next.Tick();
        Require(next.Frame == 1, "next battle started");
    }

    private static void TestStoryBattles(Ff9Resources resources)
    {
        foreach (int id in new[] { 338, 335, 334 })
        {
            GameProgress party = id == 338 ? Party(resources, 0, 5, 6, 7) : Party(resources, 0, 1, 2);
            Ff9Battle battle = Fight(resources, id, party, 1);
            Require(battle.Result == 1 && !battle.Rewards.Paid, $"theatre encounter {id} takes the event result route");
        }

        // Wait until the captive has actually been hit before opening the command menu.
        Ff9Battle first = new(resources.LoadBattle(302), Party(resources, 0, 3), resources.Party, new byte[2048], seed: 1);
        for (int frame = 0; frame < 3000 && !first.Finished; frame++)
        {
            first.Tick(first.MessageValues.ContainsKey(0) ? first.AutoPlayInput() : default);
        }
        Require(first.Result == 1 && first.Actions.Any(action => action.Kind == BattleActionKind.Trance), "scripted trance and first rescue");
        Require(first.Actions.Any(action => action is { Kind: BattleActionKind.Spell, Program: 19 }) && first.Actions.Any(action => action is { Kind: BattleActionKind.Item, TargetMask: 32 }), "trance skill and captive healing");
        GameProgress wounded = Party(resources, 0, 3);
        wounded.Party.Members[0].Hp = wounded.Party.Members[0].MaxHp / 2;
        Ff9Battle urgent = Fight(resources, 302, wounded, 1);
        Require(urgent.Result == 1 && urgent.Actions.Any(action => action is { Kind: BattleActionKind.Spell, Slot: 0, Program: 19 }) && urgent.Actions.Any(action => action is { Kind: BattleActionKind.Item, Slot: 1 }), "wounded trance user delegates restoratives to the ally");

        GameProgress progress = Party(resources, 0, 3);
        int gil = progress.Gil;
        Ff9Battle second = Fight(resources, 301, progress, 1);
        Require(second.Result == 1 && second.Rewards is { Paid: true, AbilityPoints: 3 } && progress.Gil == gil + 436, "scripted registration awards the second rescue bonus once");
        Require(Fight(resources, 295, Party(resources, 0), 1).Result == 1, "solo duel");
        Ff9Battle boss = Fight(resources, 303, Party(resources, 0, 1, 3, 7), 1);
        Require(boss.Result == 1 && boss.Actions.Any(action => action is { Kind: BattleActionKind.Spell, Program: 9 }) && boss.Units[3].Active, "reserve member rejoins during the forest boss battle");
    }

    internal static void TestMagicTeam(Ff9Resources resources, int encounter)
    {
        GameProgress progress = encounter == 294 ? Party(resources, 3, 0, 1, 2) : Party(resources, 1, 0, 3);
        progress.LastBattle = encounter;
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 300;
        }
        progress.AddItem(236, 14);

        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(encounter), progress, resources.Party, globals, 1);
        Ff9Battle? resumed = null;
        int[] mp = battle.Units.Select(unit => unit.Mp).ToArray();
        int[] hp = new int[4];
        int seen = 0;
        int previous = 0;
        for (int tick = 0; tick < 3000 && !battle.Finished; tick++)
        {
            FieldInput input = battle.AutoPlayInput();
            if (resumed != null)
            {
                Require(input == resumed.AutoPlayInput(), "counter history leads to the same decision after restore");
                resumed.Tick(input);
            }
            progress.Ticks++;
            if (battle.ReadySlot != null && battle.SelectedTarget >= 0)
            {
                Require(battle.SelectedAbility >= 0, "a selectable command exposes its ability to the HUD");
            }
            foreach (BattleUnit unit in battle.Units)
            {
                if (unit.IsPlayer)
                {
                    hp[unit.Slot] = unit.Hp;
                }
            }
            battle.Tick(input);
            if (battle.Actions.Count == seen)
            {
                continue;
            }

            BattleAction action = battle.Actions[seen++];
            if (encounter == 294 && resumed == null && action is { Kind: BattleActionKind.Counter, Program: 9, TargetMask: 7 })
            {
                resumed = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
            }
            if (action.Kind != BattleActionKind.Spell)
            {
                continue;
            }

            BattleUnit caster = battle.Units[action.Slot];
            mp[action.Slot] -= resources.Party.Abilities[action.Ability].MpCost;
            Require(caster.Mp == mp[action.Slot], "the selected caster pays the cost of each magic command");
            Require(battle.CurrentTiming?.Impact == action.Frame, "magic command lands at the effect callback");
            if (action.Program == 63)
            {
                Require(caster.Member?.CharacterId == 3 && action.Ability == 50 && action.Damage > 100 && action.TargetMask == 16, "Steiner combines his weapon with Vivi's learned black magic");
            }
            if (action.Program == 10)
            {
                Require(action.Damage < 0 && action.TargetMask == 15, "split Cure reaches every party member");
                int restored = 0;
                foreach (BattleUnit unit in battle.Units.Where(unit => unit.IsPlayer))
                {
                    BattleImpact impact = unit.LastImpact ?? throw new InvalidOperationException("No group Cure impact.");
                    int amount = -impact.Damage.GetValueOrDefault();
                    Require(impact.Frame == action.Frame && amount > 0, "Cure impacts all members on the same tick");
                    Require(unit.Hp == Math.Min(unit.MaxHp, hp[unit.Slot] + amount), "each member receives its full share up to maximum HP");
                    restored += amount;
                }
                Require(restored == -action.Damage, "group total agrees with the individual Cure results");
            }
            if (action.Program == 9)
            {
                Require(caster.Trance < previous || previous == 0, "a double cast spends half a turn of trance on each spell");
                previous = caster.Trance;
            }
        }

        Require(battle.Finished && battle.Result == (encounter == 294 ? 1 : 5), "the installed AI terminates the encounter with its scripted result");
        Require(battle.Actions.Any(action => action.Program == 63), "Fire Sword reaches the opponent");
        if (encounter == 294)
        {
            Require(battle.Actions.Any(action => action.Program == 10), "the healer casts group Cure");
            Require(resumed is { Finished: true, Result: 1 } && battle.Actions.SequenceEqual(resumed.Actions), "the response to group fire survives a standalone save");
            BattleAction response = battle.Actions.First(action => action.Kind == BattleActionKind.Counter);
            Require(battle.Actions.Any(action => action is { Kind: BattleActionKind.Spell, Slot: 2, Ability: 25 } && action.Frame < response.Frame), "the mage first tries Fire");
            Require(battle.Actions.Any(action => action is { Kind: BattleActionKind.Attack, Slot: 2 } && action.Frame > response.Frame), "after a matching group counter the mage uses a weapon");
        }
        else
        {
            Require(battle.Actions.Count(action => action is { Kind: BattleActionKind.Spell, Program: 9 }) == 4 && battle.Units[0].Trance == 0, "two successive double casts complete before trance ends");
        }
    }

    private static void TestAreaFormations(Ff9Resources resources)
    {
        foreach (int id in new[] { 67, 304, 305, 306, 309, 310, 22, 23, 24, 27, 28, 29 })
        {
            TestEnemyTurns(resources, id);

            Ff9Battle battle = Fight(resources, id, Party(resources, 0, 1, 2, 3), 1);
            Require(battle.Result == 1 && battle.Rewards.Paid && battle.Actions.Any(action => action.Kind == BattleActionKind.Attack), $"formation {id} completed with commands");
        }
    }

    internal static void TestEnemyTurns(Ff9Resources resources, int id)
    {
        BattleResources encounter = resources.LoadBattle(id);
        int lower = 0;
        for (int pattern = 0; pattern < encounter.Scene.Patterns.Count && lower < 100; pattern++)
        {
            int upper = Math.Min(100, lower + encounter.Scene.Patterns[pattern].Rate);
            if (upper <= lower)
            {
                continue;
            }

            CheckEnemyTurn(resources, encounter, pattern, lower, upper);
            lower = upper;
        }
    }

    private static GameProgress PhysicalTeam(Ff9Resources resources, int id)
    {
        GameProgress progress = new() { LastBattle = id };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 9000;
            member.Mp = member.MaxMp = 0;
            member.Level = 95;
            member.Strength = 95;
            member.Defense = 64;
            member.MagicDefense = 70;
        }
        progress.Party.Members[0].Equipment[0] = 15;
        progress.Party.Members[3].Equipment[0] = 25;
        return progress;
    }

    internal static void TestTentRetry(Ff9Resources resources, int id)
    {
        GameProgress progress = new() { LastBattle = id };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        progress.Inventory.Clear();
        progress.AddItem(253, 2);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, seed: id == 326 ? 6 : 2, retainEffectGraphics: false);
        foreach (BattleUnit unit in battle.Units.Where(unit => unit.IsPlayer))
        {
            unit.Atb = unit.MaxAtb;
        }

        if (id == 326)
        {
            Ff9Battle optional = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress supplies, out _);
            for (int tick = 0; tick < 600 && !optional.Actions.Any(action => action.Slot < 4); tick++)
            {
                optional.Units[^1].Atb = 0;
                optional.Tick(optional.AutoPlayInput(allowTent: false));
            }
            Require(supplies.ItemCount(253) == 2 && optional.Actions.Any(action => action.Slot < 4), "the party can fight without using the Tents reserved for resting");
        }
        BattleCondition ailments = id == 933 ? BattleCondition.Silence : BattleCondition.Blind | BattleCondition.Silence;
        BattleUnit enemy = battle.Units.Single(unit => !unit.IsPlayer);
        for (int tick = 0; tick < 600 && progress.ItemCount(253) == 2; tick++)
        {
            enemy.Atb = 0;
            battle.Tick(battle.AutoPlayInput());
        }
        Require(progress.ItemCount(253) == 1 && !enemy.Has(ailments), $"formation {id} needs a second attempt after a failed roll");
        Require(battle.Capture(false).Queue.Length == 0, "other actors wait for the Tent outcome while another is available");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        for (int tick = 0; tick < 400 && resumed.ItemCount(253) > 0; tick++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick(copy.AutoPlayInput());
        }
        BattleUnit target = copy.Units[^1];
        Require(resumed.ItemCount(253) == 0 && (target.Status & (uint)ailments) == (uint)ailments, $"formation {id} applies the second status roll after loading");
        Require(target.Hp == target.MaxHp && copy.Actions.Where(action => action.Slot < 4).All(action => action is { Kind: BattleActionKind.Item, Ability: 253 }), "neither Tent undoes damage from party attacks");
    }

    internal static void TestPotionDiscipline(Ff9Resources resources)
    {
        foreach (int hp in new[] { 4, 154 })
        {
            GameProgress progress = PhysicalTeam(resources, 300);
            progress.Party.Slots = [0, -1, -1, -1];
            progress.Party.Members[0].MaxHp = 400;
            progress.Party.Members[0].Hp = hp;
            progress.Inventory.Clear();
            progress.AddItem(236, 1);
            byte[] globals = new byte[2048];
            Ff9Battle initial = new(resources.LoadBattle(300), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
            BattleAction storm = new(0, BattleActionKind.EnemyCommand, 4, 1, 0, 93, 396, false, false);
            Ff9Battle.Snapshot saved = initial.Capture(false) with { Actions = [storm] };
            Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, false);
            Ff9Battle.Command order = PlanTurn(battle, 0);
            if (hp == 4)
            {
                Require(order is { Kind: BattleActionKind.Item, Ability: 236, TargetMask: 1 }, "single-digit HP needs immediate recovery");
            }
            else
            {
                Require(order is { Kind: BattleActionKind.Attack, TargetMask: 16 }, "one potion after the reduction is enough to resume attacking");
            }
        }
    }

    internal static void TestMagicReserve(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 1, 2);
        progress.LastBattle = 66;
        progress.Inventory.Clear();
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 600;
        }
        PartyMember caster = progress.Party.Members[1];
        caster.Mp = 43;
        caster.MaxMp = 84;
        caster.Abilities = [25, 30];
        caster.Magic = 30;
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(66), progress, resources.Party, globals, seed: 111, retainEffectGraphics: false);
        Require(battle.Units.Count(unit => !unit.IsPlayer) == 1, "the reserve applies to a single guard");
        Ff9Battle supplied = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress restored, out _);
        restored.AddItem(238, 1);
        Require(PlanTurn(battle, 1) is { Kind: BattleActionKind.Attack }, "keep a magic reserve when other attackers can handle a lone guard");
        Require(PlanTurn(supplied, 1) is { Kind: BattleActionKind.Spell }, "a restored mage with an Ether available can spend the reserve");
    }

    internal static void TestPotionChoice(Ff9Resources resources)
    {
        foreach (bool chemist in new[] { false, true })
        {
            GameProgress progress = Party(resources, 0);
            progress.LastBattle = 107;
            PartyMember actor = progress.Party.Members[0];
            actor.Hp = 100;
            actor.MaxHp = 500;
            actor.EquippedSupport = chemist ? 1UL << (int)SupportAbility.Chemist : 0;
            progress.Inventory.Clear();
            progress.AddItem(236, 1);
            progress.AddItem(237, 1);
            byte[] globals = new byte[2048];
            Ff9Battle battle = new(resources.LoadBattle(107), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
            int item = chemist ? 236 : 237;
            Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Item, TargetMask: 1 } order && order.Ability == item, "the restorative shortcut accounts for the user's Chemist bonus");
            progress.Ticks = battle.Frame;
            Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
            for (int tick = 0; tick < 240 && resumed.ItemCount(item) != 0; tick++)
            {
                copy.Units[^1].Atb = 0;
                copy.Tick();
            }
            Require(copy.Units[0].Hp == (chemist ? 400 : 500) && resumed.ItemCount(item) == 0 && resumed.ItemCount(chemist ? 237 : 236) == 1, "the queued potion restores HP once and leaves the other item in stock");
        }
    }

    internal static void TestCasterSupport(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 107 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [2, 1, -1, -1];
        progress.Inventory.Clear();
        progress.AddItem(238, 2);
        PartyMember caster = progress.Party.Members[1];
        caster.Abilities = [34];
        caster.Equipment[0] = 73;
        caster.Magic = 30;
        caster.Mp = 4;
        caster.MaxMp = 88;
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(107), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        BattleAction spell = new(0, BattleActionKind.Spell, 1, 16, 34, 9, 570, false, false);
        Ff9Battle.Snapshot saved = initial.Capture(false) with { Actions = [spell] };
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, false);
        Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Item, Ability: 238, TargetMask: 2 }, "a weaker ally can supply Ether through the item menu");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        for (int tick = 0; tick < 240 && resumed.ItemCount(238) == 2; tick++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick();
        }
        Require(resumed.ItemCount(238) == 1 && copy.Units[1].Mp == caster.MaxMp, "the submitted Ether restores MP once after loading");
        Require(PlanTurn(copy, 1) is { Kind: BattleActionKind.Spell, Ability: 34, TargetMask: 16 }, "the restored MP pays for the next offensive spell");

        progress.Inventory.Clear();
        progress.AddItem(239, 2);
        Ff9Battle healthy = Ff9Battle.Restore(resources, progress, globals, saved, false);
        Require(PlanTurn(healthy, 0) is not { Kind: BattleActionKind.Item, Ability: 239 }, "save Elixirs when the mage only needs MP");
        Ff9Battle wounded = Ff9Battle.Restore(resources, progress, globals, saved, false);
        wounded.Units[1].Hp = wounded.Units[1].MaxHp / 2;
        Require(PlanTurn(wounded, 0) is { Kind: BattleActionKind.Item, Ability: 239, TargetMask: 2 }, "restore both HP and MP when the party is out of Ether");
        progress.Ticks = wounded.Frame;
        copy = BattleSnapshotTests.Resume(resources, wounded, progress, globals, out resumed, out _);
        for (int tick = 0; tick < 240 && resumed.ItemCount(239) == 2; tick++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick();
        }
        Require(resumed.ItemCount(239) == 1 && copy.Units[1].Hp == caster.MaxHp && copy.Units[1].Mp == caster.MaxMp, "the submitted Elixir restores both pools once after loading");
        Require(PlanTurn(copy, 1) is { Kind: BattleActionKind.Spell, Ability: 34, TargetMask: 16 }, "the mage can act after consuming the Elixir");
    }

    internal static void TestLastSurvivor(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 3, 5);
        progress.LastBattle = 160;
        progress.Party.Join(resources.Party, 5, false, 5, 0, 5);
        progress.Party.Members[3].MaxHp = 1802;
        progress.Party.Members[3].Hp = 110;
        progress.Party.Members[5].Hp = 0;
        progress.Inventory.Clear();
        progress.AddItem(237, 2);
        progress.AddItem(239, 1);
        progress.AddItem(240, 2);
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(160), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        for (int tick = 0; tick < 4; tick++)
        {
            initial.Tick();
        }
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Actions = [new BattleAction(3, BattleActionKind.EnemyCommand, 4, 6, 2, 100, 2808, false, false)]
        };
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        Require(PlanTurn(battle, 1) is { Kind: BattleActionKind.Item, Ability: 239, TargetMask: 2 }, "the sole surviving fighter can use an Elixir after a party-wide strike");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        for (int frame = 0; frame < 250 && resumed.ItemCount(239) > 0; frame++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick();
        }
        Require(resumed.ItemCount(239) == 0 && copy.Units[1].Hp == copy.Units[1].MaxHp && resumed.ItemCount(240) == 2, "the submitted recovery survives loading and preserves both revivals");

        Ff9Battle.Snapshot afterPotion = saved with
        {
            Actions =
            [
                new BattleAction(2, BattleActionKind.EnemyCommand, 4, 6, 2, 100, 2808, false, false),
                new BattleAction(3, BattleActionKind.Item, 1, 2, 237, 69, -450, false, false)
            ]
        };
        progress.Ticks = initial.Frame;
        Ff9Battle reactive = Ff9Battle.Restore(resources, progress, globals, afterPotion, retainEffectGraphics: false);
        reactive.Units[1].Member!.EquippedSupport |= 1UL << (int)SupportAbility.AutoPotion;
        reactive.Units[1].Hp = 560;
        Require(PlanTurn(reactive, 1) is { Kind: BattleActionKind.Item, Ability: 239, TargetMask: 2 }, "an automatic potion must not hide a threatening party-wide strike");

        GameProgress team = Party(resources, 0, 3);
        team.LastBattle = 931;
        team.Inventory.Clear();
        team.AddItem(239, 1);
        team.AddItem(237, 3);
        team.Party.Members[3].MaxHp = 4000;
        team.Party.Members[3].Hp = 100;
        Ff9Battle dragon = new(resources.LoadBattle(931), team, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        Ff9Battle.Snapshot start = dragon.Capture(false);
        Ff9Battle before = Ff9Battle.Restore(resources, team, globals, start, retainEffectGraphics: false);
        Require(PlanTurn(before, 0) is not { Kind: BattleActionKind.Item, Ability: 239 }, "keep the Elixir before seeing a sweep");
        Ff9Battle.Snapshot hit = start with
        {
            Actions = [new BattleAction(0, BattleActionKind.EnemyCommand, 4, 3, 2, 100, 2300, false, false)]
        };
        Ff9Battle after = Ff9Battle.Restore(resources, team, globals, hit, retainEffectGraphics: false);
        Require(PlanTurn(after, 0) is { Kind: BattleActionKind.Item, Ability: 239, TargetMask: 2 }, "restore the ally who could survive another Shockwave before entering the finishing phase");
    }

    internal static void TestFinishingStrike(Ff9Resources resources)
    {
        GameProgress progress = PhysicalTeam(resources, 70);
        progress.Inventory.Clear();
        progress.AddItem(237, 1);
        progress.Party.Members[0].Hp = 4;
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(70), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        initial.Units[^1].Hp = 100;
        initial.Tick();
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Actions = [new BattleAction(0, BattleActionKind.Item, 2, 1, 240, 72, -4, false, false)]
        };
        Ff9Battle copy = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        Require(PlanTurn(copy, 3) is { Kind: BattleActionKind.Attack, TargetMask: 16 }, "finish the last enemy before topping up the revived actor");
    }

    internal static void TestLastAttacker(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 3, 0);
        progress.LastBattle = 271;
        progress.Inventory.Clear();
        progress.AddItem(240, 2);
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(271), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        initial.Units[1].Status |= (uint)BattleCondition.Death;
        initial.Units[1].Hp = 0;
        initial.Units[2].Hp = 1;
        initial.Tick();
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Actions = [new BattleAction(0, BattleActionKind.Item, 0, 2, 240, 72, -4, false, false)]
        };
        Ff9Battle copy = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        Require(copy.Units.Count(unit => !unit.IsPlayer && unit.Alive) == 2, "two opponents can attack before a revived ally acts");
        Require(PlanTurn(copy, 0) is { Kind: BattleActionKind.Attack, TargetMask: 16 }, "the sole attacker reduces enemy numbers before attempting another revival");
    }

    internal static void TestReverseSword(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 3, 1);
        PartyMember knight = progress.Party.Members[3];
        knight.Equipment[0] = 16;
        knight.Row = 1;
        knight.Mp = knight.MaxMp = 100;
        progress.Party.Members[1].Abilities = [25];
        Ff9Battle battle = new(resources.LoadBattle(882), progress, resources.Party, new byte[2048], seed: 1, retainEffectGraphics: false);
        battle.Units[0].Atb = battle.Units[0].MaxAtb;
        for (int tick = 0; tick < 60 && battle.ReadySlot == null; tick++)
        {
            battle.Tick();
        }
        battle.Tick(new FieldInput(Ff9Session.MenuButton));
        Require(battle.Choices.Any(choice => choice.CommandId == 31), "the knight can use Sword Magic with this partner");
        Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Attack }, "the reversed weapon strike wins over unreversed Fire Sword");
    }

    internal static void TestEscapeHeat(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, false);
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 11765);
        session.ChangeField(2922);
        GameProgress progress = session.Progress;
        progress.LastBattle = 962;
        progress.Gil = 5000;
        progress.Inventory.Clear();
        progress.Party.Slots = [3, 0, -1, -1];
        Ff9Battle initial = new(resources.LoadBattle(962), progress, resources.Party, session.Machine.Globals, seed: 1, retainEffectGraphics: false);
        initial.Units[0].Atb = initial.Units[0].MaxAtb;
        for (int tick = 0; tick < 900 && (initial.ReadySlot != 0 || (initial.Frame & 1) != 0); tick++)
        {
            initial.Units[^1].Atb = 0;
            initial.Tick();
        }
        const int run = 0xc00;
        Require(initial.ReadySlot == 0 && Ff9AutoPlayRoute.BattleInput(session, initial).Buttons == (run | Ff9Session.CancelButton), "Steiner normally defends while the party runs");
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Queue = [new Ff9Battle.Command(BattleActionKind.EnemyCommand, 4, 3, 6)]
        };
        Ff9Battle queued = Ff9Battle.Restore(resources, progress, session.Machine.Globals, saved, retainEffectGraphics: false);
        Require(Ff9AutoPlayRoute.BattleInput(session, queued).Buttons == run, "hold both shoulders without queuing Defend behind Jet Fire");
        initial.Units[0].Status |= (uint)BattleCondition.Heat;
        initial.Units[0].StatusTime[24] = 1000;
        Ff9Battle heated = Ff9Battle.Restore(resources, progress, session.Machine.Globals, initial.Capture(false), retainEffectGraphics: false);
        FieldInput input = Ff9AutoPlayRoute.BattleInput(session, heated);
        Require(input.Buttons == run, "continue holding both shoulders when the ready runner already has Heat");
        heated.Tick(input);
        Require(heated.Units[0].Alive && heated.Units[0].RunningAway && !heated.Units[0].Queued, "running preserves the actor and does not spend the turn");
    }

    internal static void TestQueuedHeat(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 3);
        progress.LastBattle = 933;
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(933), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        initial.Units[0].Atb = initial.Units[0].MaxAtb;
        for (int tick = 0; tick < 900 && initial.ReadySlot != 0; tick++)
        {
            initial.Units[^1].Atb = 0;
            initial.Tick();
        }
        Require(initial.ReadySlot == 0 && initial.AutoPlayInput() != default, "an attacker can submit an order before the sweep");
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Queue = [new Ff9Battle.Command(BattleActionKind.EnemyCommand, 4, 3, 6)]
        };
        Ff9Battle waiting = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        Require(waiting.ReadySlot == 0 && waiting.AutoPlayInput() == default, "hold ordinary attacks that would execute immediately after a queued Heat sweep");
    }

    internal static void TestLifeRecovery(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 6);
        progress.LastBattle = 934;
        progress.Party.Join(resources.Party, 6, false, 6, 2, 6);
        progress.Party.Members[0].Hp = 0;
        progress.Party.Members[0].MaxHp = 2500;
        progress.Party.Members[6].Abilities = [5];
        progress.Party.Members[6].Mp = progress.Party.Members[6].MaxMp = 100;
        progress.Inventory.Clear();
        progress.AddItem(240, 2);
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(934), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        for (int tick = 0; tick < 6; tick++)
        {
            initial.Tick();
        }
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Actions =
            [
                new BattleAction(1, BattleActionKind.Item, 1, 1, 240, 72, -3, false, false),
                new BattleAction(2, BattleActionKind.EnemyCommand, 4, 3, 1, 9, 1000, false, false),
                new BattleAction(3, BattleActionKind.Item, 1, 1, 240, 72, -4, false, false),
                new BattleAction(4, BattleActionKind.EnemyCommand, 4, 3, 1, 9, 1000, false, false)
            ]
        };
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        Require(PlanTurn(battle, 1) is { Kind: BattleActionKind.Spell, Ability: 5, TargetMask: 1 }, "revive with Life after two immediate knockouts cost two feathers");
    }

    internal static void TestFailedRevivals(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 3);
        progress.LastBattle = 932;
        progress.Party.Members[3].Hp = 0;
        progress.Inventory.Clear();
        progress.AddItem(240, 2);
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(932), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        for (int tick = 0; tick < 6; tick++)
        {
            initial.Tick();
        }
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Actions =
            [
                new BattleAction(1, BattleActionKind.Item, 0, 2, 240, 72, -3, false, false),
                new BattleAction(2, BattleActionKind.EnemyCommand, 4, 2, 0, 8, 2000, false, false),
                new BattleAction(3, BattleActionKind.Item, 0, 2, 240, 72, -4, false, false),
                new BattleAction(4, BattleActionKind.EnemyCommand, 4, 2, 0, 8, 2000, false, false)
            ]
        };
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Attack, TargetMask: 16 }, "give the last fighter an attacking turn after two immediate knockouts");
    }

    internal static void TestLastHit(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 3);
        progress.LastBattle = 932;
        PartyMember survivor = progress.Party.Members[0];
        survivor.Row = 0;
        survivor.MaxHp = 2685;
        survivor.Hp = 585;
        survivor.Defense = 28;
        progress.Inventory.Clear();
        progress.AddItem(239, 1);
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(932), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        initial.Units[^1].Hp = 1;
        Require(PlanTurn(initial, 1) is { Kind: BattleActionKind.Item, Ability: 239, TargetMask: 1 }, "restore the strongest survivor before the monster's parting sweep");
        progress.Ticks = initial.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, initial, progress, globals, out GameProgress resumed, out _);
        for (int tick = 0; tick < 240 && resumed.ItemCount(239) > 0; tick++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick();
        }
        Require(resumed.ItemCount(239) == 0 && copy.Units[0].Hp == survivor.MaxHp, "the submitted Elixir reaches the back row after loading");
        Require(PlanTurn(copy, 0) is { Kind: BattleActionKind.Attack, TargetMask: 16 }, "the restored party can now finish the encounter");
    }

    internal static void TestHeatAndRevival(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 932 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 3, 1, 2];
        progress.Party.Members[2].Hp = 0;
        progress.Party.Members[1].Abilities = [31];
        progress.Party.Members[1].Mp = progress.Party.Members[1].MaxMp = 100;
        progress.Inventory.Clear();
        progress.AddItem(240, 2);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(932), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        BattleUnit heated = battle.Units[0];
        heated.Atb = heated.MaxAtb;
        heated.Status |= (uint)BattleCondition.Heat;
        heated.StatusTime[24] = 1000;
        Require(PlanTurn(battle, 1) is { Kind: BattleActionKind.Item, Ability: 240, TargetMask: 8 }, "another actor can revive an ally while the mage has a weakness to exploit");
        Require(heated.Alive && !heated.Queued && heated.Has(BattleCondition.Heat), "the menu cycles past a heated actor without spending that turn");

        GameProgress healer = new() { LastBattle = 932 };
        PartyState.Initialize(resources.Party, healer);
        healer.Party.Slots = [2, 0, -1, -1];
        healer.Party.Members[2].Abilities = [1];
        healer.Party.Members[2].Mp = healer.Party.Members[2].MaxMp = 100;
        Ff9Battle initial = new(resources.LoadBattle(932), healer, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        initial.Units[0].Atb = initial.Units[0].MaxAtb;
        for (int tick = 0; tick < 900 && initial.ReadySlot != 0; tick++)
        {
            initial.Units[^1].Atb = 0;
            initial.Tick();
        }
        Require(initial.ReadySlot == 0 && initial.AutoPlayInput() != default, "the healer can act before a threat enters the queue");
        healer.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Queue = [new Ff9Battle.Command(BattleActionKind.EnemyCommand, 4, 2, 0)]
        };
        Ff9Battle waiting = Ff9Battle.Restore(resources, healer, globals, saved, retainEffectGraphics: false);
        Require(waiting.ReadySlot == 0 && waiting.AutoPlayInput() == default, "let the impending enemy hit resolve before committing the healer");
    }

    internal static void TestProjectileChoice(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 525 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Join(resources.Party, 7, false, 7, 0, 7);
        progress.Party.Slots = [7, -1, -1, -1];
        progress.Inventory.Clear();
        progress.AddItem(22, 1);
        progress.AddItem(85, 1);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(525), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Throw, Ability: 85, TargetMask: 16 }, "Throw chooses the dedicated projectile over stronger equippable weapons");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        Require(copy.AvailableItemCount(85) == 0 && copy.AvailableItemCount(22) == 1, "the submitted throw reserves only the projectile");
        for (int tick = 0; tick < 240 && resumed.ItemCount(85) > 0; tick++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick();
        }
        Require(resumed.ItemCount(85) == 0 && resumed.ItemCount(22) == 1 && copy.Units[^1].Hp < battle.Units[^1].Hp, "a loaded throw consumes one projectile on impact");
    }

    internal static void TestDuelRoute(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, false);
        GameProgress progress = session.Progress;
        progress.Inventory.Clear();
        progress.Gil = 5000;
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 6800);
        session.ChangeField(1600);
        Require(Ff9AutoPlayRoute.Objective(session, 6800, default) == "8/2", "return to the mountain path when the local shop is closed and the party lacks healing");
        session.ChangeField(1509);
        Require(Ff9AutoPlayRoute.Objective(session, 6800, default) == "3/3", "open the item counter in Conde Petie");
        session.State.Shop = new ShopMenu { Shop = 27 };
        Ff9AutoPlayController driver = new(session);
        for (int tick = 0; tick < 600 && session.State.Shop != null; tick++)
        {
            session.Tick(driver.NextInput());
        }
        Require(session.State.Shop == null && progress.ItemCount(236) == 40 && progress.ItemCount(240) == 15, "stock for the duel and the following battles");
        Require(progress.Gil == 5000 - 40 * resources.Party.Items[236].Price - 15 * resources.Party.Items[240].Price, "the route pays the selected shop's prices");
        session.ChangeField(1600);
        Require(Ff9AutoPlayRoute.Objective(session, 6800, default) == "7/2", "resume the rescue rather than revisiting the shop");
    }

    internal static void TestMemoriaSupplies(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, false);
        session.Progress.Inventory.Clear();
        session.Progress.AddItem(237, 36);
        session.Progress.AddItem(240, 71);
        session.Progress.AddItem(253, 3);
        session.Progress.AddItem(92, 2);
        session.Progress.AddItem(154, 1);
        session.Progress.AddItem(1, 1);
        session.Progress.Gil = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 11615);
        session.ChangeField(2803);
        session.State.Shop = new ShopMenu { Shop = 30 };
        Ff9AutoPlayController driver = new(session);
        bool resumed = false;
        for (int tick = 0; tick < 600 && session.State.Shop != null; tick++)
        {
            session.Tick(driver.NextInput());
            if (!resumed && session.Progress.ItemCount(1) == 0)
            {
                session = Ff9Session.Restore(resources, session.Capture(), false);
                driver = new Ff9AutoPlayController(session);
                resumed = true;
            }
        }
        Require(resumed && session.State.Shop == null && session.Progress.ItemCount(240) == 72, "reopen buying after selling the spare weapon for the last revival");
        Require(session.Progress.ItemCount(92) == 2 && session.Progress.ItemCount(154) == 1, "preserve the spare gear needed by the party switch");
        Require(session.Progress.Gil == resources.Party.Items[1].Price / 2 - resources.Party.Items[240].Price, "the restored transaction does not sell an item twice");
    }

    internal static void TestSealSupplies(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, false);
        PartyState party = session.Progress.Party;
        party.Join(resources.Party, 6, false, 6, 2, 6);
        party.Join(resources.Party, 7, false, 7, 0, 7);
        party.Slots = [0, -1, -1, -1];
        party.SetReserve(0xff);
        session.Progress.Inventory.Clear();
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 9520);
        session.ChangeField(2209);
        session.State.Selection = PartySelection.Open(party, 4, 1);
        Ff9AutoPlayController driver = new(session);
        for (int tick = 0; tick < 100 && session.State.Selection != null; tick++)
        {
            session.Tick(driver.NextInput());
        }
        Require(session.State.Selection == null && party.Slots.SequenceEqual([0, 7, 3, 6]), "take a projectile user into the magic seal with no Phoenix Downs");
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 9605);
        // Use the ordinary magic menu before committing supplies to the sealed arena.
        PartyMember caster = party.Members[6];
        caster.Abilities = [1, 5];
        caster.Hp = caster.MaxHp;
        caster.Mp = caster.MaxMp = 100;
        PartyMember fallen = party.Members[3];
        fallen.Hp = 0;
        session.State.Menu = new PartyMenu();
        for (int tick = 0; tick < 200 && session.State.Menu != null && fallen.Hp == 0; tick++)
        {
            session.Tick(driver.NextInput());
        }
        Require(fallen.Hp > 0 && caster.Mp < 100 && session.Progress.ItemCount(240) == 0, "use Life on the field before reaching the equipment counter");
        session.Progress.Gil = 17200;
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 9700);
        session.ChangeField(2250);
        session.State.Shop = new ShopMenu { Shop = 14 };
        for (int tick = 0; tick < 600 && session.State.Shop != null; tick++)
        {
            session.Tick(driver.NextInput());
        }
        Require(session.State.Shop == null && session.Progress.ItemCount(240) >= 10 && session.Progress.ItemCount(237) > 0, "reserve gil for revival before buying Hi-Potions");
        Require(session.Progress.ItemCount(85) == 15 && session.Progress.ItemCount(125) == 3 && session.Progress.ItemCount(141) == 1, "the equipment shop supplies throwing weapons and confusion protection");

        session.Progress.AddItem(253, 2);
        party.Slots = [7, -1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(0), session.Progress, resources.Party, session.Machine.Globals, seed: 1, retainEffectGraphics: false);
        Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Throw, Ability: 85, TargetMask: 16 }, "do not waste a Tent on attacks unaffected by Blind and Silence");
    }

    internal static void TestOeilvertRoute(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources, false);
        PartyState party = session.Progress.Party;
        party.Join(resources.Party, 6, false, 6, 2, 6);
        party.Slots = [0, -1, -1, -1];
        party.SetReserve(0xff);
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 9520);
        session.ChangeField(2209);
        session.State.Selection = PartySelection.Open(party, 4, 1);
        Ff9AutoPlayController driver = new(session);
        for (int tick = 0; tick < 100 && session.State.Selection != null; tick++)
        {
            session.Tick(driver.NextInput());
        }
        Require(session.State.Selection == null && party.Slots.SequenceEqual([0, 1, 3, 6]), "the party selected for the sealed ruins includes a second physical attacker");

        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 9740);
        session.ChangeField(2258);
        bool pending = false;
        for (int tick = 0; tick < 3500 && session.State.Map == 2258; tick++)
        {
            if (session.State.UserControl && session.Machine.Find(2) is { Tag: 0 } && session.State.Actors[2].Region.Length == 0)
            {
                pending = true;
            }
            session.Tick(driver.NextInput());
        }
        Require(pending && session.State.Map == 2253, "the route waits for the exit polygon when movement resumes before initialization");
    }

    internal static void TestUndeadTarget(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 116 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        progress.Party.Members[0].Status |= (int)BattleCondition.Zombie;
        progress.Party.Members[0].Hp = 1;
        progress.Inventory.Clear();
        progress.AddItem(236, 1);
        progress.AddItem(240, 2);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(116), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Item, Ability: 240, TargetMask: 16 }, "Phoenix Down targets the undead monster, even with a wounded zombie on the party side");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        for (int tick = 0; tick < 240 && resumed.ItemCount(240) == 2; tick++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick();
        }
        Require(resumed.ItemCount(240) == 1 && copy.Units[^1].Hp is >= 0 and <= 9 && copy.Units[0].Hp == 1, "the menu item consumes one Phoenix Down and applies its undead rule");
        if (copy.Units[^1].Alive)
        {
            Ff9Battle.Command order = PlanTurn(copy, 1);
            Require(order.TargetMask == 16 && order.Kind != BattleActionKind.Item, "finish the weakened target without healing a zombie or wasting a second feather");
        }
    }

    internal static void TestPendingEat(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 70 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Join(resources.Party, 5, false, 5, 0, 5);
        progress.Party.Slots = [0, 5, -1, -1];
        PartyMember striker = progress.Party.Members[0];
        striker.Equipment[0] = 3;
        striker.Strength = 16;
        striker.Row = 1;
        progress.Inventory.Clear();
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(70), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        BattleUnit enemy = battle.Units[^1];
        enemy.Hp = enemy.MaxHp / 4 + 80;
        Require(PlanTurn(battle, 0) is { Kind: BattleActionKind.Attack }, "the opening strike is still pending");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
        Ff9Battle.Command order = PlanTurn(copy, 1);
        Require(copy.Units[^1].Hp <= enemy.MaxHp / 4 && copy.Units[^1].Hp > 0, "Eat waits for the hit to land");
        Require(order is { Kind: BattleActionKind.Spell, Ability: 183, TargetMask: 16 }, "the first valid turn selects Eat instead of another attack");
    }

    private static Ff9Battle.Command PlanTurn(Ff9Battle battle, int slot)
    {
        BattleUnit actor = battle.Units[slot];
        actor.Atb = actor.MaxAtb;
        for (int tick = 0; tick < 900 && !actor.Queued; tick++)
        {
            battle.Units[^1].Atb = 0;
            battle.Tick(battle.AutoPlayInput());
        }
        Ff9Battle.Command[] orders = battle.Capture(false).Queue.Where(command => command.Slot == slot).ToArray();
        Require(orders.Length == 1, $"actor {slot} should have one pending input order in formation {battle.Resources.Id}");
        return orders[0];
    }

    internal static void TestConsecutiveRevival(Ff9Resources resources)
    {
        GameProgress progress = PhysicalTeam(resources, 890);
        progress.Party.Members[0].Hp = 0;
        progress.Inventory.Clear();
        progress.AddItem(240, 1);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(890), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        battle.Units[1].Atb = battle.Units[1].MaxAtb;
        for (int tick = 0; tick < 100 && !battle.Units[1].Queued; tick++)
        {
            battle.Units[^1].Atb = 0;
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.Capture(false).Queue is [{ Kind: BattleActionKind.Item, Ability: 240, TargetMask: 1 }], "a previous knockout remains eligible in a long follow-up encounter");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        for (int tick = 0; tick < 240 && !copy.Units[0].Alive; tick++)
        {
            copy.Units[^1].Atb = 0;
            copy.Tick();
        }
        Require(copy.Units[0].Alive && resumed.ItemCount(240) == 0 && copy.Actions.Count(action => action.Kind == BattleActionKind.Item) == 1, "the submitted revival survives loading and spends one Phoenix Down");
    }

    internal static void TestReturningParty(Ff9Resources resources, int id)
    {
        GameProgress progress = PhysicalTeam(resources, id);
        int[] slots = id switch
        {
            155 => [7, 4, 0, -1],
            160 => [0, 3, 5, -1],
            163 => [2, 0, -1, -1],
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        foreach (int slot in slots.Where(slot => slot >= 4))
        {
            progress.Party.Join(resources.Party, slot, false, slot, 0, slot);
        }
        progress.Party.Slots = slots;
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 7000;
            member.Mp = member.MaxMp = 0;
            member.Strength = 50;
            member.Defense = 30;
            member.MagicDefense = 50;
            member.Level = 40;
        }

        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        int fullMask = battle.ActiveMask;
        int initial = id switch
        {
            155 => 20,
            160 => 22,
            _ => 18
        };
        for (int i = 0; i < 32; i++)
        {
            Require(battle.AdvanceOpening(32, null), "the opening remains active throughout the wipe");
            if (i >= 2)
            {
                Require(battle.ActiveMask == initial && battle.Frame == 3 && battle.Actions.Count == 0, $"formation {id} hides the absent members before the camera releases");
            }
        }
        progress.Ticks = battle.Frame;
        Require(!battle.Entering && battle.ActiveMask == initial, $"formation {id} starts without the reinforcements");
        BattleUnit waiting = battle.Units.First(unit => unit.IsPlayer && !unit.Active);
        int animation = waiting.AnimationFrame;
        int texture = waiting.TextureFrame;
        int gauge = waiting.Atb;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out byte[] variables);
        List<int> masks = [initial];
        while (!battle.Finished && battle.Frame < 5000)
        {
            FieldInput input = battle.AutoPlayInput();
            battle.Tick(input);
            copy.Tick(input);
            progress.Ticks++;
            resumed.Ticks++;
            Require(battle.ActiveMask == copy.ActiveMask && battle.ReadySlot == copy.ReadySlot, $"formation {id} reactivates the saved party in the same order");
            if (!waiting.Active)
            {
                Require(waiting.AnimationFrame == animation && waiting.TextureFrame == texture && waiting.Atb == gauge && !waiting.Queued, $"formation {id} preserves the absent character’s clocks");
            }
            if (masks[^1] != battle.ActiveMask)
            {
                masks.Add(battle.ActiveMask);
            }
        }
        Require(masks.SequenceEqual(id == 155 ? [initial, 22, fullMask] : [initial, fullMask]), $"formation {id} adds the expected allies");
        Require(waiting.AnimationFrame > animation && waiting.TextureFrame > texture, $"formation {id} resumes the returning actor’s animation");
        Require(battle.Finished && copy.Finished && battle.Result == 1 && copy.Result == 1, $"formation {id} completes its scripted changes");
        Require(battle.Actions.SequenceEqual(copy.Actions) && progress.Random.State == resumed.Random.State && globals.SequenceEqual(variables), $"formation {id} preserves attacks and event state");
    }

    internal static void TestDelayedOrders(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 1, 2);
        progress.LastBattle = 858;
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(858), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        while (initial.Frame < 6)
        {
            initial.Tick();
        }

        // Two orders have already been submitted when the actors are disabled.
        foreach (BattleUnit actor in initial.Units.Where(unit => unit.IsPlayer))
        {
            actor.Queued = true;
            actor.Atb = actor.MaxAtb;
        }
        initial.Units[0].Status |= (uint)BattleCondition.Stop;
        initial.Units[1].Status |= (uint)BattleCondition.Freeze;
        initial.Units[1].StatusTime[25] = 10000;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Queue = [new(BattleActionKind.Defend, 0, 1, 0), new(BattleActionKind.Defend, 1, 2, 0), new(BattleActionKind.Defend, 2, 4, 0)]
        };
        progress.Ticks = saved.Frame;
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        battle.Tick();
        Require(battle.Actions is [{ Slot: 2, Kind: BattleActionKind.Defend }], "the first mobile actor acts without waiting behind Stop and Freeze");
        Require(battle.Capture(false).Queue is [{ Slot: 0 }, { Slot: 1 }], "deferred orders keep their priority");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
        while (copy.CurrentTiming is { Kind: BattleActionKind.Defend })
        {
            copy.Tick();
        }
        Require(copy.Units.Take(2).All(unit => unit.Queued && unit.Atb == unit.MaxAtb), "an entirely blocked queue spends no gauges after restore");
        copy.Units[1].Status &= ~(uint)BattleCondition.Freeze;
        copy.Tick();
        Require(copy.Actions is [{ Slot: 2 }, { Slot: 1 }], "a thawed actor can resume ahead of a stopped one");
        copy.Units[0].Status &= ~(uint)BattleCondition.Stop;
        int end = copy.CurrentTiming!.End;
        while (copy.Frame <= end)
        {
            copy.Tick();
        }
        Require(copy.Actions is [{ Slot: 2 }, { Slot: 1 }, { Slot: 0 }] && copy.Capture(false).Queue.Length == 0, "the last unblocked actor spends the original order once");
    }

    internal static void TestStatusRecovery(Ff9Resources resources, bool spell, BattleCondition status)
    {
        GameProgress progress = new() { LastBattle = 858 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Join(resources.Party, 6, false, 6, 2, 6);
        progress.Party.Slots = [6, 0, -1, -1];
        PartyMember caster = progress.Party.Members[6];
        caster.Mp = caster.MaxMp = 100;
        caster.Abilities = spell ? [21] : [];
        progress.Party.Members[0].Status = (int)status;
        progress.Inventory.Clear();
        progress.AddItem(247, 2);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(858), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        if (status == BattleCondition.Mini)
        {
            Require(battle.Units[1] is { Scale: 2048, ShadowScale: 2048 }, "Mini halves the actor and shadow at battle entry");
        }
        IBattleEventHost host = battle;
        host.WriteMember(0, 40, ushort.MaxValue);
        while (battle.Frame < 240 && battle.Actions.Count == 0)
        {
            foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
            {
                host.WriteMember(enemy.Slot, 40, 0);
            }
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.Actions is [{ Slot: 0, TargetMask: 2, Miss: false }] && battle.Actions[0].Ability == (spell ? 21 : 247), $"Dispel or a Remedy removes {status} from the incapacitated actor");
        Require(progress.ItemCount(247) == (spell ? 2 : 1) && battle.Units[0].Mp == (spell ? 84 : 100), "only one remedy is spent and a learned spell takes priority");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
        int gauge = copy.Units[1].Atb;
        copy.Tick();
        BattleUnit patient = copy.Units[1];
        Require(patient is { Scale: 4096, ShadowScale: 4096 }, "the restored patient has full size after treatment");
        Require(!patient.Has(status) && patient.CanAct && (patient.Atb > gauge || gauge == patient.MaxAtb && (copy.ReadySlot == patient.Slot || patient.Queued)), "the restored patient charges or takes an already accumulated turn");
    }

    internal static void TestCounterReserve(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 1, 2, 3);
        progress.LastBattle = 300;
        progress.Inventory.Clear();
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(300), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        ((IBattleEventHost)battle).WriteMember(0, 40, ushort.MaxValue);
        while (battle.ReadySlot == null && battle.Frame < 100)
        {
            battle.Tick();
        }
        progress.Ticks = battle.Frame;
        Ff9Battle.Command[] strikes =
        [
            new(BattleActionKind.Attack, 2, 16, 176),
            new(BattleActionKind.Attack, 3, 16, 176)
        ];
        Ff9Battle.Snapshot state = battle.Capture(false) with
        {
            Actions =
            [
                new BattleAction(0, BattleActionKind.EnemyCommand, 4, 15, 0, 93, 1200, false, false),
                new BattleAction(1, BattleActionKind.Counter, 4, 1, 3, 8, 200, false, false)
            ],
            Queue = strikes
        };
        Ff9Battle waiting = Ff9Battle.Restore(resources, progress, globals, state, retainEffectGraphics: false);
        Require(waiting.AutoPlayInput() == default, "keep a healing reserve after a party-wide HP reduction and a counter");
        Ff9Battle ready = Ff9Battle.Restore(resources, progress, globals, state with { Queue = strikes[..1] }, retainEffectGraphics: false);
        Require(ready.AutoPlayInput().Buttons == Ff9Session.ConfirmButton, "resume attacks as the queue empties");

        Ff9Battle handoff = Ff9Battle.Restore(resources, progress, globals, state with { Queue = [] }, retainEffectGraphics: false);
        foreach (BattleUnit unit in handoff.Units.Where(unit => unit.IsPlayer))
        {
            unit.Status |= (uint)BattleCondition.Trouble;
            unit.Atb = unit.MaxAtb;
            unit.Mp = 0;
        }
        handoff.Units[^1].Atb = 0;
        handoff.Tick();
        Require(handoff.ReadySlot == 0 && handoff.AutoPlayInput().Buttons == Ff9Session.ConfirmButton, "when everyone has Trouble the party can still attack");

        handoff.Units[3].Status &= ~(uint)BattleCondition.Trouble;
        progress.Ticks = handoff.Frame;
        Ff9Battle.Snapshot charged = handoff.Capture(false);
        Ff9Battle overheated = Ff9Battle.Restore(resources, progress, globals, charged, retainEffectGraphics: false);
        overheated.Units[3].Status |= (uint)BattleCondition.Heat;
        overheated.Units[3].StatusTime[24] = 1000;
        overheated.Tick(overheated.AutoPlayInput());
        Require(overheated.Units[0].Queued, "the only actor without Trouble has Heat, so passing the turn would cycle back to the same attacker");

        BattleAction magic = charged.Actions[1] with { Ability = 1, Program = 9 };
        Ff9Battle safe = Ff9Battle.Restore(resources, progress, globals, charged with { Actions = [charged.Actions[0], magic] }, retainEffectGraphics: false);
        Require(safe.AutoPlayInput().Buttons == Ff9Session.ConfirmButton, "a damaging magic counter does not spread through Trouble");

        for (int tick = 0; tick < 16 && !handoff.Units.Any(unit => unit.IsPlayer && unit.Queued); tick++)
        {
            handoff.Tick(handoff.AutoPlayInput());
        }
        Require(handoff.Units[3].Queued && handoff.ReadySlot == 0, "the menu reaches the unaffected attacker without cycling through the same troubled allies");
        BattleCommandTiming strike = BattleTestInput.WaitForCommand(handoff, "the unaffected attacker did not dispatch an order");
        Require(strike is { Kind: BattleActionKind.Attack, Slot: 3, TargetMask: 16 }, "the unaffected ally attacks the countering enemy");
        Require(handoff.AutoPlayInput() == default && handoff.Units.Take(3).All(unit => !unit.Queued && unit.Atb == unit.MaxAtb), "the troubled actors remain ready for support while the attack is in progress");
    }

    internal static void TestOpeningDefense(Ff9Resources resources)
    {
        GameProgress progress = PhysicalTeam(resources, 930);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(930), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        while (battle.Frame < 400 && !battle.ReadySlot.HasValue)
        {
            battle.Tick();
            progress.Ticks++;
        }
        Require(battle.ReadySlot.HasValue && battle.Units[4] is { Defense: 255, MagicDefense: 255 }, "the closed book starts at maximum defenses");
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        while (!battle.Finished && battle.Frame < 6000)
        {
            FieldInput input = battle.AutoPlayInput();
            Require(input == copy.AutoPlayInput(), "same decision on the restored page");
            battle.Tick(input);
            copy.Tick(input);
            progress.Ticks++;
            resumed.Ticks++;
        }

        Require(battle.Finished && battle.Result == 1 && battle.Actions[0] is { Kind: BattleActionKind.Attack, Damage: > 0 and < 255 }, "the party attacks the closed book and completes the fight");
        Require(battle.Actions.Any(action => action is { Kind: BattleActionKind.Counter, Program: 64 }) &&
            battle.Actions.Any(action => action is { Kind: BattleActionKind.Attack, Damage: > 1000 }), "the page counter exposes a vulnerable target");
        Require(copy.Result == 1 && battle.Actions.SequenceEqual(copy.Actions) && progress.Random.State == resumed.Random.State, "page transitions preserve timing and damage through restoration");
    }

    internal static void TestMultipleParts(Ff9Resources resources, int id)
    {
        GameProgress progress = PhysicalTeam(resources, id);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        BattleUnit[] parts = battle.Units.Where(unit => !unit.IsPlayer).ToArray();
        Require(parts.Length > 1 && parts.All(unit => unit.MasterSlot == 4) && parts.Select(unit => unit.TargetBone).Distinct().Count() == parts.Length, $"formation {id} has one master and distinct targets");

        GameProgress? resumed = null;
        byte[]? variables = null;
        Ff9Battle? copy = null;
        while (!battle.Finished && battle.Frame < 5000)
        {
            FieldInput input = default;
            if (battle.ReadySlot.HasValue && parts.LastOrDefault(unit => unit.Targetable && unit.Alive) is { } target)
            {
                input = target.Slot == battle.SelectedTarget ? new FieldInput(Ff9Session.ConfirmButton) : new FieldInput(0, battle.Frame & 1);
            }
            battle.Tick(input);
            progress.Ticks++;
            if (copy != null)
            {
                copy.Tick(input);
                resumed!.Ticks++;
                Require(battle.Finished == copy.Finished && battle.SelectedTarget == copy.SelectedTarget && globals.SequenceEqual(variables!), $"formation {id} restored the target cursor and event state");
            }
            else if (battle.Actions.LastOrDefault() is { Kind: BattleActionKind.Attack, TargetMask: > 16 })
            {
                Require(parts[0].Hp == parts[0].MaxHp && parts[^1].LastImpact != null, $"formation {id} applies contact to the selected part");
                copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out resumed, out variables);
            }
        }

        Require(copy != null && battle.Finished && battle.Result == 1 && copy.Result == 1, $"formation {id} finishes through its own script");
        Require(copy!.Actions.SequenceEqual(battle.Actions) && BattleSnapshotTests.Encode(progress).SequenceEqual(BattleSnapshotTests.Encode(resumed!)), $"formation {id} retained command order and payout");
        if (parts.Length > 2)
        {
            Require(battle.Actions.Any(action => action is { Kind: BattleActionKind.Counter, Slot: 4, Program: 64 }), $"formation {id} reacts through its master");
            Require(parts.Skip(1).All(unit => !unit.Targetable) && parts[0].HiddenMeshes != 0 && copy.Units[4].HiddenMeshes == parts[0].HiddenMeshes, $"formation {id} removes defeated parts from the shared model");
        }
    }

    internal static void TestElementReaction(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 3);
        PartyMember knight = progress.Party.Members[3];
        knight.Equipment[0] = 23;
        knight.Hp = knight.MaxHp = 9000;
        Ff9Battle battle = new(resources.LoadBattle(116), progress, resources.Party, new byte[2048], seed: 1);
        IBattleEventHost script = battle;
        IEventHost host = battle;
        Require(host.ReadSystem(38) == -1 && host.ReadSystem(39) == -1, "no current weapon or spell before the first command");
        script.WriteMember(0, 40, battle.Units[0].MaxAtb);
        for (int tick = 0; tick < 300 && !battle.Finished && battle.Actions.Count < 2; tick++)
        {
            battle.Tick(battle.Actions.Count == 0 ? battle.AutoPlayInput() : default);
            if (battle.Actions.Count == 1 && battle.Actions[0].Frame == tick)
            {
                Require(host.ReadSystem(38) == 1 && host.ReadSystem(39) == 0, "the attacking weapon is the only source of fire");
                Require(!string.IsNullOrEmpty(battle.BattleMessage) && !battle.BattleTitle, "the fire reaction uses a full-width message");
            }
        }
        Require(battle.Actions is [{ Kind: BattleActionKind.Attack }, { Kind: BattleActionKind.Counter, Slot: 4, Ability: 2, TargetMask: 1 }], "the enemy script countered the fire weapon");
        Require(host.ReadSystem(38) == -1 && host.ReadSystem(39) == 1, "the enemy responds with fire and has no weapon");
    }

    private static void CheckEnemyTurn(Ff9Resources resources, BattleResources encounter, int pattern, int lower, int upper)
    {
        GameProgress progress = Party(resources, 0, 1, 2, 3);
        progress.Random.State = (ulong)Enumerable.Range(0, 4096).First(seed =>
        {
            GameplayRandom random = new() { State = (ulong)seed };
            int roll = random.Range(100);
            return lower <= roll && roll < upper;
        });

        GameProgress restored = JsonSerializer.Deserialize<GameProgress>(JsonSerializer.Serialize(progress))!;
        restored.Party.ValidateAndRestore(resources.Party);
        BattleAction first = FirstCommand(progress);
        BattleAction repeated = FirstCommand(restored);
        Require(first == repeated && progress.Random.State == restored.Random.State, $"formation {encounter.Id}/{pattern} produces the same first enemy command after restoration");

        BattleAction FirstCommand(GameProgress input)
        {
            Ff9Battle battle = new(encounter, input, resources.Party, new byte[2048]);
            Require(battle.PatternIndex == pattern, $"formation {encounter.Id}/{pattern} initialized");
            for (int frame = 0; frame < 1000 && !battle.Finished; frame++)
            {
                battle.Tick();
                if (battle.Actions.LastOrDefault() is { Kind: BattleActionKind.EnemyCommand } command)
                {
                    Require(command.Slot >= 4 && command.TargetMask != 0, "AI selected a target and issued a command");
                    return command;
                }
            }

            throw new InvalidOperationException($"Formation {encounter.Id}/{pattern} never issued an enemy command.");
        }
    }

    private static void TestTranceProgress(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0);
        PartyMember leader = progress.Party.Members[0];
        leader.Trance = 254;
        leader.MaxHp = 400;
        leader.Hp = leader.MaxHp;
        byte[] globals = new byte[2048];
        globals[16] = 1;
        Ff9Battle battle = new(resources.LoadBattle(21), progress, resources.Party, globals, seed: 1);
        BattleUnit player = battle.Units[0];
        Require(player.GaugeEnabled && player.Trance == 254, "field trance state initializes the gauge");
        int previous = 0;
        int transitions = 0;
        int spells = 0;
        for (int tick = 0; tick < 1400 && transitions < 2; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
            if (previous == battle.Actions.Count)
            {
                continue;
            }

            BattleAction action = battle.Actions[previous++];
            if (action.Kind == BattleActionKind.Trance)
            {
                transitions++;
                Require(player.Trance == (transitions == 1 ? 255 : 0), "the status changes before its visual transition");
            }
            if (action.Kind == BattleActionKind.Spell)
            {
                Require(transitions == 1 && action.Program == 19 && action.Damage > 0, "incoming hit unlocks the trance command before Attack is committed");
                spells++;
            }
        }
        Require(transitions == 2 && spells == 2 && player.Trance == 0, "the spent trance gauge returns to normal after recovery");
    }

    private static void TestSoloProgress(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0);
        for (int i = 0; i < 9; i++)
        {
            Ff9Battle encounter = Fight(resources, 67, progress);
            Require(encounter.Result == 1, "solo forest experience");
        }

        PartyMember leader = progress.Party.Members[0];
        Require(leader.Level == 5 && leader.Experience == 207, "experience and level carried through ordinary victories");
        Ff9Battle boss = Fight(resources, 21, progress);
        Require(boss.Result == 1 && boss.Rewards is { Paid: true, AbilityPoints: 5, Gil: 339 }, "ice cavern boss rewards");
        Require(leader.Hp > 0 && boss.Actions.Any(action => action.Kind == BattleActionKind.Item), "solo survival consumes healing items");
        Require(boss.Units.Where(unit => !unit.IsPlayer).All(unit => unit.Hp == 0), "both opponents defeated");
    }

    private static GameProgress Party(Ff9Resources resources, params int[] slots)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        Array.Fill(progress.Party.Slots, -1);
        slots.CopyTo(progress.Party.Slots, 0);
        return progress;
    }

    private static Ff9Battle Fight(Ff9Resources resources, int id, GameProgress progress, int? seed = null)
    {
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, new byte[2048], seed);
        for (int i = 0; i < 6000 && !battle.Finished; i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }

        Require(battle.Finished, $"encounter {id} returned a result");
        return battle;
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Battle progression test failed: {name}.");
        }
    }
}
