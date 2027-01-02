using System.Buffers.Binary;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

internal static partial class Ff9AutoPlayRoute
{
    private static ReadOnlySpan<int> AirshipParty => [0, 6, 3, 1];

    private static bool ChangeCrew(PartyState party)
    {
        return !party.Slots.AsSpan().SequenceEqual(AirshipParty) && party.Find(6) is { Available: true };
    }

    // The Earth shrine left the second set of Gaia Gear on Quina. Use the
    // save point's party switch to transfer it to an active magic user.
    private static bool BorrowGaiaGear(GameProgress progress)
    {
        return progress.Party.Find(5) is { Available: true } quina && quina.Equipment[3] == GaiaGear && progress.ItemCount(154) > 0;
    }

    private static bool NeedsFloat(GameProgress progress)
    {
        // When one ally can already survive both Earth and LV5 Death, keep
        // the healer for the return trip if the party has run out of potions.
        if (progress.Party.Find(0) is { } leader && leader.Level % 5 != 0 && leader.Equipment[3] == GaiaGear &&
            progress.ItemCount(Potion) == 0 && progress.ItemCount(HiPotion) == 0 && progress.Party.Find(6) is { Available: true, Mp: > 0 })
        {
            return false;
        }
        // Keep the healer if LV5 Death would bypass the substitute's Float.
        return !BorrowGaiaGear(progress) && progress.ItemCount(GaiaGear) == 0 &&
            progress.Party.Find(1)?.Equipment[3] != GaiaGear && progress.Party.Find(4) is { Available: true } freya &&
            freya.Level % 5 != 0 && freya.Abilities.Contains(192 + (int)SupportAbility.AutoFloat);
    }

    private static bool ChangingEquipment(GameProgress progress)
    {
        return BorrowGaiaGear(progress) || progress.Party.Slots.Contains(5) || NeedsFloat(progress) && !progress.Party.Slots.Contains(4);
    }

    internal static int SelectParty(Ff9Session session, PartySelection selection)
    {
        if (session.State.Map is 2209 or 2600 or 2706 or 2750 or 2856 or 2916 && selection.Required == PartySelection.PartySize)
        {
            // Bring a second physical attacker to Oeilvert, where magic is sealed.
            // Regroup for Pandemonium and the flight to the Iifa Tree.
            ReadOnlySpan<int> party = session.State.Map switch
            {
                // Without spare restoratives shorten the fight against flying
                // enemies with Amarant's projectiles. Vivi can cast in the palace.
                2209 when session.Progress.ItemCount(PhoenixDown) == 0 && session.Progress.ItemCount(HiPotion) < 20 && session.Progress.Party.Find(7) is { Available: true } => [0, 7, 3, 6],
                2916 when BorrowGaiaGear(session.Progress) => [0, 6, 5, 1],
                2916 when NeedsFloat(session.Progress) => [0, 4, 3, 1],
                2600 or 2750 or 2916 => AirshipParty,
                2856 => [0, 1, 2, 3],
                _ => [0, 1, 3, 6]
            };
            for (int target = 0; target < selection.Required; target++)
            {
                int source = Array.IndexOf(selection.Slots, party[target]);
                if (source < 0 || source == target || source >= PartySelection.PartySize && selection.Fixed(selection.Slots[target]))
                {
                    continue;
                }
                if (selection.Picked is int picked && picked != source)
                {
                    return Ff9Session.CancelButton;
                }

                return selection.ButtonTo(selection.Picked.HasValue ? target : source);
            }
        }
        return selection.NextButton(session.Progress.Party);
    }

