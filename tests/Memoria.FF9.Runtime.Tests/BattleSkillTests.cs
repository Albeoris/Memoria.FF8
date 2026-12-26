using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleSkillTests
{
    internal static void Selected(Ff9Resources resources)
    {
        foreach (int ability in new[] { 5, 6, 15, 22, 117, 119, 120, 122, 123, 124, 130, 138, 141, 142, 143, 144, 145, 146, 147, 151 })
        {
            int effect = resources.Party.Abilities[ability].VisualId;
            if (Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1")
            {
                Check(resources, ability);
            }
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

    internal static void Check(Ff9Resources resources, int ability, bool shortSummon = false)
    {
        int slot = ability switch
        {
            5 or 15 or >= 49 and <= 64 => 2,
            6 or 22 or >= 66 and <= 74 => 6,
            130 or 138 => 7,
            >= 140 => 3,
            _ => 4
        };
        GameProgress progress = new() { DragonCount = 11 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [slot, 1, -1, -1];
        if (slot is 6 or 7)
        {
            progress.Party.Join(resources.Party, slot, false, slot, slot == 6 ? 2 : 0, slot);
        }
        PartyMember caster = progress.Party.Members[slot];
        caster.Level = 15;
        caster.Abilities = [ability == 138 ? 130 : ability];
        caster.Hp = 480;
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
        if (ability == 138 || ability == 49 && shortSummon)
        {
            caster.Status = 1 << 14;
            caster.Trance = 255;
        }

        PartyMember ally = progress.Party.Members[1];
        ally.Spirit = 20;
        ally.MaxHp = 500;
        ally.Hp = ability is 5 or 6 or 72 or 130 or 138 ? 0 : 300;
        ally.Mp = 2;

        byte[] globals = new byte[2048];
        globals[16] = 1;
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, 1, 1);
        IBattleEventHost script = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            script.WriteMember(unit.Slot, 40, unit.Slot == 0 ? 65535 : 0);
            if (!unit.IsPlayer)
            {
                script.WriteMember(unit.Slot, 35, 3200);
                script.WriteMember(unit.Slot, 36, unit.Slot == 4 ? 3000 : 3100);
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
        if (summon)
        {
            progress.Random.State = 49;
        }
        Press(Ff9Session.ConfirmButton);
        BattleCommandTiming timing = battle.CurrentTiming ?? throw new InvalidOperationException("The selected skill did not start.");
        while (battle.Frame < timing.Impact && !battle.Finished)
        {
            foreach (BattleUnit unit in battle.Units.Skip(1))
            {
                script.WriteMember(unit.Slot, 40, 0);
            }
            battle.Tick();
        }
        Require(battle.Actions.Count == 0, "the skill waits for its own effect callback");
        progress.Random.State = 49;
        battle.Tick();
        BattleAction action = battle.Actions.Single();
        Require(action.Frame == timing.Impact && !action.Miss, "the skill resolves on its scheduled frame");
        BattleUnit actor = battle.Units[0];
        BattleUnit partner = battle.Units[1];
        BattleUnit first = battle.Units[2];
        BattleUnit second = battle.Units[3];
        if (summon)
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
            49 => action.Damage == (shortSummon ? 1074 : 1612) && timing.Impact - timing.Start == (shortSummon ? 169 : 339),
            55 => action.Damage == (shortSummon ? 1536 : 2304),
            58 => action.Damage > 0 && (!first.Alive || !second.Alive),
            72 => partner.Hp == 250 && first.Hp < 3000 && second.Hp < 3100 && action.TargetMask == 51,
            74 => action.Damage == (shortSummon ? 2634 : 3952),
            >= 49 and <= 74 => first.Hp < 3000 && second.Hp < 3100 && action.TargetMask == 48,
            117 => first is { Hp: 2758, Mp: 157, LastImpact.MpDamage: 15 },
            119 => first.Hp == 2800 && second.Hp == 2900,
            120 => actor.Mp == 66 && partner.Mp == 4 && partner.LastImpact?.MpDamage == -2,
            122 => actor.Mp == actor.MaxMp && partner.Mp == partner.MaxMp,
            123 => first.Hp == 2626 && second.Hp == 2692,
            124 => action.Damage == 121,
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
            _ => throw new ArgumentOutOfRangeException(nameof(ability))
        };
        Require(correct, $"unexpected result for skill {ability}");

        void Press(int buttons)
        {
            battle.Tick(new FieldInput(buttons));
            battle.Tick();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
