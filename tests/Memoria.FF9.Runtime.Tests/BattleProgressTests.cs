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
        machine.Restore(snapshot);
        machine.Tick();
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
        public int ReadSystem(int index) => throw new InvalidOperationException();
        public int ReadObject(int id, int property) => throw new InvalidOperationException();
    }

    internal static void TestInstalled(Ff9Resources resources)
    {
        TestRewards(resources);
        TestStoryBattles(resources);
        TestAreaFormations(resources);
        TestSoloProgress(resources);
        TestTranceProgress(resources);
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
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 300;
        }
        progress.AddItem(236, 14);

        Ff9Battle battle = new(resources.LoadBattle(encounter), progress, resources.Party, new byte[2048], 1);
        int[] mp = battle.Units.Select(unit => unit.Mp).ToArray();
        int[] hp = new int[4];
        int seen = 0;
        int previous = 0;
        for (int tick = 0; tick < 3000 && !battle.Finished; tick++)
        {
            FieldInput input = battle.AutoPlayInput();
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

            Ff9Battle battle = Fight(resources, id, Party(resources, 0, 1, 2, 3), 1);
            Require(battle.Result == 1 && battle.Rewards.Paid && battle.Actions.Any(action => action.Kind == BattleActionKind.Attack), $"formation {id} completed with commands");
        }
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