    internal static FieldInput BattleInput(Ff9Session session, Ff9Battle battle)
    {
        BattleSceneFlags flags = battle.Resources.Scene.Flags;
        // In reversed arenas the party carries its weakest weapons.
        // Avoid drawn-out optional battles, especially during a solo search.
        // Crystal World also launches ordinary opponents directly from the
        // field script. Spare supplies for the trip back to the rest point.
        bool returning = session.State.Map is >= 2921 and <= 2924 && RestockBeforeMemoria(session);
        if (!session.RandomEncounter && !returning || flags.HasFlag(BattleSceneFlags.NoEscape) || battle.Resources.Id == 950 && TrainingStage(session))
        {
            return battle.AutoPlayInput();
        }
        bool outOfPotions = session.Progress.ItemCount(Potion) == 0 && session.Progress.ItemCount(HiPotion) == 0;
        // Keep Phoenix Downs for the undead on the way down the Iifa Tree.
        int scenario = BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals);
        bool saveSupplies = scenario == 6800 || scenario is >= 9550 and <= 9750 && session.Progress.ItemCount(PhoenixDown) < 12 || session.State.Map is >= 2901 and <= 2926 || flags.HasFlag(BattleSceneFlags.ReverseAttack) ||
            scenario is >= 6690 and <= 6730 && session.Progress.ItemCount(PhoenixDown) < 12 ||
            outOfPotions && battle.Resources.Scene.Attacks.Any(attack => attack.Program == 16);
        // Multiple enemies can incapacitate the party before the next
        // restorative lands. Judge endurance by current HP without revivals.
        if (!saveSupplies)
        {
            int partyHp = 0;
            int currentHp = 0;
            int strongest = 0;
            int opponents = 0;
            int enemyHp = 0;
            foreach (BattleUnit unit in battle.Units)
            {
                if (unit.Active && unit.IsPlayer)
                {
                    partyHp += unit.MaxHp;
                    currentHp += unit.Hp;
                    strongest = Math.Max(strongest, unit.MaxHp);
                }
                else if (unit.Active && unit.Alive && unit.Targetable)
                {
                    opponents++;
                    enemyHp += unit.Hp;
                }
            }
            int revivals = session.Progress.ItemCount(PhoenixDown);
            // A fixed counter can cost a revival on every hit, even at full health.
            // React only after observing it from a surviving opponent.
            bool lethalCounter = battle.Actions.Any(action => action is { Kind: BattleActionKind.Counter, Program: 26 } && action.Damage >= strongest && System.Numerics.BitOperations.IsPow2(action.TargetMask) &&
                battle.Units.Any(unit => unit.Slot == action.Slot && !unit.IsPlayer && unit.Active && unit.Alive));
            saveSupplies = lethalCounter || revivals == 0 && enemyHp > currentHp ||
                opponents > 1 && revivals < opponents ||
                opponents > 1 && enemyHp > partyHp * 2 ||
                outOfPotions && currentHp * 2 < partyHp && revivals < PartySelection.PartySize;
        }
        if (!saveSupplies)
        {
            // Reserve Tents for mandatory encounters and for resting at moogles.
            return battle.AutoPlayInput(allowTent: false);
        }

        // Keep listening while the route overrides the normal command planner.
        battle.ObserveAutoPlayMessage();

