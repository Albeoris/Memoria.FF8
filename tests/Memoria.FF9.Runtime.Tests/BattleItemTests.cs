using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleItemTests
{
    internal static void Run(Ff9Resources resources, int id)
    {
        TestUse(resources, id, seed: 1);
        if (id == 240)
        {
            TestGroupCureAndRevival(resources);
        }
        if (id == 242)
        {
            TestPetrifiedAlly(resources);
            TestPetrifiedHealer(resources, restore: false);
            TestPetrifiedHealer(resources, restore: true);
        }
        if (id == 253)
        {
            TestUse(resources, id, seed: 0);
        }
    }

    private static void TestGroupCureAndRevival(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 336 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [2, 0, 1, -1];
        progress.Inventory.Clear();
        progress.AddItem(240, 1);
        progress.Party.Members[0].Hp = 30;
        progress.Party.Members[1].Hp = 0;
        progress.Party.Members[2].Hp = 30;
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        foreach (BattleUnit unit in battle.Units)
        {
            unit.Atb = 0;
        }
        battle.Units[0].Atb = battle.Units[0].MaxAtb;
        while (battle.Frame < 100 && !battle.Units[0].Queued)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        if (!battle.Units[0].Queued)
        {
            throw new InvalidOperationException("The healer did not queue a group Cure.");
        }
        progress.Ticks = battle.Frame;
        battle = Ff9Battle.Restore(resources, progress, globals, battle.Capture(randomEncounter: false), retainEffectGraphics: false);
        battle.Units[1].Atb = battle.Units[1].MaxAtb;
        while (battle.Frame < 350 && battle.Actions.Count < 2)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        if (battle.Actions is not [{ Kind: BattleActionKind.Spell, Program: 10, TargetMask: 7 }, { Kind: BattleActionKind.Item, Ability: 240, TargetMask: 4 }] ||
            !battle.Units[2].Alive || progress.ItemCount(240) != 0)
        {
            throw new InvalidOperationException("The group Cure includes the fallen ally in its mask but cannot replace Phoenix Down.");
        }
    }

    private static void TestPetrifiedAlly(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 3, 6];
        progress.Inventory.Clear();
        progress.AddItem(236, 1);
        progress.AddItem(242, 1);
        progress.Party.Members[3].Status = (int)BattleCondition.Petrify;
        Ff9Battle battle = new(resources.LoadBattle(575), progress, resources.Party, new byte[2048], seed: 1, retainEffectGraphics: false);
        BattleUnit knight = battle.Units[2];
        int hp = knight.Hp;
        while (battle.Frame < 600 && knight.Has(BattleCondition.Petrify))
        {
            battle.Tick(battle.AutoPlayInput());
        }

        if (battle.Actions.LastOrDefault() is not { Kind: BattleActionKind.Item, Ability: 242, TargetMask: 4 } ||
            knight.Hp != hp || !knight.CanAct || progress.ItemCount(242) != 0 || progress.ItemCount(236) != 1)
        {
            throw new InvalidOperationException("The petrified ally did not regain a turn after using one Soft.");
        }
    }

    private static void TestPetrifiedHealer(Ff9Resources resources, bool restore)
    {
        GameProgress progress = new() { LastBattle = 336 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 5, 6, 7];
        progress.Inventory.Clear();
        progress.AddItem(236, 1);
        progress.AddItem(242, 1);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        foreach (BattleUnit unit in battle.Units)
        {
            unit.Atb = 0;
        }
        BattleUnit leader = battle.Units[0];
        leader.Hp = leader.MaxHp / 2;
        leader.Atb = leader.MaxAtb;
        while (battle.ReadySlot == null && battle.Frame < 500)
        {
            battle.Tick();
        }
        battle.Tick(new FieldInput(0, 1, -1));
        battle.Tick(new FieldInput(Ff9Session.ConfirmButton, 0, -1));
        if (!leader.Queued || battle.CurrentTiming != null || battle.AvailableItemCount(236) != 0)
        {
            throw new InvalidOperationException("The leader must have a reserved, queued Potion before petrification.");
        }
        leader.Status |= (uint)BattleCondition.Petrify;
        foreach (BattleUnit unit in battle.Units.Skip(1).Where(unit => unit.IsPlayer))
        {
            unit.Atb = unit.MaxAtb;
        }
        if (restore)
        {
            progress.Ticks = battle.Frame;
            battle = Ff9Battle.Restore(resources, progress, globals, battle.Capture(randomEncounter: false), retainEffectGraphics: false);
            leader = battle.Units[0];
        }

        while (battle.Frame < 350 && battle.Actions.Count < 2)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        if (battle.Actions is not [{ Kind: BattleActionKind.Item, Ability: 242, TargetMask: 1, Slot: > 0 }, { Kind: BattleActionKind.Item, Ability: 236, TargetMask: 1, Slot: 0 }] ||
            !leader.CanAct || leader.Hp != leader.MaxHp || progress.ItemCount(242) != 0 || progress.ItemCount(236) != 0)
        {
            throw new InvalidOperationException("An ally must use Soft before the blocked healer can finish the queued Potion.");
        }
    }

    private static void TestUse(Ff9Resources resources, int id, int seed)
    {
        GameProgress progress = new() { LastBattle = 336 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 5, 6, 7];
        progress.Inventory.Clear();
        progress.AddItem(id, 2);
        PartyMember leader = progress.Party.Members[0];
        leader.MaxHp = 300;
        leader.Hp = id is 240 or 249 ? 0 : 51;
        leader.MaxMp = 215;
        leader.Mp = 3;
        leader.Status = id switch
        {
            241 => (int)BattleCondition.Silence,
            242 => (int)BattleCondition.Petrify,
            243 => (int)BattleCondition.Poison,
            244 or 247 => (int)BattleCondition.Blind,
            245 => (int)BattleCondition.Zombie,
            246 => (int)BattleCondition.Virus,
            248 => (int)BattleCondition.Trouble,
            251 => (int)BattleCondition.Berserk,
            _ => 0
        };

        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, globals, seed);
        BattleUnit target = id is 250 or 252 ? battle.Units[4] : battle.Units[0];
        int initialHp = target.Hp;
        Require(battle.CanUseBattleItem(id, target) && !battle.CanUseBattleItem(-1, target), "item eligibility");
        Submit();
        BattleCommandTiming first = BattleTestInput.WaitForCommand(battle, "The selected item was not started.");
        Require(first.Kind == BattleActionKind.Item && first.Ability == id, "selected item");
        Require(progress.ItemCount(id) == 2 && battle.AvailableItemCount(id) == 1, "active reservation");
        if (id == 238)
        {
            int second = Submit();
            Require(battle.Frame < first.Impact && battle.AvailableItemCount(id) == 0 && !battle.CanUseBattleItem(id, target), "an active and a queued use reserve separate copies");
            progress.Ticks = battle.Frame;
            Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress other, out _);
            IBattleEventHost host = copy;
            int hp = copy.Units[second].Hp;
            host.WriteMember(second, 36, 0);
            Require(copy.AvailableItemCount(id) == 1 && !copy.Units[second].Queued, "knockout releases the waiting actor’s reservation");
            host.WriteMember(second, 36, hp);
            while (copy.Frame <= first.End)
            {
                copy.Tick();
            }
            Require(other.ItemCount(id) == 1 && copy.AvailableItemCount(id) == 1 && copy.Actions.Count(action => action.Kind == BattleActionKind.Item) == 1 && copy.CurrentTiming?.Kind != BattleActionKind.Item, "revival does not resume a cancelled order");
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
            case >= 224 and <= 235:
            case 254:
                int recovery = id == 254 ? 8 : 24 + 16 * (id - 224);
                Require(target.Hp == initialHp + recovery && impact.Damage == -recovery, "gem restores HP based on inventory before consumption");
                break;
            case 250:
            case 252:
                int damage = id == 250 ? 9999 : 60;
                Require(impact.Damage == damage && target.Hp == Math.Max(0, initialHp - damage), "offensive item applies damage to the selected enemy");
                break;
            case 236:
            case 237:
                int potion = id == 236 ? 150 : 450;
                Require(target.Hp == Math.Min(300, initialHp + potion) && target.Mp == 3 && impact.Damage == -potion && impact.MpDamage == null, "potion heals HP");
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
                Require(!battle.Figures.Any(figure => figure.Slot == target.Slot), "Elixir assigns both pools without a numerical recovery figure");
                break;
            case 240:
            case 249:
                Require(target.Alive && target.Hp is >= 1 and <= 10 && impact.Damage == -target.Hp, "revival");
                Require(!battle.Figures.Any(figure => figure.Slot == target.Slot), "revival items set HP directly without a damage or recovery figure");
                Require(target.Knockout is { Motion: 6, Frame: 0 }, "Phoenix Down starts the recovery animation on impact");
                break;
            case 253:
                Require(target.Hp == 201 && target.Mp == 110 && impact is { Damage: -150, MpDamage: -107 }, "tent restores half the maximum HP and MP");
                Require(target.Status == (seed == 0 ? 0x10018 : 0), "tent poison, blind and silence share one roll");
                break;
            case >= 241 and <= 248:
            case 251:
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
            Require(battle.ChoosingTarget && battle.SelectedTarget == target.Slot, "menu defaults to the intended side");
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
