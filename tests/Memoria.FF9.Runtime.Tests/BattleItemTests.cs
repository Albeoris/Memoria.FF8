using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleItemTests
{
    internal static void Run(Ff9Resources resources, int id)
    {
        TestUse(resources, id, seed: 1);
        if (id == 253)
        {
            TestUse(resources, id, seed: 0);
        }
    }

    private static void TestUse(Ff9Resources resources, int id, int seed)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 5, 6, 7];
        progress.Inventory.Clear();
        progress.AddItem(id, 2);
        PartyMember leader = progress.Party.Members[0];
        leader.MaxHp = 300;
        leader.Hp = id == 240 ? 0 : 51;
        leader.MaxMp = 215;
        leader.Mp = 3;
        leader.Status = id switch
        {
            242 => 1,
            244 => 16,
            _ => 0
        };

        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], seed);
        BattleUnit target = battle.Units[0];
        Require(battle.CanUseBattleItem(id, target) && !battle.CanUseBattleItem(-1, target), "item eligibility");
        Submit();
        BattleCommandTiming first = battle.CurrentTiming ?? throw new InvalidOperationException("The selected item was not started.");
        Require(first.Kind == BattleActionKind.Item && first.Ability == id, "selected item");
        Require(progress.ItemCount(id) == 2 && battle.AvailableItemCount(id) == 1, "active reservation");
        if (id == 238)
        {
            int second = Submit();
            Require(battle.Frame < first.Impact && battle.AvailableItemCount(id) == 0 && !battle.CanUseBattleItem(id, target), "an active and a queued use reserve separate copies");
            ((IBattleEventHost)battle).WriteMember(second, 34, 0);
            Require(battle.AvailableItemCount(id) == 1 && progress.ItemCount(id) == 2, "cancelling releases just the queued copy");
            Submit();
        }
        while (battle.Frame < first.Impact)
        {
            battle.Tick();
        }

        Require(progress.ItemCount(id) == 2 && target.LastImpact == null, "inventory remains intact until contact");
        battle.Tick();
        BattleImpact impact = target.LastImpact ?? throw new InvalidOperationException("An item produced no impact.");
        Require(impact.Frame == first.Impact && progress.ItemCount(id) == 1, "one item consumed at impact");
        switch (id)
        {
            case 236:
                Require(target.Hp == 201 && target.Mp == 3 && impact is { Damage: -150, MpDamage: null }, "potion heals HP");
                break;
            case 238:
                Require(target.Hp == 51 && target.Mp == 153 && impact is { Damage: 0, MpDamage: -150 }, "ether heals MP");
                Require(battle.AvailableItemCount(id) == 0, "queued ether remains reserved through recovery");
                while (battle.Frame < 320 && battle.Actions.Count < 2)
                {
                    battle.Tick();
                }
                Require(target.Mp == 215 && progress.ItemCount(id) == 0 && battle.Actions.Count == 2, "second item caps at maximum MP");
                break;
            case 239:
                Require(target.Hp == 300 && target.Mp == 215 && impact is { Damage: -249, MpDamage: -212 }, "elixir restores both points");
                break;
            case 240:
                Require(target.Alive && target.Hp is >= 1 and <= 10 && impact.Damage == -target.Hp, "revival");
                Require(target.Knockout is { Motion: 6, Frame: 0 }, "Phoenix Down starts the recovery animation on impact");
                break;
            case 253:
                Require(target.Hp == 201 && target.Mp == 110 && impact is { Damage: -150, MpDamage: -107 }, "tent restores half the maximum HP and MP");
                Require(target.Status == (seed == 0 ? 0x10018 : 0), "tent poison, blind and silence share one roll");
                break;
            case 242:
            case 244:
                Require(target.Status == 0 && impact.Damage == 0 && target.Hp == 51 && target.Mp == 3, "status removal");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(id));
        }

        int Submit()
        {
            int limit = battle.Frame + 50;
            while (battle.ReadySlot == null && battle.Frame < limit)
            {
                battle.Tick();
            }
            int owner = battle.ReadySlot ?? throw new InvalidOperationException("No actor ready.");
            Press(Ff9Session.MenuButton);
            while (battle.SelectedAbility != id && battle.Frame < limit)
            {
                Press(0x40);
            }
            Require(battle.SelectedAbility == id, "menu includes available item");
            Press(Ff9Session.ConfirmButton);
            Require(battle.ChoosingTarget && battle.SelectedTarget == 0, "menu defaults to the intended party member");
            Press(Ff9Session.ConfirmButton);
            return owner;
        }

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }

        void Require(bool condition, string description)
        {
            if (!condition)
            {
                throw new InvalidOperationException($"Item {id} failed at frame {battle.Frame} during {description}.");
            }
        }
    }
}
