using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleSkillTests
{
    internal static void Selected(Ff9Resources resources)
    {
        foreach (int ability in new[] { 5, 6, 15, 22, 23, 78, 80, 82, 85, 87, 88, 93, 94, 95, 99, 101, 103, 106, 117, 119, 120, 122, 123, 124, 126, 129, 130, 134, 137, 138, 141, 142, 143, 144, 145, 146, 147, 148, 151, 183, 184, 188 })
        {
            int effect = resources.Party.Abilities[ability].VisualId;
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                Check(resources, ability);
            }
        }
        foreach (bool miss in new[] { false, true })
        {
            int effect = miss ? resources.Party.Abilities[46].SecondaryVisualId : resources.Party.Abilities[46].VisualId;
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                CheckMeteor(resources, miss);
            }
        }
        if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{resources.Party.Abilities[73].VisualId}") == "1")
        {
            CheckLastPhoenix(resources);
        }
        foreach (int command in new[] { 16, 20 })
        {
            foreach (int learned in resources.Party.Commands[command].Abilities)
            {
                int count = learned switch
                {
                    66 => 2,
                    68 => 4,
                    _ => 1
                };
                for (int id = learned; id < learned + count; id++)
                {
                    var ability = resources.Party.Abilities[id];
                    if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{ability.VisualId}") == "1")
                    {
                        Check(resources, id);
                    }
                    if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{ability.SecondaryVisualId}") == "1")
                    {
                        Check(resources, id, true);
                    }
                }
            }
        }
    }

    internal static void CheckEatPlanning(Ff9Resources resources)
    {
        foreach (bool trance in new[] { false, true })
        {
            int ability = trance ? 184 : 183;
            foreach (int margin in new[] { 1, 0, -1 })
            {
                GameProgress progress = SetupParty(resources, ability, false);
                progress.LastBattle = 2;
                progress.Party.Slots = [5, -1, -1, -1];
                byte[] globals = new byte[2048];
                Ff9Battle battle = new(resources.LoadBattle(2), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
                BattleUnit actor = battle.Units[0];
                BattleUnit target = battle.Units[1];
                if (trance)
                {
                    actor.Status |= (uint)BattleCondition.Trance;
                    actor.Trance = 255;
                }
                actor.Atb = actor.MaxAtb;
                target.Atb = 0;
                target.Hp = target.MaxHp / resources.Party.Abilities[ability].Power + margin;
                if (margin < 0)
                {
                    target.Status |= (uint)BattleCondition.EasyKill;
                }
                for (int tick = 0; tick < 50 && !actor.Queued; tick++)
                {
                    battle.Tick(battle.AutoPlayInput());
                }
                Ff9Battle.Command order = battle.Capture(false).Queue.Single();
                Require(order.TargetMask == target.Mask && actor.CommandIdle, "the current opponent is selected through the input menu");
                if (margin == 0)
                {
                    Require(order.Kind == BattleActionKind.Spell && order.Ability == ability, "the matching Eat or Cook command is available at its inclusive HP limit");
                    progress.Ticks = battle.Frame;
                    Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
                    Require(copy.Capture(false).Queue.Single() == order && !copy.Units[0].Member!.Abilities.Contains(target.Monster!.BlueMagicId), "the menu reservation does not award Blue Magic early");
                }
                else
                {
                    Require(order.Ability is not (183 or 184), "excess HP and instant death protection independently preclude eating");
                }
            }
        }
    }

    internal static void CheckMeteor(Ff9Resources resources, bool miss)
    {
        GameProgress progress = new() { LastBattle = 915 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [1, -1, -1, -1];
        PartyMember caster = progress.Party.Members[1];
        caster.Level = 50;
        caster.Spirit = 25;
        caster.Mp = caster.MaxMp = 400;
        caster.Abilities = [46];

        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(915), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        ((IBattleEventHost)battle).WriteMember(0, 40, ushort.MaxValue);
        while (battle.ReadySlot == null && battle.Frame < 100)
        {
            battle.Tick();
        }
        Press(Ff9Session.MenuButton);
        for (int i = 0; i < battle.Choices.Count && battle.SelectedAbility != 46; i++)
        {
            Press(0x40);
        }
        Require(battle.SelectedAbility == 46, "Meteor is in the Black Magic menu");
        Press(Ff9Session.ConfirmButton);
        // Rolls 50 and 51 straddle level / 2 + spirit.
        progress.Random.State = miss ? 12u : 75u;
        Press(Ff9Session.ConfirmButton);
        BattleCommandTiming timing = BattleTestInput.WaitForCommand(battle, "Meteor did not start.");
        int effect = miss ? 143 : 134;
        Require(battle.Performance!.Effects.Single().EffectId == effect && timing.TargetMask == 48, "the cast selects its visual before contact");
        while (battle.Frame < timing.Impact)
        {
            battle.Tick();
        }
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress other, out _);
        Require(copy.Performance!.Effects.Single().EffectId == effect, "the restored cast keeps its originally chosen visual");
        GameplayRandom rolls = new() { State = progress.Random.State };
        // Each successful hit rolls the multiplier and then the secondary status, even at zero chance.
        int first = miss ? 0 : Hit();
        int second = miss ? 0 : Hit();
        battle.Tick();
        copy.Tick();

        BattleAction action = battle.Actions.Single();
        Require(action.Miss == miss && action.Damage == (miss ? 0 : 5456) && battle.Units[0].Mp == 358, "one hit decision and one MP cost for both monsters");
        Require(battle.Figures.Select(figure => figure.Amount).SequenceEqual([first, second]) && progress.Random.State == rolls.State, "each Meteor hit consumes its own multiplier and status rolls");
        Require(battle.Figures.Count == 2 && battle.Figures.All(figure => figure.Kind == (miss ? BattleFigureKind.Miss : BattleFigureKind.Hp)), "the two recipients agree with the selected animation");
        Require(copy.Actions.Single() == action && copy.Figures.SequenceEqual(battle.Figures) && progress.Random.State == other.Random.State, "loading does not reroll Meteor");

        int Hit()
        {
            int multiplier = Math.Max(1, rolls.Word() % (caster.Level + caster.Magic));
            rolls.Word();
            return Math.Min(9999, multiplier * resources.Party.Abilities[46].Power);
        }

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    internal static void Check(Ff9Resources resources, int ability, bool shortSummon = false)
    {
        GameProgress progress = SetupParty(resources, ability, shortSummon);
        Ff9Battle battle = Cast(resources, progress, ability);
        BattleCommandTiming timing = battle.CurrentTiming ?? throw new InvalidOperationException("The selected skill did not start.");
        BattleAction action = battle.Actions.Single();
        PartyMember caster = progress.Party.Members[progress.Party.Slots[0]];
        IBattleEventHost script = battle;
        BattleUnit actor = battle.Units[0];
        BattleUnit partner = battle.Units[1];
        BattleUnit first = battle.Units[2];
        BattleUnit second = battle.Units[3];
        if (ability == 101)
        {
            int before = progress.Gil;
            while (battle.Frame < timing.End && !battle.Finished)
            {
                battle.Tick();
            }
            Require(battle.Result == 0 && progress.Gil == before, "Flee waits for the command to finish");
            VerifyEscape(battle, progress, before - 17);
            Require(battle.BattleMessage?.Contains("17") == true, "Flee formats the dropped gil in the localized message");
            return;
        }
        if (ability == 148)
        {
            int gauge = partner.Atb;
            while (battle.Actions.Count < 2 && battle.Frame < timing.End + 200 && !battle.Finished)
            {
                battle.Tick();
            }
            Require(battle.Actions is [_, { Kind: BattleActionKind.Attack, Slot: 1, Ability: 176, Damage: > 0 }] && partner.Atb > gauge, "Charge directs the ally in critical health to attack without taking the next ordinary turn");
            return;
        }
        if (ability is >= 49 and <= 74)
        {
            var attack = resources.Party.Abilities[ability];
            Require(actor.Mp == 100 - attack.MpCost && progress.SeenSummons.Contains(ability), "the summon spends MP once and registers the chosen variant");
            if (ability is >= 68 and <= 71)
            {
                uint status = resources.Party.AddedStatuses[attack.AddedStatus] | (shortSummon ? 0u : 1u << 23);
                Require(action.TargetMask == 3 && actor.Status == status && partner.Status == status, "full Carbuncle adds Protect to the selected jewel effect");
                return;
            }
            if (ability == 49 && shortSummon)
            {
                int trance = actor.Trance;
                while (battle.Frame < timing.End + 700 && battle.Actions.Count < 2 && !battle.Finished)
                {
                    foreach (BattleUnit unit in battle.Units.Skip(1))
                    {
                        script.WriteMember(unit.Slot, 40, 0);
                    }
                    battle.Tick();
                }
                Require(battle.Actions is [_, { Ability: 153, TargetMask: 48, Damage: > 0 }] && actor.Trance == trance - 70 && actor.Mp == 76 && battle.ReadySlot == 0, "the periodic Eidolon strikes again without consuming a second command, MP or gauge");
            }
        }
        bool correct = ability switch
        {
            5 => partner.Hp == 125 && partner.Alive && action.TargetMask == 2,
            6 => partner.Hp == 500 && partner.Alive && actor.Mp == 76,
            15 => (first.Status & (1u << 28)) != 0,
            22 => actor.Strength == caster.Strength + caster.Strength / 4,
            23 => progress.ItemCount(254) == 1,
            49 => action.Damage == (shortSummon ? 1074 : 1612) && timing.Impact - timing.Start == (shortSummon ? 169 : 339),
            55 => action.Damage == (shortSummon ? 1536 : 2304),
            58 => action.Damage > 0 && (!first.Alive || !second.Alive),
            72 => partner.Hp == 250 && first.Hp < 3000 && second.Hp < 3100 && action.TargetMask == 51,
            74 => action.Damage == (shortSummon ? 2634 : 3952),
            >= 49 and <= 74 => first.Hp < 3000 && second.Hp < 3100 && action.TargetMask == 48,
            78 => !first.Alive && second.Alive,
            80 => first.Defense == 2 && first.MagicDefense == 7,
            82 => !first.Alive && second.Alive && action.TargetMask == first.Mask,
            85 => first.Hp == 1,
            87 => action.Damage == 9999 && !first.Alive,
            88 => action.Damage == 1000 && first.Hp == 2000,
            93 => actor.Status == 0 && partner.Status == 0 && progress.ItemCount(247) == 0,
            94 => action.Damage == 420,
            95 => actor.Hp == 746 && partner.Hp == 500,
            99 => first.Mp == 154 && first.LastImpact?.MpDamage == 18,
            103 => first.Heading == 180 && second.Heading == 180,
            106 => actor is { Hp: 0, Mp: 0 } && partner.Hp == partner.MaxHp && partner.Mp == partner.MaxMp,
            117 => first is { Hp: 2758, Mp: 157, LastImpact.MpDamage: 15 },
            119 => first.Hp == 2800 && second.Hp == 2900,
            120 => actor.Mp == 66 && partner.Mp == 4 && partner.LastImpact?.MpDamage == -2,
            122 => actor.Mp == actor.MaxMp && partner.Mp == partner.MaxMp,
            123 => first.Hp == 2626 && second.Hp == 2692,
            124 => action.Damage == 121,
            126 => action.Damage == 874 && first.Hp == 2126 && progress.Gil == 8985,
            129 => first.Elements.Weak == 17 && !string.IsNullOrEmpty(battle.BattleMessage),
            134 => action.Damage == 874 && first.Hp == 2563 && second.Hp == 2663 && progress.Gil == 8985,
            137 => first.Elements.Weak == 17 && (second.Elements.Weak & 16) != 0,
            130 => partner.Hp == 200 && partner.Alive && action.TargetMask == 2,
            138 => partner.Hp == 200 && actor.Hp == 480 && action.TargetMask == 3,
            141 => actor is { Hp: 380, LastImpact.Damage: 100 } && action.Damage == 156,
            142 => action.Damage == actor.MaxHp - actor.Hp,
            143 => !first.Alive,
            144 => first.Strength == 6,
            145 => first.Defense == 5,
            146 => first.MagicDefense == 5,
            147 => first.Magic == 6,
            151 => first.Hp == 2636 && second.Hp == 2708,
            182 => actor.Row != caster.Row && timing.Impact - timing.Start == 29 && timing.End - timing.Start == 35,
            183 or 184 => !first.Alive && second.Alive && caster.Abilities.Contains(first.Monster!.BlueMagicId) && !string.IsNullOrEmpty(battle.BattleMessage),
            188 => actor.Magic == 31 && action.TargetMask == 1,
            _ => throw new ArgumentOutOfRangeException(nameof(ability))
        };
        Require(correct, $"unexpected result for skill {ability}");
        if (ability is 183 or 184)
        {
            int learned = first.Monster!.BlueMagicId;
            int index = Array.FindIndex(resources.Party.Learnable[caster.MenuType], entry => entry.Id == learned);
            Require(caster.AbilityPoints[index] == resources.Party.Learnable[caster.MenuType][index].MaxAp, "the blue skill persists at its installed mastery threshold");
            script.WriteMember(second.Slot, 36, 0);
            for (int tick = 0; tick < 300 && !battle.Finished; tick++)
            {
                battle.Tick();
            }
            Require(battle.Result == 1 && battle.Finished, "the party commits its permanent state after the victory");
            var restored = System.Text.Json.JsonSerializer.Deserialize<GameProgress>(System.Text.Json.JsonSerializer.Serialize(progress))!;
            restored.Party.ValidateAndRestore(resources.Party);
            Require(restored.Party.Members[caster.Slot].Abilities.Contains(learned), "learned blue magic survives rebuilding party data");
        }
    }

    internal static void CheckEmergencyRevival(Ff9Resources resources, bool trance)
    {
        GameProgress progress = SetupParty(resources, 6, false);
        progress.LastBattle = 915;
        progress.Inventory.Clear();
        PartyMember caster = progress.Party.Members[6];
        caster.Abilities = [1, 5];
        caster.Mp = 14;
        caster.Spirit = 35;
        if (trance)
        {
            caster.Status = (int)BattleCondition.Trance;
            caster.Trance = 255;
        }

        byte[] globals = new byte[2048];
        globals[16] = 1;
        Ff9Battle battle = new(resources.LoadBattle(915), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        while (battle.Frame < 6)
        {
            battle.Tick();
        }
        battle.Units[0].Atb = battle.Units[0].MaxAtb;
        bool restored = false;
        int expected = trance ? 2 : 1;
        while (battle.Frame < 300 && battle.Actions.Count < expected)
        {
            foreach (BattleUnit unit in battle.Units.Skip(1))
            {
                unit.Atb = 0;
            }
            if (battle.SecondCast && !restored)
            {
                progress.Ticks = battle.Frame;
                battle = BattleSnapshotTests.Resume(resources, battle, progress, globals, out progress, out globals);
                restored = true;
            }
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.Actions.Count == expected && battle.Actions[0] is { Ability: 5, TargetMask: 2, Damage: < 0 } && battle.Units[1].Alive, "Life rescues a fallen ally when no revival item remains");
        if (trance)
        {
            Require(restored && battle.Actions[1] is { Ability: 1, TargetMask: 1, Damage: < 0 } && battle.Units[0].Mp == 0, "Double White finishes with an affordable Cure after restoring the second selection");
        }
        else
        {
            Require(battle.Units[0].Mp == 6, "a regular rescue pays only the Life cost");
        }
    }

    internal static void CheckRejectedOrders(Ff9Resources resources)
    {
        Check(21, new(BattleActionKind.Spell, 0, 16, 25, 22), silence: true);
        Check(22, new(BattleActionKind.Spell, 0, 16, 25, 22), mp: 2);
        Check(15, new(BattleActionKind.Spell, 1, 16, 50, 31), silence: true);
        Check(15, new(BattleActionKind.Spell, 1, 16, 50, 31), mp: 3);
        Check(24, new(BattleActionKind.Item, 0, 1, 237, 14));
        Check(22, new(BattleActionKind.Spell, 0, 16, 25, 23), mp: 1, twice: true);

        void Check(int message, Ff9Battle.Command order, bool silence = false, int mp = 50, bool twice = false)
        {
            GameProgress progress = new() { LastBattle = 305 };
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [1, 3, -1, -1];
            progress.Inventory.Clear();
            PartyMember caster = progress.Party.Members[1];
            caster.Status = silence ? (int)BattleCondition.Silence : 0;
            if (twice)
            {
                caster.Status |= (int)BattleCondition.Trance;
                caster.Trance = 255;
                caster.Level = 15;
                caster.Spirit = 40;
            }
            progress.Party.Members[3].EquippedSupport = 1UL << (int)SupportAbility.HalfMp;
            byte[] globals = new byte[2048];
            globals[16] = 1;
            Ff9Battle initial = new(resources.LoadBattle(305), progress, resources.Party, globals, seed: 26, retainEffectGraphics: false);
            while (initial.Frame < 6)
            {
                initial.Tick();
            }

            BattleUnit actor = initial.Units[order.Slot];
            actor.Mp = mp;
            actor.Queued = true;
            actor.Atb = actor.MaxAtb;
            progress.Ticks = initial.Frame;
            Ff9Battle.Command[] pending = twice ? [order, order] : [order];
            if (message == 21)
            {
                pending = [order, new(BattleActionKind.Spell, order.Slot, 16, 0, 50)];
            }
            Ff9Battle.Snapshot saved = initial.Capture(false) with { Queue = pending };
            Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
            battle.Tick();
            if (twice)
            {
                Require(battle.Units[0] is { Trance: 220, Queued: true }, "a rejected first cast consumes half the cost and leaves the second pending");
                progress.Ticks = battle.Frame;
                battle = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
                battle.Tick();
                Require(battle.Units[0].Trance == 185, "the second cast consumes the other half after loading");
            }
            if (message == 21)
            {
                Require(battle.Capture(false).Queue is [{ CommandId: 50 }], "Return Magic retains its own slot without holding the ordinary order's gauge");
            }
            actor = battle.Units[order.Slot];
            Require(!actor.Queued && actor.Atb < actor.MaxAtb && actor.Mp == mp, "a rejected order releases the gauge without consuming MP");
            Require(battle.CurrentTiming == null && battle.Actions.Count == 0 && battle.BattleMessage == resources.BattleFollowText(message), $"localized rejection message {message} replaces the action");
        }
    }

    internal static void CheckSpellPlanning(Ff9Resources resources)
    {
        CheckPendingFinisher(resources);
        CheckHealerWait(resources);
        foreach (int ability in new[] { 51, 67 })
        {
            GameProgress progress = SetupParty(resources, ability, false);
            progress.LastBattle = 305;
            progress.SeenSummons.Clear();
            PartyMember caster = progress.Party.Members[progress.Party.Slots[0]];
            caster.Hp = caster.MaxHp;
            PartyMember partner = progress.Party.Members[progress.Party.Slots[1]];
            partner.Hp = partner.MaxHp;
            caster.Abilities = [.. caster.Abilities, 1, 2];
            byte[] globals = new byte[2048];
            Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, seed: 26, retainEffectGraphics: false);
            IBattleEventHost host = battle;
            host.WriteMember(0, 40, ushort.MaxValue);
            while (battle.Frame < 20 && battle.ReadySlot == null)
            {
                battle.Tick();
            }
            int element = resources.Party.Abilities[ability].Element;
            foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
            {
                host.WriteMember(enemy.Slot, 35, 8000);
                host.WriteMember(enemy.Slot, 36, 8000);
                host.WriteMember(enemy.Slot, 51, element);
            }

            FieldInput shortcut = new(0, 0, 1);
            battle.Tick(shortcut);
            Require(battle.SelectedAbility == ability && battle.SelectedCommand == (ability == 51 ? 16 : 20) && battle.SelectedMask == 48, $"the current summon variant {ability} and all targets share the quick command, got {battle.SelectedAbility}/{battle.SelectedCommand}/{battle.SelectedMask}");
            ulong state = progress.Random.State;
            Require(battle.AutoPlayInput().Z == 1 && progress.Random.State == state && progress.SeenSummons.Count == 0, "prediction neither casts the summon nor consumes randomness");
            progress.Ticks = battle.Frame;
            battle = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
            Require(battle.SelectedAbility == ability && battle.SelectedMask == 48, "restoring aim preserves the summon choice");
            host = battle;
            host.WriteMember(5, 49, element);
            battle.Tick(shortcut);
            Require(battle.SelectedAbility == 1 && battle.AutoPlayInput().Z == 0, "one absorbing monster blocks a group summon");
            host.WriteMember(5, 49, 0);
            host.WriteMember(0, 36, 100);
            battle.Tick(shortcut);
            Require(battle.SelectedAbility == 2, "Cura takes priority over offense for a large deficit");
            host.WriteMember(0, 36, 500);
            battle.Tick(shortcut);
            Require(battle.SelectedAbility == 1, "Cure suffices for a smaller deficit");
        }
    }

    internal static void CheckHealerWait(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 932 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Join(resources.Party, 6, false, 6, 2, 6);
        progress.Party.Slots = [0, 6, -1, -1];
        PartyMember healer = progress.Party.Members[6];
        healer.Abilities = [1];
        healer.Mp = healer.MaxMp = 100;
        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(932), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        foreach (BattleUnit unit in initial.Units)
        {
            unit.Atb = unit.IsPlayer ? unit.MaxAtb : 0;
        }
        while (initial.ReadySlot == null && initial.Frame < 900)
        {
            initial.Units[^1].Atb = 0;
            initial.Tick();
        }
        Require(initial.ReadySlot == 0, $"expected the leader to have the first ready turn, got {initial.ReadySlot} at frame {initial.Frame}");
        initial.Units[0].Status |= (uint)BattleCondition.Heat;
        initial.Units[0].StatusTime[24] = 1000;
        initial.Units[^1].Queued = true;
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with
        {
            Queue = [new(BattleActionKind.EnemyCommand, 4, 1, 0)]
        };
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        battle.Configuration.Settings = battle.Configuration.Settings with { ActiveTime = false };
        for (int tick = 0; tick < 8 && battle.ReadySlot == 0; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.ReadySlot == 1 && !battle.SelectingCommand && !battle.ChoosingTarget && battle.Choices.Any(choice => choice.Kind == BattleActionKind.Spell && choice.Ability == 1), "Heat passes the turn to the healer with the ability list open");
        progress.Ticks = battle.Frame;
        Ff9Battle.Snapshot list = battle.Capture(false);
        Require(battle.CurrentTiming == null && list.Queue is [{ Kind: BattleActionKind.EnemyCommand }], "Wait holds the queued enemy attack while the list is open");
        battle.Tick(battle.AutoPlayInput());
        Require(battle.SelectingCommand && battle.ReadySlot == 1 && !battle.Units[1].Queued, "the healer returns to the command panel without spending a turn");
        Require(battle.CurrentTiming is { Kind: BattleActionKind.EnemyCommand, Slot: 4, TargetMask: 1 }, "the enemy strike starts as soon as the healer releases Wait");

        Ff9Battle active = Ff9Battle.Restore(resources, progress, globals, list, retainEffectGraphics: false);
        active.Configuration.Settings = active.Configuration.Settings with { ActiveTime = true };
        active.Tick(active.AutoPlayInput());
        Require(!active.SelectingCommand && active.ReadySlot == 1 && active.CurrentTiming is { Kind: BattleActionKind.EnemyCommand, Slot: 4 }, "Active lets the same strike start without closing the list");
    }

    internal static void CheckPendingFinisher(Ff9Resources resources)
    {
        Check(BattleActionKind.EnemyCommand, incomingTarget: 1, critical: true, finish: false);
        Check(BattleActionKind.EnemyCommand, incomingTarget: 2, critical: false, finish: false);
        Check(BattleActionKind.EnemyCommand, incomingTarget: 2, critical: true, finish: true);
        Check(BattleActionKind.Counter, incomingTarget: 2, critical: true, finish: true);

        void Check(BattleActionKind kind, int incomingTarget, bool critical, bool finish)
        {
            GameProgress progress = new() { LastBattle = 70 };
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [0, 1, -1, -1];
            PartyMember mage = progress.Party.Members[1];
            mage.Abilities = [25];
            mage.Hp = critical ? 1 : mage.MaxHp / 3;
            progress.Inventory.Clear();
            progress.AddItem(236, 1);
            byte[] globals = new byte[2048];
            Ff9Battle initial = new(resources.LoadBattle(70), progress, resources.Party, globals, seed: 1, pattern: 0, retainEffectGraphics: false);
            for (int tick = 0; tick < 6; tick++)
            {
                initial.Tick();
            }
            BattleUnit caster = initial.Units[1];
            BattleUnit enemy = initial.Units[^1];
            enemy.Hp = 1;
            caster.Queued = true;
            enemy.Queued = true;
            progress.Ticks = initial.Frame;
            Ff9Battle.Snapshot saved = initial.Capture(false) with
            {
                Actions = [new BattleAction(0, BattleActionKind.Item, 0, caster.Mask, 240, 72, -1, false, false)],
                Queue = [new(kind, enemy.Slot, incomingTarget, 0), new(BattleActionKind.Spell, caster.Slot, enemy.Mask, 25, 22)]
            };
            Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
            BattleUnit leader = battle.Units[0];
            leader.Atb = leader.MaxAtb;
            for (int tick = 0; tick < 30 && !leader.Queued; tick++)
            {
                battle.Tick(battle.AutoPlayInput());
            }
            Require(battle.CurrentTiming is { } hit && hit.Kind == kind && hit.TargetMask == incomingTarget && hit.Impact >= battle.Frame, "the party commits its next order before the incoming strike lands");
            Require(battle.Units[1].Has(BattleCondition.LowHp) == critical, "the caster's health is evaluated at the decision frame");
            Ff9Battle.Command[] orders = battle.Capture(false).Queue;
            Require(orders is [{ Kind: BattleActionKind.Spell, Slot: 1 }, { Slot: 0 }], "the leader acts after the pending spell");
            if (!finish)
            {
                Require(orders[1] is { Kind: BattleActionKind.Item, Ability: 236, TargetMask: 2 }, "keep the support turn when the caster is outside the strike or above critical HP");
                return;
            }
            Require(orders[1] is { Kind: BattleActionKind.Attack, TargetMask: 16 }, $"expected a finishing strike before {kind} knocks out the caster, got {orders[1]}");
            for (int tick = 0; tick < 400 && battle.Actions.Count < 3 && !battle.Finished; tick++)
            {
                battle.Tick();
            }
            Require(!battle.Units[1].Alive && battle.Actions is [_, var strike, { Kind: BattleActionKind.Attack, Slot: 0 }] && strike.Kind == kind && !battle.Units[^1].Alive, "the caster loses the spell and the leader finishes the enemy");
            Require(progress.ItemCount(236) == 1, "the finishing strike saves the potion");
        }
    }

    internal static void CheckSummonCost(Ff9Resources resources)
    {
        Require(Cost(0, false) == 24, "normal summon cost");
        Require(Cost(1, false) == 96, "the story's summon penalty is reflected in the menu");
        Require(Cost(1, true) == 48, "Half MP applies after the story modifier");

        int Cost(byte penalty, bool half)
        {
            GameProgress progress = SetupParty(resources, 49, false);
            if (half)
            {
                progress.Party.Members[2].EquippedSupport |= 1UL << (int)SupportAbility.HalfMp;
            }
            byte[] globals = new byte[2048];
            globals[18] = penalty;
            Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, 1, 1);
            ((IBattleEventHost)battle).WriteMember(0, 40, battle.Units[0].MaxAtb);
            for (int tick = 0; tick < 10 && battle.ReadySlot == null; tick++)
            {
                battle.Tick();
            }
            battle.Tick(new FieldInput(Ff9Session.MenuButton));
            return battle.Choices.Single(choice => choice.Kind == BattleActionKind.Spell && choice.Ability == 49).Cost;
        }
    }

    private static GameProgress SetupParty(Ff9Resources resources, int ability, bool shortSummon)
    {
        int slot = ability switch
        {
            5 or 15 or >= 49 and <= 64 => 2,
            6 or 22 or 23 or >= 66 and <= 74 => 6,
            >= 78 and <= 99 => 5,
            101 or 103 or 106 or 182 => 0,
            183 or 184 => 5,
            188 => 1,
            >= 126 and <= 138 => 7,
            >= 140 => 3,
            _ => 4
        };
        GameProgress progress = new() { DragonCount = 11 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [slot, slot == 1 ? 0 : 1, -1, -1];
        if (slot is 5 or 6 or 7)
        {
            progress.Party.Join(resources.Party, slot, false, slot, slot == 6 ? 2 : 0, slot);
        }
        PartyMember caster = progress.Party.Members[slot];
        caster.Level = ability == 85 ? 99 : 15;
        caster.Abilities = ability >= 182 ? [] : [ability is 134 or 137 or 138 ? ability - 8 : ability];
        caster.Hp = ability == 87 ? 1 : 480;
        caster.MaxHp = 800;
        caster.Mp = 100;
        caster.MaxMp = 150;
        bool summon = ability is >= 49 and <= 74;
        if (summon)
        {
            caster.Magic = 25;
            caster.Spirit = 40;
            caster.Abilities = [ability switch
            {
                67 => 66,
                69 or 70 or 71 => 68,
                _ => ability
            }];
            caster.Equipment[4] = ability switch
            {
                67 => 222,
                69 => 228,
                70 => 229,
                71 => 227,
                _ => 255
            };
            if (shortSummon != (ability == 67))
            {
                progress.SeenSummons.Add(ability);
            }
            if (ability == 58)
            {
                caster.EquippedSupport = 1UL << (int)SupportAbility.OdinsSword;
            }
            if (ability == 49 && !shortSummon)
            {
                progress.SeenSummons.Add(ability);
                caster.EquippedSupport = 1UL << (int)SupportAbility.Boost;
            }
            progress.AddItem(225, 6);
            progress.AddItem(233, 5);
        }
        if (ability is 23 or >= 78 and <= 106 or 126 or 129 or 134 or 137)
        {
            caster.Magic = 25;
            caster.Spirit = 40;
            progress.ChangeGil(10000);
            progress.RemoveItem(247, progress.ItemCount(247));
            progress.AddItem(247, 2);
            progress.FrogCount = 28;
        }
        if (ability == 188)
        {
            caster.Magic = 25;
        }
        if (ability is 134 or 137 or 138 or 184 || ability == 49 && shortSummon)
        {
            caster.Status = 1 << 14;
            caster.Trance = 255;
        }

        PartyMember ally = progress.Party.Members[progress.Party.Slots[1]];
        ally.Spirit = 20;
        ally.MaxHp = 500;
        ally.Hp = ability is 5 or 6 or 72 or 130 or 138 ? 0 : 300;
        ally.Mp = 2;
        if (ability == 148)
        {
            ally.Hp = 10;
        }
        if (ability == 93)
        {
            caster.Status = 16;
            ally.Status = 16;
        }

        return progress;
    }

    private static Ff9Battle Cast(Ff9Resources resources, GameProgress progress, int ability)
    {
        byte[] globals = new byte[2048];
        globals[16] = 1;
        Ff9Battle battle = new(resources.LoadBattle(ability == 80 ? 96 : 305), progress, resources.Party, globals, 1, ability == 80 ? 0 : 1);
        IBattleEventHost script = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            script.WriteMember(unit.Slot, 40, unit.Slot == 0 ? 65535 : 0);
            if (!unit.IsPlayer)
            {
                script.WriteMember(unit.Slot, 35, 3200);
                int hp = ability switch
                {
                    183 => 700,
                    184 => 1500,
                    _ => 3000
                };
                script.WriteMember(unit.Slot, 36, unit.Slot == 4 ? hp : 3100);
            }
        }

        for (int tick = 0; tick < 20 && battle.ReadySlot == null; tick++)
        {
            battle.Tick();
        }
        Press(Ff9Session.MenuButton);
        for (int i = 0; i < battle.Choices.Count && battle.SelectedAbility != ability; i++)
        {
            Press(0x40);
        }
        Require(battle.SelectedAbility == ability, "the current command list includes the learned skill");
        Press(Ff9Session.ConfirmButton);
        progress.Random.State = 49;
        Press(Ff9Session.ConfirmButton);
        BattleCommandTiming timing = BattleTestInput.WaitForCommand(battle, "The selected skill did not start.");
        int? title = battle.BattleTitle ? battle.Frame - 1 : null;
        string? titleText = battle.BattleTitle ? battle.BattleMessage : null;
        while (battle.Frame < timing.Impact && !battle.Finished)
        {
            foreach (BattleUnit unit in battle.Units.Skip(1))
            {
                script.WriteMember(unit.Slot, 40, 0);
            }
            battle.Tick();
            if (battle.BattleTitle)
            {
                title ??= battle.Frame - 1;
                titleText ??= battle.BattleMessage;
            }
        }
        if (ability is 182 or 188)
        {
            Require(title != null && titleText == resources.BattleCommandTitle(ability), $"localized title for {ability} at {title} ({timing.Start}–{timing.Impact})");
        }
        Require(battle.Actions.Count == 0, "the skill waits for its own effect callback");
        if (ability == 93)
        {
            Require(battle.AvailableItemCount(247) == 0 && progress.ItemCount(247) == 2, "Angel’s Snack reserves a remedy per recipient until impact");
        }
        progress.Random.State = 49;
        battle.Tick();
        BattleAction action = battle.Actions.Single();
        Require(action.Frame == timing.Impact && !action.Miss, "the skill resolves on its scheduled frame");
        return battle;

        void Press(int buttons)
        {
            battle.Tick(new FieldInput(buttons));
            battle.Tick();
        }
    }

    internal static void CheckLastPhoenix(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [6, 1, -1, -1];
        progress.Party.Join(resources.Party, 6, false, 6, 2, 6);
        progress.AddItem(249, 99);
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], 1, 1);
        IBattleEventHost script = battle;
        IEventHost system = battle;
        Require(system.ReadSystem(42) == 0, "Eiko in the party does not imply a pending Phoenix");
        foreach (BattleUnit unit in battle.Units.Where(unit => unit.IsPlayer))
        {
            script.WriteMember(unit.Slot, 36, 0);
        }
        for (int tick = 0; tick < 100 && !battle.Finished && system.ReadSystem(42) == 0; tick++)
        {
            progress.Random.State = 49;
            Advance();
        }
        Require(system.ReadSystem(42) == 1 && battle.CurrentTiming == null, "battle scripts observe a queued Phoenix as soon as the fall finishes");
        Advance();
        BattleCommandTiming timing = battle.CurrentTiming ?? throw new InvalidOperationException("The queued Phoenix never started.");
        Require(timing is { Ability: 73, TargetMask: 3 } && system.ReadSystem(42) == 1, "the current system command keeps the selector set");
        while (battle.Frame < timing.Impact && !battle.Finished)
        {
            Advance();
        }
        Require(!battle.Units[0].Alive && !battle.Units[1].Alive, "the party remains down before the effect callback");
        Advance();
        Require(battle.Units[0].Alive && battle.Units[1].Alive && progress.ItemCount(249) == 99, "Phoenix revives both members without spending a pinion");
        while (battle.Frame <= timing.End && !battle.Finished)
        {
            Advance();
        }
        Require(system.ReadSystem(42) == 0 && battle.Result == 0 && battle.Actions is [{ Ability: 73 }], "the selector resets and ordinary combat resumes");

        void Advance()
        {
            foreach (BattleUnit unit in battle.Units)
            {
                script.WriteMember(unit.Slot, 40, 0);
            }
            battle.Tick();
        }
    }

    internal static void CheckShoulderEscape(Ff9Resources resources)
    {
        CheckEscapeBetweenCommands(resources);
        CheckEscapeGil(resources, fleeGil: true, millionaire: false, reward: 17);
        CheckEscapeGil(resources, fleeGil: true, millionaire: true, reward: 25);
        CheckEscapeGil(resources, fleeGil: true, millionaire: true, reward: 25, initialGil: 9999990, afterEvent: true);
        CheckEscapeGil(resources, fleeGil: false, millionaire: true, reward: 0, afterEvent: true);
    }

    private static void CheckEscapeBetweenCommands(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 305 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        PartyMember leader = progress.Party.Members[0];
        leader.Level = 99;
        leader.Hp = leader.MaxHp = 9999;
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        for (int tick = 0; tick < 900 && battle.CurrentTiming == null; tick++)
        {
            battle.Units[0].Atb = 0;
            battle.Units[^1].Atb = battle.Units[^1].MaxAtb;
            battle.Tick();
        }
        Require(battle.CurrentTiming is { Kind: BattleActionKind.EnemyCommand }, "an enemy command delays escape");
        int end = battle.CurrentTiming!.End;
        while (battle.Frame < end - 1)
        {
            battle.Tick();
        }
        foreach (int frame in new[] { end - 1, end })
        {
            progress.Ticks = frame;
            Ff9Battle.Snapshot saved = battle.Capture(false);
            saved = saved with { Escape = saved.Escape with { Held = true, Hold = Ff9Session.FieldTicksPerSecond } };
            Ff9Battle copy = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
            copy.Tick(new FieldInput(0xc00));
            Require(progress.EscapeCount == (frame == end ? 1 : 0), "the escape roll is blocked through the last enemy frame and allowed on the command boundary");
            battle.Tick();
        }
    }

    internal static void CheckEscapeGil(Ff9Resources resources, bool fleeGil, bool millionaire, int reward, int initialGil = 500, bool afterEvent = false, IBattleGuestProvider? guests = null)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        progress.Gil = initialGil;
        PartyMember leader = progress.Party.Members[1];
        leader.Level = 99;
        if (fleeGil)
        {
            leader.EquippedSupport |= 1UL << (int)SupportAbility.FleeGil;
        }
        if (millionaire)
        {
            leader.EquippedSupport |= 1UL << (int)SupportAbility.Millionaire;
        }
        BattleResources encounter = resources.LoadBattle(305);
        if (afterEvent)
        {
            encounter = encounter with { Scene = encounter.Scene with { Flags = encounter.Scene.Flags | BattleSceneFlags.AfterEvent } };
        }
        Ff9Battle battle = new(encounter, progress, resources.Party, new byte[2048], 1, 1, guests: guests);
        IBattleEventHost script = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            script.WriteMember(unit.Slot, 40, 0);
        }

        FieldInput held = new(0xC00);
        for (int tick = 0; tick < Ff9Session.BattleTicksPerSecond; tick++)
        {
            battle.Tick(held);
        }
        Require(progress.EscapeCount == 0, "holding for exactly one second has not rolled escape yet");
        battle.Tick();
        for (int tick = 0; tick < Ff9Session.BattleTicksPerSecond; tick++)
        {
            battle.Tick(held);
        }
        Require(progress.EscapeCount == 0, "releasing either shoulder resets the hold timer");
        int expectedGil = Math.Min(9999999, initialGil + reward);
        VerifyEscape(battle, progress, expectedGil, held, fleeGil);
        Require(battle.Actions.Count == 0, "manual escape consumes no battle command or ATB turn");
        Require(battle.Rewards.Gil == reward && battle.Rewards.CreditedGil == expectedGil - initialGil, "Millionaire applies once to the truncated escape amount before the gil cap");
        Require(!fleeGil || battle.Rewards.StartingGil == initialGil, "the escape result starts from the original purse");
    }

    private static void VerifyEscape(Ff9Battle battle, GameProgress progress, int expectedGil, FieldInput controls = default, bool paid = false)
    {
        List<int> sounds = [];
        battle.Sound += sound => sounds.Add(sound.Id);
        battle.Tick(controls);
        Require(battle.Phase == 5 && battle.Units[0].SequenceFade == 32 && battle.Units[1].SequenceFade == 30, "the running members start the shared escape fade");
        for (int frame = 0; frame < 15; frame++)
        {
            battle.Tick();
        }
        Require(battle.Finished && battle.Result == 4 && progress.EscapeCount == 1, "escape completes once the running members disappear");
        Require(sounds.SequenceEqual([2906, 2907, 2908]) && battle.Units.Take(2).All(unit => unit.Hidden), "the escape starts one sound group and hides both members");
        Require(progress.Gil == expectedGil, "escape applies the correct gil change");
        Require(battle.Rewards.Paid == paid && battle.Rewards is { AbilityPoints: 0, Experience: 0, Items.Count: 0, Members.Count: 0, Card: null }, "only Flee-Gil opens the normal result screen and no escape grants ordinary loot");
        battle.Tick();
        Require(progress.Gil == expectedGil && progress.EscapeCount == 1, "the escape outcome is final");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