        // Save supplies for the guardians. Hold both shoulder buttons and
        // choose Flee from Zidane's skill list on his first available turn.
        const int run = 0xc00;
        const int flee = 101;
        if ((battle.Frame & 1) != 0 || battle.ReadySlot is not int slot)
        {
            return new FieldInput(run);
        }
        BattleUnit runner = battle.Units.First(unit => unit.Slot == slot);
        if (runner.Has(BattleCondition.Heat) || battle.HeatPending(runner))
        {
            return new FieldInput(run);
        }
        PartyMember? actor = runner.Member;
        int button = Ff9Session.CancelButton;
        if (actor?.Abilities.Contains(flee) == true)
        {
            if (battle.Choices.Count == 0)
            {
                button = Ff9Session.MenuButton;
            }
            else if (battle.Choices.Any(choice => choice.Kind == BattleActionKind.Spell && choice.Ability == flee))
            {
                button = battle.SelectedAbility == flee ? Ff9Session.ConfirmButton : 0x40;
            }
        }
        else if (battle.RetreatRevival(runner) is FieldInput support)
        {
            return support with { Buttons = support.Buttons | run };
        }
        return new FieldInput(run | button);
    }

    // The Rebirth Ring teaches Auto-Life. Share it during training, starting
    // with the quickest learners. Restore each previous owner's accessory
    // once the ability is permanent.
    private static int TrainingAccessory(Ff9Session session, PartyMember member)
    {
        const int rebirthRing = 208;
        int ability = session.Catalog.Abilities.Length + (int)SupportAbility.AutoLife;
        ReadOnlySpan<int> order = [3, 1, 6, 0];
        foreach (int id in order)
        {
            if (!session.Progress.Party.Slots.Contains(id) || session.Progress.Party.Find(id) is not { } learner)
            {
                continue;
            }
            if (learner.Learning(session.Catalog, ability) is { Required: > 0, Mastered: false })
            {
                if (member.CharacterId == id)
                {
                    return rebirthRing;
                }
                break;
            }
        }
        return member.CharacterId switch
        {
            0 => 194,
            1 => 226,
            3 => 210,
            6 => 221,
            _ => 255
        };
    }

    private static (int Slot, int Item)? EquipmentUpgrade(Ff9Session session, PartyMember member, int index, int scenario)
    {
        PartyMenu gear = new() { Action = PartyAction.Equipment, Character = index };
        if (session.State.Map == 1017 && scenario == 4660)
        {
            // Supply the unarmoured party member before the group splits up in town.
            gear.Slot = 3;
            return member.Equipment[gear.Slot] == 255 && gear.Choices(session.Catalog, session.Progress).Contains(149) ? (gear.Slot, 149) : null;
        }
        if (scenario is 4510 or >= 5670 and <= 5690 or 5510 or 6130 or 6170 or 9605 or 9615 or 9700 or 9750 or 9825 or 9950 or >= 10500 and <= 10700 or 10950 or 10960 or 11100 or 11615 or 11645 or 11690 or 11700 or 11765)
        {
            ReadOnlySpan<int> outfit = (scenario, member.CharacterId) switch
            {
                (11765, 0 or 1) => [255, 128, 255, 255, TrainingAccessory(session, member)],
                (11765, 3) => [27, 145, 108, 187, TrainingAccessory(session, member)],
                (11765, 6) => [255, 130, 92, 255, TrainingAccessory(session, member)],
                (11765, _) => [],
                (11700, 0) => [255, 131, 96, GaiaGear],
                (11700, 1) => [255, 255, 92, GaiaGear],
                (11700, 5) => [255, 255, 255, 154],
                (11700, 3) => [255, 255, 255, 182],
                (11700, _) => [],
                (11690, 0) => [255, 131, 90],
                (11690, 1) => [255, 130, 90],
                (11645, 0) => [255, 129, 255, 155],
                (11645, 1) => [255, 255, 255, 157],
                (11645, 3) => [255, 255, 255, 177],
                (11645, _) => [],
                (11615, 0) => [255, 131, 96],
                (11615, 1) => [255, 255, 92, 155],
                (11615, 3) => [255, 255, 255, 182],
                (11615, _) => [],
                // Keep Gaia Gear's physical defence, halve Tidal Wave with the armlet.
                (11100, 0) => [255, 255, 90],
                // Eiko's Ribbon already absorbs water. Transfer her armlet
                // to Zidane and reinforce her physical defence.
                (11100, 6) when member.Equipment[4] == 221 => [255, 255, 92, 154],
                (11100, _) => [],
                (10960, 0) => [6, 129, 255, GaiaGear, 210],
                (10960, 1) => [76, 129],
                (10960, 3) => [255, 255, 255, 177],
                (10960, 6) => [255, 255, 255, 255, 221],
                (10960, _) => [],
                (10950, 0) => [6, session.Progress.ItemCount(131) > 0 || member.Equipment[1] == 131 ? 131 : 130, 255, GaiaGear, 210],
                (10950, _) => [],
                // The Earth Guardian also casts single-target elemental spells.
                (10670, 0) => [5, 255, 255, GaiaGear, 221],
                (10670, 5) => [255, 255, 255, GaiaGear, 206],
                (>= 10600 and <= 10670, 0) => [5, 255, 255, GaiaGear],
                (>= 10600 and <= 10670, 5) => [255, 255, 255, GaiaGear],
                (>= 10600 and <= 10700, 0) => [5],
                (>= 10600 and <= 10700, 3) => [22],
                (>= 10600 and <= 10700, _) => [],
                // Reverse Attack rewards low weapon power. Keep the casters' spells.
                (>= 10500 and <= 10590, 0) => [1],
                (10520, 6) => [255, 255, 255, 255, 221],
                (>= 10500 and <= 10590, 3) => [16],
                (>= 10500 and <= 10590, _) => [],
                (9950, 0) => [5],
                (9950, 1) => [76],
                (9950, 2) => [53, 255, 255, 255, 234],
                (9950, 3) => [255, 255, 102],
                (9950, _) => [],
                // The palace guardian uses elemental magic against the reserve party.
                (9825, 1) => [255, 126, 96, 255, 199],
                (9825, 4) => [255, 136, 107, 183, 207],
                (9825, 5) => [255, 126, 95, 154, 206],
                (9825, 7) => [255, 118, 96, 151, 199],
                (9825, 2) => [255, 118, 90, 157],
                (9825, _) => [],
                (9750, 0) when member.Equipment[0] is 1 or 2 => [session.Progress.ItemCount(9) > 0 ? 9 : 4],
                (9750, _) => [],
                (9700, 0) => [255, 125, 255, 159],
                (9700, 1) => [75, 125],
                (9700, 3) => [22, 141, 106, 182],
                (9700, 6) => [66, 125],
                (9700, 7) => [255, 125],
                (9700, _) => [],
                (4510, 2) => [255, 112, 88, 255, 206],
                (4510, 3) => [255, 255, 102, 255, 194],
                (4510, _) => [],
                // The old daggers grant Flee. Keep them on during long
                // crossings, then change weapons before the next boss.
                (5510 or 6130 or 6170 or 9605 or 9615, 0) when !member.Abilities.Contains(101) => [session.Progress.ItemCount(2) > 0 ? 2 : 1],
                (5510 or 6130 or 6170 or 9605 or 9615, _) => [],
                // Vivi keeps Blizzara from the hat while learning Thundara.
                // Keep the robe which teaches Garnet Cure.
                (_, 1) => [73, 117, 92, 154],
                (_, 2) => [255, 118, 92],
                (_, 0 or 5) => [255, 118, 92, 154],
                _ => []
            };
            for (int slot = 0; slot < outfit.Length; slot++)
            {
                int item = outfit[slot];
                gear.Slot = slot;
                if (item != 255 && member.Equipment[slot] != item && session.Progress.ItemCount(item) > 0 && gear.Choices(session.Catalog, session.Progress).Contains(item))
                {
                    return (slot, item);
                }
            }
            return null;
        }
        if (scenario == 6890)
        {
            gear.Slot = 3;
            return member.Equipment[gear.Slot] != 157 && gear.Choices(session.Catalog, session.Progress).Contains(157) ? (gear.Slot, 157) : null;
        }
        if (scenario == 8000 && member.CharacterId == 3)
        {
            // Steiner faces consecutive waves without a chance to reopen the menu.
            gear.Slot = 4;
            return member.Equipment[4] != 208 && gear.Choices(session.Catalog, session.Progress).Contains(208) ? (4, 208) : null;
        }
        if (scenario == 6810 && member.CharacterId == 0)
        {
            // The Bandana grants Man Eater for the duel.
            int hat = member.Equipment[1] == 118 || session.Progress.ItemCount(118) > 0 ? 118 : 116;
            ReadOnlySpan<int> outfit = [255, hat, 255, 255, 194];
            for (int slot = 1; slot < outfit.Length; slot++)
            {
                int item = outfit[slot];
                gear.Slot = slot;
                if (item != 255 && member.Equipment[slot] != item && session.Progress.ItemCount(item) > 0 && gear.Choices(session.Catalog, session.Progress).Contains(item))
                {
                    return (slot, item);
                }
            }
            gear.Slot = 0;
        }
        if (member.CharacterId is 0 or 3 || scenario == 4888)
        {
            int weapon = BetterWeapon(session, member, gear.Choices(session.Catalog, session.Progress));
            if (weapon >= 0)
            {
                return (0, weapon);
            }
        }
        if (scenario is >= 3700 and <= 3730)
        {
            // Water protection for the grotto. The marsh recruit joins after shopping.
            ReadOnlySpan<int> armour = [116, 90, 151];
            for (int slot = 1; slot <= armour.Length; slot++)
            {
                int item = armour[slot - 1];
                gear.Slot = slot;
                if (session.Progress.ItemCount(item) > 0 && gear.Choices(session.Catalog, session.Progress).Contains(item))
                {
                    return (slot, item);
                }
            }
        }
        return null;
    }

    private static SupportAbility? SupportUpgrade(PartyCatalog catalog, PartyMember member, int scenario, bool returnMagic = false)
    {
        // Return Magic can send Meteor back at Deathguise after Kraken.
        if (returnMagic && member.CharacterId == 1 && !member.HasSupport(SupportAbility.ReturnMagic) &&
            member.Abilities.Contains(catalog.Abilities.Length + (int)SupportAbility.ReturnMagic) &&
            member.Capacity >= catalog.Support[(int)SupportAbility.ReturnMagic].Cost)
        {
            return SupportAbility.ReturnMagic;
        }
        // Reflected water magic heals Kraken.
        if (scenario == 11690 && member.HasSupport(SupportAbility.ReturnMagic))
        {
            return SupportAbility.ReturnMagic;
        }
        // There are no more AP rewards after Deathguise. Trade the AP bonus
        // for faster Trance on Eiko.
        if (scenario == 11770 && member.CharacterId == 6 && member.HasSupport(SupportAbility.AbilityUp))
        {
            return SupportAbility.AbilityUp;
        }
        if (scenario == 11765)
        {
            if (member.HasSupport(SupportAbility.ManEater))
            {
                return SupportAbility.ManEater;
            }
            // Trade Auto-Potion for Regen as soon as the freed stones
            // cover it. This also keeps Heat from triggering an item turn.
            bool canSwitch = member.Abilities.Contains(catalog.Abilities.Length + (int)SupportAbility.AutoRegen) && member.CharacterId is 0 or 1 or 3 &&
                member.Capacity + catalog.Support[(int)SupportAbility.AutoPotion].Cost >= catalog.Support[(int)SupportAbility.AutoRegen].Cost;
            if (member.HasSupport(SupportAbility.AutoPotion) && (member.HasSupport(SupportAbility.AutoRegen) || canSwitch))
            {
                return SupportAbility.AutoPotion;
            }
        }
        if (scenario == 10670)
        {
            // Reserve enough stones for High Tide and Distract against the Earth Guardian.
            ReadOnlySpan<SupportAbility> unused = [SupportAbility.AutoPotion, SupportAbility.Insomniac, SupportAbility.Antibody, SupportAbility.Locomotion, SupportAbility.ClearHeaded];
            foreach (SupportAbility ability in unused)
            {
                if (member.HasSupport(ability))
                {
                    return ability;
                }
            }
        }
        if (scenario == 9750 && member.HasSupport(SupportAbility.ManEater))
        {
            return SupportAbility.ManEater;
        }
        ReadOnlySpan<SupportAbility> priorities = (scenario, member.CharacterId) switch
        {
            (11770, 6) => [SupportAbility.HighTide],
            (11770, _) => [],
            (11765, 0 or 1) when member.HasSupport(SupportAbility.AutoRegen) => [SupportAbility.AutoLife, SupportAbility.BirdKiller, SupportAbility.HighTide],
            (11765, 0 or 1) => [SupportAbility.AutoLife, SupportAbility.AutoRegen, SupportAbility.BirdKiller, SupportAbility.AutoPotion, SupportAbility.HighTide],
            (11765, 3) => [SupportAbility.AutoLife, SupportAbility.AutoRegen, SupportAbility.Hp20],
            (11765, 6) => [SupportAbility.AutoLife, SupportAbility.AbilityUp],
            (11700, 4) => [SupportAbility.AutoFloat, SupportAbility.Antibody, SupportAbility.Counter],
            (11700, _) => [SupportAbility.Antibody, SupportAbility.Locomotion, SupportAbility.Hp20],
            (11765, _) => [],
            (11615 or 11690, 0) => [SupportAbility.Hp20],
            (11615 or 11690, _) => [],
            (11100, 1) => [SupportAbility.ReturnMagic],
            (11100, _) => [],
            (10960, 0) => [SupportAbility.Distract, SupportAbility.ManEater, SupportAbility.HighTide, SupportAbility.Locomotion],
            (10960, 1) => [SupportAbility.AutoPotion, SupportAbility.Locomotion],
            (10960, 3) => [SupportAbility.BirdKiller, SupportAbility.AutoLife],
            (10960, 6) => [SupportAbility.AutoRegen, SupportAbility.Locomotion],
            (10960, _) => [],
            (10950, 0) => [SupportAbility.Hp20, SupportAbility.Distract, SupportAbility.HighTide, SupportAbility.Antibody, SupportAbility.AutoPotion],
            (10950, _) => [],
            (10850, _) => [SupportAbility.Antibody],
            (10670, 0) => [SupportAbility.HighTide, SupportAbility.Distract],
            (10670, 5) => [SupportAbility.HighTide],
            (5900, 0) => [SupportAbility.ManEater],
            (5900, 1) => [SupportAbility.AutoPotion],
            (5900, _) => [],
            (9950, 0) => [SupportAbility.Antibody, SupportAbility.AutoPotion, SupportAbility.Hp10],
            (9950, 2 or 3) => [SupportAbility.Antibody],
            (9950, _) => [],
            (9835, _) => [SupportAbility.Locomotion, SupportAbility.Insomniac],
            (9825, 4) => [SupportAbility.HighTide, SupportAbility.RestoreHp, SupportAbility.Antibody],
            (9825, 5) => [SupportAbility.HighTide, SupportAbility.Antibody],
            (9825, 7) => [SupportAbility.Locomotion, SupportAbility.Counter],
            (9825, _) => [SupportAbility.Locomotion, SupportAbility.Antibody],
            (9750, 0) => [SupportAbility.ClearHeaded, SupportAbility.AutoPotion],
            (9750, 3) => [SupportAbility.ClearHeaded, SupportAbility.BirdKiller, SupportAbility.AutoLife],
            (9750, 6) => [SupportAbility.ClearHeaded, SupportAbility.AutoRegen],
            (9750, 7) => [SupportAbility.ClearHeaded, SupportAbility.BirdKiller],
            (9750, _) => [SupportAbility.ClearHeaded],
            (4510, _) => [SupportAbility.Antibody, SupportAbility.Insomniac, SupportAbility.Hp10],
            (_, 3) => [SupportAbility.AutoLife],
            _ => [SupportAbility.ManEater, SupportAbility.AutoPotion, SupportAbility.Hp10]
        };
        foreach (SupportAbility ability in priorities)
        {
            int id = (int)ability;
            if (!member.HasSupport(ability) && member.Abilities.Contains(catalog.Abilities.Length + id) && member.Capacity >= catalog.Support[id].Cost)
            {
                return ability;
            }
        }
        return null;
    }

    private static bool NeedsHealing(PartyMember member)
    {
        return member.Hp * 10 < member.MaxHp * 9;
    }

    private static int RecoveryItem(Ff9Session session, PartyMember member, bool restoreMagic)
    {
        PartyCatalog catalog = session.Catalog;
        int blocking = member.Status & (int)(BattleCondition.Petrify | BattleCondition.Zombie);
        int ailments = blocking | member.Status & (int)(BattleCondition.Trouble | BattleCondition.Venom);
        if (session.State.Map == 2604)
        {
            ailments |= member.Status & (int)BattleCondition.Virus;
        }
        if ((member.Status & (int)BattleCondition.Silence) != 0 && member.Abilities.Any(id => (uint)id < catalog.Abilities.Length && catalog.Abilities[id].Program is 9 or 10))
        {
            ailments |= (int)BattleCondition.Silence;
        }
        if (ailments != 0)
        {
            // Silence prevents casting, but does not prevent ordinary item recovery.
            int first = catalog.Items.Length - catalog.ItemEffects.Length;
            for (int i = 0; i < catalog.ItemEffects.Length; i++)
            {
                ItemEffect effect = catalog.ItemEffects[i];
                int id = first + i;
                if (effect.Program is 62 or 73 && (effect.Status & ailments) != 0 && (catalog.Items[id].Type & 1) != 0 && session.Progress.ItemCount(id) > 0)
                {
                    return id;
                }
            }
            if (blocking != 0)
            {
                return -1;
            }
        }
        if (restoreMagic)
        {
            return Ether;
        }
        if (member.Hp == 0)
        {
            return PhoenixDown;
        }
        if (session.Progress.ItemCount(Potion) != 0)
        {
            return NeedsHealing(member) ? Potion : -1;
        }
        return member.Hp * 4 < member.MaxHp * 3 ? HiPotion : -1;
    }

    private static int CureInput(Ff9Session session, bool revive = false)
    {
        if (session.FieldMagicSealed)
        {
            return 0;
        }
        PartyMember[] members = PartyMenu.Members(session.Progress);
        int ability = revive ? 5 : 1;
        BattleAttack spell = session.Catalog.Abilities[ability];
        int caster = Array.FindIndex(members, member => member.Abilities.Contains(ability) && FieldMagic.CanCast(member, spell, session.HighSpellCost));
        bool CanHeal(PartyMember member) => NeedsHealing(member) && FieldMagic.CanTarget(session.Catalog, spell, member);
        int target = Array.FindIndex(members, CanHeal);
        if (caster < 0 || target < 0 || spell.Program != (revive ? 13 : 10))
        {
            return 0;
        }
        PartyMenu? menu = session.State.Menu;
        if (menu == null)
        {
            return Ff9Session.MenuButton;
        }
        if (menu.Page == PartyPage.Main)
        {
            return menu.Action is PartyAction.Magic or PartyAction.Support ? Ff9Session.ConfirmButton : 0x40;
        }
        if (menu.Page == PartyPage.Character && menu.Action is PartyAction.Magic or PartyAction.Support)
        {
            return menu.Character == caster ? Ff9Session.ConfirmButton : 0x40;
        }
        if (menu.Page == PartyPage.Ability && menu.Character == caster)
        {
            return menu.Action == PartyAction.Magic ? Ff9Session.ConfirmButton : 0x20;
        }
        if (menu.Action == PartyAction.Magic)
        {
            if (menu.Character == caster)
            {
                int selected = menu.Choices(session.Catalog, session.Progress)[menu.Cursor];
                if (menu.Page == PartyPage.Magic)
                {
                    return selected == ability ? Ff9Session.ConfirmButton : 0x20;
                }
                if (menu.Page == PartyPage.MagicTarget && selected == ability)
                {
                    bool split = FieldMagic.CanSplit(spell) && members.Count(CanHeal) > 2;
                    if (menu.AllTargets != split)
                    {
                        return Ff9Session.SpecialButton;
                    }
                    return split || menu.Target == target ? Ff9Session.ConfirmButton : 0x40;
                }
            }
        }
        return Ff9Session.CancelButton;
    }

    internal static FieldInput? PartyInput(Ff9Session session, int scenario)
    {
        FieldState field = session.State;
        FieldInput Press(int button) => (field.LastButtons & button) == 0 ? new FieldInput(button) : default;
        PartyMenu? menu = field.Menu;
        if (menu == null && ((field.InputMasks[0] & Ff9Session.MenuButton) != 0 || !field.MenuEnabled || !field.UserControl || field.MovementMasked || field.WalkingToExit || field.ReturningFromBattle))
        {
            return null;
        }
        // Revive fallen party members before resting at Cleyra or after Deathguise
        // so they benefit from the Tent. Save ordinary healing supplies for battle.
        bool camping = (field.Map, scenario) is (1109, 4980) or (2925 or 2926, 11770) && NeedsTent(session);
        // Use Life before the party reaches the magic seal. The field menu
        // remains available even when Phoenix Downs have run out.
        if (scenario is 9605 or 9615 or 9700 or 9750 && CureInput(session, true) is > 0 and var life)
        {
            return Press(life);
        }
        // Rest points restore MP, so spend it before drawing down supplies.
        if ((scenario == 11765 && field.Map is >= 2901 and <= 2926 || scenario is 10850 or 9605 or 9615 or 9700 or 9750) && CureInput(session) is > 0 and var restCure)
        {
            return Press(restCure);
        }
        if (scenario >= 3700)
        {
            GameProgress progress = session.Progress;
            PartyMember[] members = PartyMenu.Members(progress);
            for (int i = 0; i < members.Length; i++)
            {
                PartyMember member = members[i];
                if (camping && member.Hp > 0)
                {
                    continue;
                }
                bool caster = (field.Map, scenario, member.CharacterId) is (1017, 4660, 1) or (_, 4910, 1) or (1202, 5075, 1) or (1201, 5160, 1 or 2) or (_, 5510, 2) or (1414 or 1425, 5900, 1) or (1463, 6170, 1 or 2) or (1554, 6300 or 6305, 1) or (2050, 8000, 11) or (9005, 9605 or 9615, 1) or (_, 9825, 1 or 2) or (2361, 9950, 1 or 3) or (2503 or 2504 or 2505 or 2506 or 2507 or 2508, 10540, 1 or 3 or 6) or (2714, 10980, 3) or (2901, 11615, 1 or 6) or (2904, 11615, 0 or 3) or (2919, 11720, 6);
                bool restoreMagic = caster && member.Hp > 0 && member.Mp * 2 < member.MaxMp && progress.ItemCount(Ether) > 0;
                bool restoreCaster = (field.Map, scenario, member.CharacterId) is (2904, 11615, 1) or (2908, 11645 or 11650, 1 or 6) or (2915, 11690, 1 or 6) or (2919, 11720, 1) && member.Hp > 0 && member.Mp * 4 < member.MaxMp * 3 && progress.ItemCount(Elixir) > 0;
                int item = restoreCaster ? Elixir : RecoveryItem(session, member, restoreMagic);
                if (item < 0 || progress.ItemCount(item) == 0)
                {
                    continue;
                }

                if (menu == null)
                {
                    return Press(Ff9Session.MenuButton);
                }
                if (menu.Page == PartyPage.Main)
                {
                    return Press(menu.Action == PartyAction.Item ? Ff9Session.ConfirmButton : 0x40);
                }
                if (menu.Page == PartyPage.ItemCommands)
                {
                    return Press(menu.Subcommand == 0 ? Ff9Session.ConfirmButton : 0x20);
                }
                if (menu.Page is PartyPage.Inventory or PartyPage.Target)
                {
                    int selected = menu.Choices(session.Catalog, progress)[menu.Cursor];
                    if (menu.Page == PartyPage.Inventory)
                    {
                        return Press(selected == item ? Ff9Session.ConfirmButton : 0x20);
                    }
                    if (menu.Page == PartyPage.Target && selected == item)
                    {
                        return Press(menu.Character == i ? Ff9Session.ConfirmButton : 0x40);
                    }
                }
                break;
            }
        }
        // Use the armour found while lighting the palace candles as soon
        // as possible. Blaster can stop an unprotected party on the way.
        bool palace = scenario == 9825;
        bool lowHealth = scenario >= 5200 && session.Progress.ItemCount(Potion) == 0 && session.Progress.ItemCount(HiPotion) == 0 &&
            PartyMenu.Members(session.Progress).Any(member => member.Hp > 0 && member.Hp * 2 <= member.MaxHp);
        if (!camping && (lowHealth || palace || field.Map == 1463 && scenario == 6170 || field.Map == 9003 && scenario == 9910 || scenario is >= 10540 and <= 10590 or >= 11615 and < 11780) && CureInput(session) is > 0 and var cureButton)
        {
            return Press(cureButton);
        }
        bool fireGuardian = field.Map == 2904 && scenario == 11615;
        bool waterGuardian = field.Map == 2915 && scenario == 11690;
        bool crystalWorld = field.Map is 2909 or 2916 && scenario == 11765;
        if (crystalWorld || field.Map == 2916 && scenario == 11700 || waterGuardian || fireGuardian || palace || scenario is 11645 or >= 2610 and < 2940 or >= 3700 and <= 3730 or 4510 or 4888 or 5075 or 5510 or >= 5670 and <= 5690 or 6130 or 6170 or 6208 or 6810 or 6890 or 8000 or 9605 or 9615 or 9700 or 9750 or 9950 or >= 10500 and <= 10700 or 10950 or 10960 or 11100 || field.Map == 1017 && scenario == 4660)
        {
            GameProgress progress = session.Progress;
            PartyMember[] members = PartyMenu.Members(progress);
            for (int i = 0; i < members.Length; i++)
            {
                PartyMember member = members[i];
                if (member.IsGuest || EquipmentUpgrade(session, member, i, scenario) is not { } target)
                {
                    continue;
                }
                if (menu == null)
                {
                    return Press(Ff9Session.MenuButton);
                }
                if (menu.Page == PartyPage.Main)
                {
                    return Press(menu.Action == PartyAction.Equipment ? Ff9Session.ConfirmButton : 0x40);
                }
                if (menu.Action == PartyAction.Equipment)
                {
                    if (menu.Page == PartyPage.Character)
                    {
                        return Press(menu.Character == i ? Ff9Session.ConfirmButton : 0x40);
                    }
                    if (menu.Character == i && menu.Page == PartyPage.EquipCommands)
                    {
                        return Press(menu.Subcommand == 0 ? Ff9Session.ConfirmButton : 0x20);
                    }
                    if (menu.Character == i && menu.Page == PartyPage.Gear && menu.Subcommand == 0)
                    {
                        return Press(menu.Slot == target.Slot ? Ff9Session.ConfirmButton : 0x40);
                    }
                    if (menu.Character == i && menu.Slot == target.Slot && menu.Page == PartyPage.Equipment)
                    {
                        int selected = menu.Choices(session.Catalog, progress)[menu.Cursor];
                        return Press(selected == target.Item ? Ff9Session.ConfirmButton : 0x40);
                    }
                }
                break;
            }
        }
        bool lowerShaft = field.Map == 2361 && scenario == 9950 && (session.Machine.Globals[0x196] & 2) != 0;
        bool airship = field.Map == 2750 && scenario == 11100 && !ChangeCrew(session.Progress.Party);
        bool beforeGauntlet = field.Map == 2714 && scenario == 10980 || field.Map == 1209 && scenario == 5030;
        bool earthGuardian = field.Map == 2916 && scenario == 11700 && !ChangingEquipment(session.Progress);
        bool finalGuardian = field.Map == 2926 && scenario == 11765;
        bool finalParty = field.Map == 2926 && scenario == 11770 && !camping;
        if (finalParty || finalGuardian || beforeGauntlet || earthGuardian || crystalWorld || waterGuardian || fireGuardian || airship || lowerShaft || palace || scenario is 4510 or 5900 or 6810 or 8000 or 9605 or 9615 or 9750 or 9835 or 10670 or 10850 or 10950 or 10960)
        {
            PartyMember[] members = PartyMenu.Members(session.Progress);
            // Put physical attackers up front before Oeilvert seals magic.
            int index = scenario switch
            {
                6810 => Array.FindIndex(members, member => member.CharacterId == 0),
                8000 => Array.FindIndex(members, member => member.CharacterId == 3),
                11700 => Array.FindIndex(members, member => member.CharacterId is 0 or 3 && member.Row == 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                11690 or 11765 => Array.FindIndex(members, member => (finalGuardian || crystalWorld) && member.Row != 0 || SupportUpgrade(session.Catalog, member, scenario, finalGuardian).HasValue),
                11615 => Array.FindIndex(members, member => member.CharacterId == 0 && (member.Row != 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue)),
                // The next three battles have no access to the field menu.
                // Keep the entire party in the back against physical sweeps.
                5030 or 10980 => Array.FindIndex(members, member => member.Row != 0),
                11100 or 11770 => Array.FindIndex(members, member => member.Row != 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                9950 => Array.FindIndex(members, member => member.CharacterId == 2 && member.Row != 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                9825 => Array.FindIndex(members, member => member.Row == 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                9750 => Array.FindIndex(members, member => member.Row != 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                4510 or 5900 or 9835 or 10670 or 10850 or 10950 or 10960 => Array.FindIndex(members, member => SupportUpgrade(session.Catalog, member, scenario).HasValue),
                _ => Array.FindIndex(members, member => member.CharacterId is 0 or 3 && member.Row == 0)
            };
            if (index >= 0)
            {
                PartyMember member = members[index];
                SupportAbility? support = scenario is 5030 or 9605 or 9615 or 10980 ? null : SupportUpgrade(session.Catalog, member, scenario, finalGuardian);
                bool changeRow = scenario switch
                {
                    4510 or 5900 or 9835 or 10670 or 10850 or 10950 or 10960 => false,
                    9605 or 9615 or 9825 => member.Row == 0,
                    11700 => member.CharacterId is 0 or 3 && member.Row == 0,
                    11690 or 11765 => (finalGuardian || crystalWorld) && member.Row != 0,
                    11615 => member.Row != 0,
                    11100 => member.Row != 0,
                    9950 => member.CharacterId == 2 && member.Row != 0,
                    _ => member.Row != 0
                };
                if (changeRow || support.HasValue)
                {
                    if (menu == null)
                    {
                        return Press(Ff9Session.MenuButton);
                    }
                    bool selectedAction = changeRow ? menu.Action == PartyAction.Row : menu.Action is PartyAction.Support or PartyAction.Magic;
                    if (menu.Page == PartyPage.Main)
                    {
                        return Press(selectedAction ? Ff9Session.ConfirmButton : 0x40);
                    }
                    if (selectedAction)
                    {
                        if (menu.Page == PartyPage.Character)
                        {
                            return Press(session.Progress.Party.Slots[menu.SelectedSlot(session.Progress)] == member.Slot ? Ff9Session.ConfirmButton : 0x40);
                        }
                        if (menu.Page == PartyPage.Order && session.Progress.Party.Slots[menu.SelectedSlot(session.Progress)] == member.Slot)
                        {
                            return Press(session.Progress.Party.Slots[menu.Target] == member.Slot ? Ff9Session.ConfirmButton : 0x40);
                        }
                        if (menu.Page == PartyPage.Ability && menu.Character == index)
                        {
                            return Press(menu.Action == PartyAction.Support ? Ff9Session.ConfirmButton : 0x20);
                        }
                        if (menu.Page == PartyPage.Support && menu.Character == index)
                        {
                            int selected = menu.Choices(session.Catalog, session.Progress)[menu.Cursor];
                            return Press((SupportAbility)selected == support ? Ff9Session.ConfirmButton : 0x20);
                        }
                    }
                }
            }
        }
        return menu == null ? null : Press(Ff9Session.CancelButton);
    }
}
