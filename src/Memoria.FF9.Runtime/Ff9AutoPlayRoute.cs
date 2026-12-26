using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

/// <summary>Story objectives identify field interactions. Only the player controller can approach and activate them.</summary>
internal static class Ff9AutoPlayRoute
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

    private static bool ChangingEquipment(GameProgress progress)
    {
        return BorrowGaiaGear(progress) || progress.Party.Slots.Contains(5);
    }

    internal static int SelectParty(Ff9Session session, PartySelection selection)
    {
        if (session.State.Map is 2209 or 2706 or 2750 or 2856 or 2916 && selection.Required == PartySelection.PartySize)
        {
            // Bring a second physical attacker to Oeilvert, where magic is sealed.
            // Regroup for Pandemonium and the flight to the Iifa Tree.
            ReadOnlySpan<int> party = session.State.Map switch
            {
                2916 when BorrowGaiaGear(session.Progress) => [0, 6, 5, 1],
                2750 or 2916 => AirshipParty,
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

                int destination = selection.Picked.HasValue ? target : source;
                if (selection.Cursor / PartySelection.PartySize != destination / PartySelection.PartySize)
                {
                    return 0x20;
                }
                return selection.Cursor == destination ? Ff9Session.ConfirmButton : 0x40;
            }
        }
        return selection.NextButton(session.Progress.Party);
    }

    internal static FieldInput BattleInput(Ff9Session session, Ff9Battle battle)
    {
        BattleSceneFlags flags = battle.Resources.Scene.Flags;
        // In reversed arenas the party carries its weakest weapons.
        // Avoid drawn-out optional battles, especially during a solo search.
        if (!session.RandomEncounter || flags.HasFlag(BattleSceneFlags.NoEscape))
        {
            return battle.AutoPlayInput();
        }
        bool saveSupplies = session.State.Map is >= 2901 and <= 2926 || flags.HasFlag(BattleSceneFlags.ReverseAttack);
        // Keep enough revivals to recover the party. A long optional fight
        // against several healthy targets can otherwise exhaust the stock.
        if (!saveSupplies && session.Progress.ItemCount(PhoenixDown) < battle.Units.Count(unit => unit.IsPlayer && unit.Active))
        {
            int partyHp = battle.Units.Where(unit => unit.IsPlayer && unit.Active).Sum(unit => unit.MaxHp);
            BattleUnit[] opponents = battle.Units.Where(unit => !unit.IsPlayer && unit.Active && unit.Alive && unit.Targetable).ToArray();
            saveSupplies = opponents.Length > 1 && opponents.Sum(unit => unit.Hp) > partyHp * 3;
        }
        if (!saveSupplies)
        {
            return battle.AutoPlayInput();
        }

        // Save supplies for the guardians. Hold both shoulder buttons and
        // choose Flee from Zidane's skill list on his first available turn.
        const int run = 0xc00;
        const int flee = 101;
        if ((battle.Frame & 1) != 0 || battle.ReadySlot is not int slot)
        {
            return new FieldInput(run);
        }
        PartyMember? actor = battle.Units.First(unit => unit.Slot == slot).Member;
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
        return new FieldInput(run | button);
    }

    internal static FieldInput? ScriptInput(Ff9Session session, int scenario)
    {
        if (session.Progress.World is { Control: 7 or 8 or 9 } && session.State.Dialogs.ContainsKey(3))
        {
            // The navigation tutorial polls Confirm directly while piloting is suspended.
            return (session.State.LastButtons & Ff9Session.ConfirmButton) == 0 ? new FieldInput(Ff9Session.ConfirmButton) : default(FieldInput);
        }
        if (session.State.Map == 2711 && session.State.Dialogs.Values.Any(dialog => dialog.TextId == 324))
        {
            // The console uses a six-position selector and polls Confirm directly.
            int setting = session.Machine.MapVariables[0x1b];
            int button = session.Machine.Globals[0x169] == 4 ? Ff9Session.CancelButton : setting == 4 ? Ff9Session.ConfirmButton : 0x10;
            return (session.State.LastButtons & button) == 0 ? new FieldInput(button) : default(FieldInput);
        }
        int id = session.Machine.ControlId;
        int? tag = session.Machine.Find(id)?.Tag;
        if (session.State.Map == 2204 && scenario == 9812 && tag is 11 or 12)
        {
            // Cid can take one step per press while the guard is facing away.
            if (tag == 12 && session.Machine.Find(3)?.Tag == 12 && session.State.Actors[3] is { } guard && guard.Animation.Clip != guard.Idle)
            {
                return default(FieldInput);
            }
            return (session.State.LastButtons & Ff9Session.ConfirmButton) == 0 ? new FieldInput(Ff9Session.ConfirmButton) : default(FieldInput);
        }
        if (session.State.Map == 2506 && scenario == 10540 && tag == 18)
        {
            if (session.State.Actors[id].Position.Y < -1800 && session.State.Bubble.HasValue)
            {
                return (session.State.LastButtons & Ff9Session.ConfirmButton) == 0 ? new FieldInput(Ff9Session.ConfirmButton) : default(FieldInput);
            }
            return new FieldInput(0x10, 0, 1);
        }
        if (session.State.Map == 1655 && scenario == 6960 && session.Machine.MapVariables[0x23] != 0)
        {
            // On the roots the script moves the scenery in response to held directions.
            return new FieldInput(0x40, 0, -1);
        }
        if (session.State.Map == 1420 && scenario == 5900 && tag == 26)
        {
            return VineInput(session, session.State.Actors[id].Position);
        }
        if (session.State.Map == 1202 && scenario is 5075 or 5100 or 5120 && tag == 15)
        {
            // Jump off at the chest platform first, then travel to the opposite stairs.
            Vector3 position = session.State.Actors[id].Position;
            if (scenario == 5100 ? position.X >= 0 : NeedsIceBrand(session) ? position.Z <= 0 : position.X <= 0)
            {
                return default(FieldInput);
            }
        }
        if (session.State.Map == 1208 && scenario == 5020 && session.Machine.MapVariables[0x30] == 1)
        {
            // The cage accepts one shift at a time. Follow the sign of the
            // script's signed 24-bit angular velocity when the next shift is ready.
            if (session.Machine.MapVariables[0x2d] != 0)
            {
                return default(FieldInput);
            }
            return (session.Machine.MapVariables[0x2a] & 128) == 0 ? new FieldInput(0x20, 1, 0) : new FieldInput(0x80, -1, 0);
        }
        if (session.State.Map == 2921 && tag == 1 && session.State.Dialogs.Count == 0)
        {
            // Fly across the void. Garland interrupts movement with his story.
            return new FieldInput(0x10, 0, 1);
        }
        if (session.State.Map == 912 && scenario == 4450 && tag == 14 && !session.State.Actors[id].Pathing)
        {
            return SupplyPurchase(session, DragonGateShop) >= 0 ? new FieldInput(0x40, 0, -1) : new FieldInput(0x10, 0, 1);
        }
        if ((session.State.Map == 767 && scenario == 3880 && session.State.Signal == 2 && session.Machine.MapVariables[0x18] == 8)
            || (session.State.Map == 1607 && scenario == 6610 && tag == 1 && session.State.Dialogs.Count == 0))
        {
            // The scene waits for a new button edge after the last line disappears.
            return (session.State.LastButtons & Ff9Session.ConfirmButton) == 0 ? new FieldInput(Ff9Session.ConfirmButton) : default(FieldInput);
        }
        if ((session.State.Map, scenario, tag) is (115, 1155, 15) or (307, 2525, 45) or (504, 2910 or 2915, 11) or (914, 4470, 31) or (1006, 4660, 12 or 13) or (1017 or 1050, 4660, 11) or (1209, 5030, 13) or (1553, 6300, 12) or (2505, 10510, 16) or (2506, 10510, 20) or (2507, 10510, 1 or 18) or (2505, 10540 or 10580, 18) or (2917, 11710 or 11765, 14) or (2918, 11720 or 11765, 1 or 14 or 15) && !session.State.Actors[id].Pathing)
        {
            return new FieldInput(0x10, 0, 1);
        }
        if ((session.State.Map, scenario, tag) is (207, 2060, 50) or (404, 2700, 13) or (916, 4442, 15) or (1100 or 1018, 4888, 11) or (1914, 7300, 34) or (2212, 9890, 18) or (2351 or 2361, 9950, 12) or (2504, 10510 or 10570, 33) or (2505, 10510 or 10570 or 10575, 18) or (2506, 10510, 17) or (2507, 10540, 17) or (2505, 10540, 17) or (2605, 10860, 17) && !session.State.Actors[id].Pathing)
        {
            return new FieldInput(0x40, 0, -1);
        }
        return null;
    }

    // The same landings and exits are used in both directions. A switch
    // change makes the return visit a new objective for the planner.
    internal static int RoutePhase(Ff9Session session)
    {
        return session.State.Map switch
        {
            >= 1400 and <= 1421 => session.Machine.Globals[0x194] & 0xf0,
            1463 => session.Machine.MapVariables[0x18],
            _ => 0
        };
    }

    private static FieldInput VineInput(Ff9Session session, Vector3 position)
    {
        // Reach switch 3 by descending first, then climbing the far right
        // vine clear of the water jets. Return to the lower landing.
        bool returning = (RoutePhase(session) & 16) != 0;
        int landing = session.Machine.MapVariables[0x42];
        if (landing == (returning ? 4 : 1))
        {
            return (session.State.LastButtons & Ff9Session.ConfirmButton) == 0 ? new FieldInput(Ff9Session.ConfirmButton) : default;
        }
        int direction;
        if (returning)
        {
            direction = position switch
            {
                { X: < 1260, Y: < -3200 } => 0x20,
                { X: > 1160, Y: > -1300 } => 0x80,
                _ => 0x40
            };
        }
        else
        {
            direction = position switch
            {
                { Y: <= -3510 } => 0x80,
                { X: < 460, Y: < -1750 } => 0x20,
                { X: < 1100, Y: < -400 } => 0x40,
                { X: < 1300, Y: >= -400 } => 0x20,
                _ => 0x10
            };
        }
        return new FieldInput(direction);
    }

    internal static FieldInput TrapCorridorInput(Ff9Session session, Vector3 position)
    {
        // Sprint along the near wall. Each blade covers five running steps.
        // Start crossing only if it will remain on the far side throughout.
        const int runStep = 60;
        const int reach = 150;
        const int steps = 2 * reach / runStep;
        byte[] variables = session.Machine.MapVariables;
        for (int i = 0; i < 3; i++)
        {
            Vector3 pivot = session.State.Actors[5 + i].Position;
            float distance = pivot.X - position.X;
            if (distance is >= reach and < reach + runStep)
            {
                int phase = variables[0x2b + i];
                int rate = variables[0x26 + i];
                if (phase < 160 || phase + steps * rate > 224)
                {
                    return default;
                }
            }
        }
        return new FieldInput(Ff9Session.CancelButton, 1, position.Z < 227 ? 1 : 0);
    }

    private const int Potion = 236;
    private const int HiPotion = 237;
    private const int Ether = 238;
    private const int Elixir = 239;
    private const int PhoenixDown = 240;
    private const int Tent = 253;
    private const int AlicePotion = 275;
    private const int StudioPotion = 276;
    private const int WeaponShop = 0;
    private const int LindblumShop = 1;
    private const int CleyraWeaponShop = 5;
    private const int OccupiedLindblumShop = 6;
    private const int VillageWeaponShop = 9;
    private const int MadainShop = 10;
    private const int OeilvertShop = 14;
    private const int EstoGazaShop = 15;
    private const int IpsenShop = 16;
    private const int BranBalShop = 18;
    private const int GaiaGear = 161;
    private const int ItemShop = 25;
    private const int DragonGateShop = 26;
    private const int CleyraItemShop = 27;
    private const int VillageItemShop = 28;
    private const int DaguerreoItemShop = 30;

    private static bool RestockBeforeMemoria(Ff9Session session)
    {
        GameProgress progress = session.Progress;
        return progress.Gil >= 3000 && (progress.ItemCount(HiPotion) < 15 || progress.ItemCount(PhoenixDown) < 15);
    }

    private static int StockTarget(int shop, int item, int field, int scenario = 0)
    {
        return (shop, item) switch
        {
            (ItemShop, Potion) => 15,
            (VillageItemShop, Potion) => 40,
            (DaguerreoItemShop, HiPotion) => scenario == 11765 ? 90 : 36,
            (DaguerreoItemShop, PhoenixDown) => scenario == 11765 ? 75 : 32,
            (DaguerreoItemShop, Tent) => scenario == 11765 ? 15 : 3,
            (MadainShop, Potion) => 70,
            (MadainShop, 157) => 4,
            (BranBalShop, PhoenixDown) => field == 2706 ? 20 : 16,
            (BranBalShop, HiPotion) => field == 2706 ? 26 : 28,
            (BranBalShop, 129) => field == 2706 ? 2 : 0,
            (BranBalShop, Tent) => field == 2706 ? 2 : 0,
            (IpsenShop, GaiaGear) => 2,
            (IpsenShop, HiPotion) => 36,
            (IpsenShop, PhoenixDown) => 15,
            (EstoGazaShop, HiPotion) => 38,
            (EstoGazaShop, PhoenixDown) => 16,
            (OeilvertShop, HiPotion) => 50,
            (OeilvertShop, PhoenixDown) => 20,
            (OeilvertShop, 125) => 3,
            (OeilvertShop, 85) => 5,
            (OeilvertShop, 242) => 5,
            (OeilvertShop, 248) => 2,
            (OeilvertShop, Tent) => 3,
            (VillageItemShop, HiPotion or PhoenixDown) => 20,
            (LindblumShop, 90 or 116) => 3,
            (OccupiedLindblumShop, 118 or 154) => 3,
            (OccupiedLindblumShop, 92) => 4,
            (DragonGateShop, Potion) => field == 912 ? 24 : 45,
            (CleyraItemShop, Potion) => field == 1104 ? 60 : 40,
            (CleyraItemShop, PhoenixDown) => 15,
            (CleyraItemShop, Tent) => field == 1054 ? 6 : 3,
            (DragonGateShop, PhoenixDown) => field == 912 ? 20 : 18,
            (DragonGateShop, Tent) => 2,
            _ => 1
        };
    }

    private static int GearPurchase(Ff9Session session, int shop)
    {
        ReadOnlySpan<int> priorities = shop switch
        {
            // Water protection for the two current light-armour users and the marsh recruit.
            LindblumShop => [90, 116, 3, 151],
            CleyraWeaponShop => [33, 72, 80],
            OccupiedLindblumShop => [73, 117, 154, 118, 92],
            VillageWeaponShop => [4],
            MadainShop => [157, Potion],
            BranBalShop => [6, 129, PhoenixDown, HiPotion, Tent],
            IpsenShop => [GaiaGear, HiPotion, PhoenixDown],
            EstoGazaShop => [76, 5, 53, PhoenixDown, HiPotion],
            // Magic is sealed inside the ruins. Protect all four party members
            // against confusion before upgrading the casters' weapons.
            OeilvertShop => [22, 141, 125, 242, 248, HiPotion, PhoenixDown, 106, 85, 182, 75, 66, 159, Tent],
            _ => []
        };
        foreach (int id in priorities)
        {
            if (session.Catalog.Shops[shop].Contains(id) && session.Catalog.Items[id].Price <= session.Progress.Gil && MissingStock(session.Progress, shop, id, session.State.Map) > 0)
            {
                return id;
            }
        }
        return -1;
    }

    private static bool VisitOeilvertShop(Ff9Session session)
    {
        // Shop on the landing by the moogle. Once on the stairs, gil or
        // supply changes in a random encounter must not send us back down.
        Vector3 position = session.State.Actors[session.Machine.ControlId].Position;
        return position.Z < -5000 && GearPurchase(session, OeilvertShop) >= 0;
    }

    private static int MissingStock(GameProgress progress, int shop, int item, int field = 0, int scenario = 0)
    {
        int equipped = shop is LindblumShop or CleyraWeaponShop or OccupiedLindblumShop or VillageWeaponShop or MadainShop or OeilvertShop or EstoGazaShop or IpsenShop or BranBalShop ? progress.Party.Members.Count(member => member.Equipment.Contains(item)) : 0;
        return StockTarget(shop, item, field, scenario) - progress.ItemCount(item) - equipped;
    }

    private static int SupplyBudget(Ff9Session session, int shop)
    {
        int budget = session.Progress.Gil;
        // The item shop precedes the weapon shop. Reserve the cost of the
        // next upgrade before stocking up on surplus potions and revivals.
        if (shop == VillageItemShop && GearPurchase(session, VillageWeaponShop) is >= 0 and var weapon)
        {
            budget -= session.Catalog.Items[weapon].Price;
        }
        return budget;
    }

    private static int SupplyPurchase(Ff9Session session, int shop, int scenario = 0)
    {
        int budget = SupplyBudget(session, shop);
        foreach (int item in session.Catalog.Shops[shop])
        {
            int target = StockTarget(shop, item, session.State.Map, scenario);
            if (target > 1 && session.Progress.ItemCount(item) < target && budget >= session.Catalog.Items[item].Price)
            {
                return item;
            }
        }
        return -1;
    }

    private static int BetterWeapon(Ff9Session session, PartyMember member, IEnumerable<int> items)
    {
        var catalog = session.Catalog;
        int mask = 0x800 >> member.CharacterId;
        int best = -1;
        int power = member.Attack;
        foreach (int id in items)
        {
            if ((uint)id < catalog.Weapons.Length && (catalog.Items[id].EquipMask & mask) != 0 && catalog.Weapons[id].Power > power)
            {
                best = id;
                power = catalog.Weapons[id].Power;
            }
        }
        return best;
    }

    private static int WeaponPurchase(Ff9Session session)
    {
        GameProgress progress = session.Progress;
        var catalog = session.Catalog;
        // The party is split up in Dali. Stock the physical attackers before they rejoin.
        foreach (int id in new[] { 0, 3 })
        {
            if (progress.Party.Find(id) is not { } member)
            {
                continue;
            }

            int item = BetterWeapon(session, member, catalog.Shops[WeaponShop].Where(i => catalog.Items[i].Price <= progress.Gil));
            if (item >= 0 && progress.ItemCount(item) == 0)
            {
                return item;
            }
        }
        return -1;
    }

    private static int TradeIn(Ff9Session session)
    {
        // Keep equipped items and unique finds. Sell older shop gear one piece
        // at a time until the dagger and supplies for the three fights are covered.
        int shortfall = -session.Progress.Gil;
        ReadOnlySpan<int> purchases = [6, 129, PhoenixDown, HiPotion, Tent];
        foreach (int id in purchases)
        {
            shortfall += Math.Max(0, MissingStock(session.Progress, BranBalShop, id, session.State.Map)) * session.Catalog.Items[id].Price;
        }
        if (shortfall > 0)
        {
            ReadOnlySpan<int> spare = session.State.Map == 2706 ? [5, 157, 125, 106] : [20, 159, 64, 75, 4, 154, 106, 157, 17, 3, 118, 116, 117, 73, 137, 178, 2, 16, 1, 70, 149, 150, 125];
            foreach (int id in spare)
            {
                // Keep one spare vest so Quina can pass Gaia Gear on later.
                int reserve = id == 154 ? 1 : 0;
                if (session.Progress.ItemCount(id) > reserve && session.Catalog.Items[id].Price > 1)
                {
                    return id;
                }
            }
        }
        return -1;
    }

    internal static FieldInput ShopInput(Ff9Session session, ShopMenu menu, int scenario)
    {
        FieldState field = session.State;
        FieldInput Press(int button) => (field.LastButtons & button) == 0 ? new FieldInput(button) : default;
        int item = (field.Map, scenario, menu.Shop) switch
        {
            (2655, 10903, BranBalShop) or (2706, 10960, BranBalShop) => GearPurchase(session, menu.Shop),
            (2803, 11615 or 11765, DaguerreoItemShop) => SupplyPurchase(session, menu.Shop, scenario),
            (2504, 10600, IpsenShop) => GearPurchase(session, menu.Shop),
            (2303, 9950, EstoGazaShop) => GearPurchase(session, menu.Shop),
            (2250, 9700, OeilvertShop) => GearPurchase(session, menu.Shop),
            (354, 2610, WeaponShop) => WeaponPurchase(session),
            (562, 3700, LindblumShop) => GearPurchase(session, LindblumShop),
            (1106, 4860, CleyraWeaponShop) => GearPurchase(session, CleyraWeaponShop),
            (1309, 5670, OccupiedLindblumShop) or (1456, 6208, VillageWeaponShop) or (1600, 6890, MadainShop) => GearPurchase(session, menu.Shop),
            (1104, 4860, CleyraItemShop) or (1307, 5670, CleyraItemShop) or (1460, 6208, VillageItemShop) => SupplyPurchase(session, menu.Shop),
            (355, 2610, ItemShop) or (602, 3700, DragonGateShop) or (912, 4450, DragonGateShop) or (1054, 4700, CleyraItemShop) => SupplyPurchase(session, menu.Shop),
            _ => -1
        };
        int sale = (field.Map, scenario, menu.Shop) is (2655, 10903, BranBalShop) or (2706, 10960, BranBalShop) ? TradeIn(session) : -1;
        if (sale >= 0)
        {
            item = sale;
        }
        if (item < 0)
        {
            return Press(Ff9Session.CancelButton);
        }

        if (menu.Selling != (sale >= 0))
        {
            return Press(menu.Quantity > 0 ? Ff9Session.CancelButton : 0x20);
        }
        ShopOffer[] offers = menu.Offers(session.Catalog, session.Progress);
        int target = Array.FindIndex(offers, offer => offer.Item == item);
        if (target < 0 || offers[target].Limit(session.Progress) == 0)
        {
            return Press(Ff9Session.CancelButton);
        }
        if (menu.Cursor != target)
        {
            return Press(menu.Quantity > 0 ? Ff9Session.CancelButton : 0x40);
        }
        int needed = sale >= 0 ? 1 : Math.Min(MissingStock(session.Progress, menu.Shop, item, field.Map, scenario), offers[target].Limit(session.Progress));
        if (menu.Shop == VillageItemShop && session.Catalog.Items[item].Price > 0)
        {
            needed = Math.Min(needed, SupplyBudget(session, menu.Shop) / session.Catalog.Items[item].Price);
        }
        if (menu.Quantity == 0 || menu.Quantity == needed)
        {
            return Press(Ff9Session.ConfirmButton);
        }
        if (menu.Quantity > needed)
        {
            return Press(0x80);
        }
        return Press(needed - menu.Quantity >= 10 ? 0x10 : 0x20);
    }

    private static (int Slot, int Item)? EquipmentUpgrade(Ff9Session session, PartyMember member, int index, int scenario)
    {
        PartyMenu gear = new() { Character = index };
        if (session.State.Map == 1017 && scenario == 4660)
        {
            // Supply the unarmoured party member before the group splits up in town.
            gear.Slot = 3;
            return member.Equipment[gear.Slot] == 255 && gear.Choices(session.Catalog, session.Progress).Contains(149) ? (gear.Slot, 149) : null;
        }
        if (scenario is 4510 or >= 5670 and <= 5690 or 9700 or 9825 or 9950 or >= 10500 and <= 10700 or 10950 or 10960 or 11615 or 11645 or 11690 or 11700)
        {
            ReadOnlySpan<int> outfit = (scenario, member.CharacterId) switch
            {
                (11700, 0 or 1) => [255, 255, 92, GaiaGear],
                (11700, 5) => [255, 255, 255, 154],
                (11700, 3) => [255, 255, 255, 182],
                (11700, _) => [],
                (11690, 0 or 1) => [255, 255, 90],
                (11690, _) => [],
                (11645, 0) => [255, 255, 255, 155],
                (11645, 1) => [255, 255, 255, 157],
                (11645, 3) => [255, 255, 255, 177],
                (11645, _) => [],
                (11615, 1) => [255, 255, 255, 155],
                (11615, 3) => [255, 255, 255, 182],
                (11615, _) => [],
                (10960, 0) => [6, 129, 255, GaiaGear, 210],
                (10960, 1) => [76, 129],
                (10960, 3) => [255, 255, 255, 177],
                (10960, 6) => [255, 255, 255, 255, 221],
                (10960, _) => [],
                (10950, 0) => [6, 130, 255, GaiaGear, 210],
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
                (9825, 4) => [255, 136, 107, 183, 207],
                (9825, 5) => [255, 126, 95, 154, 206],
                (9825, 7) => [255, 118, 96, 151, 199],
                (9825, 2) => [255, 118, 90, 157],
                (9825, _) => [],
                (9700, 0) => [255, 125, 255, 159],
                (9700, 1) => [75, 125],
                (9700, 3) => [22, 141, 106, 182],
                (9700, 6) => [66, 125],
                (9700, _) => [],
                (4510, 2) => [255, 112, 88, 255, 206],
                (4510, 3) => [255, 255, 102, 255, 194],
                (4510, _) => [],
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
            // Zidane fights alone at the Eidolon Wall.
            ReadOnlySpan<int> outfit = [255, 116, 255, 255, 194];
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

    private static SupportAbility? SupportUpgrade(PartyCatalog catalog, PartyMember member, int scenario)
    {
        // Reflected water magic heals Kraken.
        if (scenario == 11690)
        {
            return member.HasSupport(SupportAbility.ReturnMagic) ? SupportAbility.ReturnMagic : null;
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
            (11100, 1) => [SupportAbility.ReturnMagic],
            (11100, _) => [],
            (10960, 0) => [SupportAbility.Distract, SupportAbility.ManEater, SupportAbility.HighTide, SupportAbility.Locomotion],
            (10960, 1) => [SupportAbility.AutoPotion, SupportAbility.Locomotion],
            (10960, 3) => [SupportAbility.BirdKiller, SupportAbility.AutoLife],
            (10960, 6) => [SupportAbility.AutoRegen, SupportAbility.Locomotion],
            (10960, _) => [],
            (10950, 0) => [SupportAbility.Distract, SupportAbility.HighTide],
            (10950, _) => [],
            (10670, 0) => [SupportAbility.HighTide, SupportAbility.Distract],
            (10670, 5) => [SupportAbility.HighTide],
            (9950, 0) => [SupportAbility.Antibody, SupportAbility.AutoPotion, SupportAbility.Hp10],
            (9950, 2 or 3) => [SupportAbility.Antibody],
            (9950, _) => [],
            (9835, _) => [SupportAbility.Locomotion, SupportAbility.Insomniac],
            (9825, 4) => [SupportAbility.HighTide, SupportAbility.RestoreHp],
            (9825, 5) => [SupportAbility.HighTide],
            (9825, 7) => [SupportAbility.Locomotion, SupportAbility.Counter],
            (9825, _) => [SupportAbility.Locomotion],
            (9750, 0) => [SupportAbility.ClearHeaded, SupportAbility.AutoPotion],
            (9750, 3) => [SupportAbility.ClearHeaded, SupportAbility.BirdKiller, SupportAbility.AutoLife],
            (9750, 6) => [SupportAbility.ClearHeaded, SupportAbility.AutoRegen],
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

    private static int RecoveryItem(Ff9Session session, PartyMember member, bool restoreMagic)
    {
        PartyCatalog catalog = session.Catalog;
        int blocking = member.Status & (int)(BattleCondition.Petrify | BattleCondition.Zombie);
        int ailments = blocking | member.Status & (int)BattleCondition.Trouble;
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
            return member.Hp * 10 < member.MaxHp * 9 ? Potion : -1;
        }
        return member.Hp * 4 < member.MaxHp * 3 ? HiPotion : -1;
    }

    private static int CureInput(Ff9Session session)
    {
        PartyMember[] members = PartyMenu.Members(session.Progress);
        const int cure = 1;
        BattleAttack spell = session.Catalog.Abilities[cure];
        int caster = Array.FindIndex(members, member => member.Abilities.Contains(cure) && FieldMagic.CanCast(member, spell, session.HighSpellCost));
        bool NeedsHealing(PartyMember member) => member.Hp * 10 < member.MaxHp * 9 && FieldMagic.CanTarget(session.Catalog, spell, member);
        int target = Array.FindIndex(members, NeedsHealing);
        if (caster < 0 || target < 0 || spell.Program != 10)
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
            return menu.Action == PartyAction.Magic ? Ff9Session.ConfirmButton : 0x40;
        }
        if (menu.Action == PartyAction.Magic)
        {
            if (menu.Page == PartyPage.Character)
            {
                return menu.Character == caster ? Ff9Session.ConfirmButton : 0x40;
            }
            if (menu.Character == caster)
            {
                int selected = menu.Choices(session.Catalog, session.Progress)[menu.Cursor];
                if (menu.Page == PartyPage.Magic)
                {
                    return selected == cure ? Ff9Session.ConfirmButton : 0x40;
                }
                if (menu.Page == PartyPage.MagicTarget && selected == cure)
                {
                    bool split = FieldMagic.CanSplit(spell) && members.Count(NeedsHealing) > 2;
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
        if (scenario >= 3700)
        {
            GameProgress progress = session.Progress;
            PartyMember[] members = PartyMenu.Members(progress);
            for (int i = 0; i < members.Length; i++)
            {
                PartyMember member = members[i];
                bool caster = (field.Map, scenario, member.CharacterId) is (1017, 4660, 1) or (_, 4910, 1) or (1202, 5075, 1) or (1201, 5160, 1) or (1414 or 1425, 5900, 1) or (1463, 6170, 1 or 2) or (1554, 6300 or 6305, 1) or (2050, 8000, 11) or (9005, 9605 or 9615, 1) or (_, 9825, 2) or (2503 or 2504 or 2505 or 2506 or 2507 or 2508, 10540, 1 or 3 or 6) or (2901, 11615, 1 or 6) or (2904, 11615, 3) or (2919, 11720, 6);
                bool restoreMagic = caster && member.Hp > 0 && member.Mp * 2 < member.MaxMp && progress.ItemCount(Ether) > 0;
                bool restoreCaster = (field.Map, scenario, member.CharacterId) is (2915, 11690, 1 or 6) or (2919, 11720, 1) && member.Hp > 0 && member.Mp * 4 < member.MaxMp * 3 && progress.ItemCount(Elixir) > 0;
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
                if (menu.Action == PartyAction.Item)
                {
                    int selected = menu.Choices(session.Catalog, progress)[menu.Cursor];
                    if (menu.Page == PartyPage.Inventory)
                    {
                        return Press(selected == item ? Ff9Session.ConfirmButton : 0x40);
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
        if ((palace || field.Map == 1463 && scenario == 6170 || field.Map == 9003 && scenario == 9910 || scenario is >= 10540 and <= 10590 or >= 11615 and < 11780) && CureInput(session) is > 0 and var cureButton)
        {
            return Press(cureButton);
        }
        bool fireGuardian = field.Map == 2904 && scenario == 11615;
        bool waterGuardian = field.Map == 2915 && scenario == 11690;
        if (field.Map == 2916 && scenario == 11700 || waterGuardian || fireGuardian || palace || scenario is 11645 or >= 2610 and < 2940 or >= 3700 and <= 3730 or 4510 or 4888 or 5075 or >= 5670 and <= 5690 or 6208 or 6810 or 6890 or 8000 or 9700 or 9950 or >= 10500 and <= 10700 or 10950 or 10960 || field.Map == 1017 && scenario == 4660)
        {
            GameProgress progress = session.Progress;
            PartyMember[] members = PartyMenu.Members(progress);
            for (int i = 0; i < members.Length; i++)
            {
                PartyMember member = members[i];
                if (EquipmentUpgrade(session, member, i, scenario) is not { } target)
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
                    if (menu.Character == i && menu.Page == PartyPage.Gear)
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
        if (waterGuardian || fireGuardian || airship || lowerShaft || palace || scenario is 4510 or 6810 or 8000 or 9605 or 9615 or 9750 or 9835 or 10670 or 10950 or 10960)
        {
            PartyMember[] members = PartyMenu.Members(session.Progress);
            // Put physical attackers up front before Oeilvert seals magic.
            int index = scenario switch
            {
                6810 => Array.FindIndex(members, member => member.CharacterId == 0),
                8000 => Array.FindIndex(members, member => member.CharacterId == 3),
                11690 => Array.FindIndex(members, member => SupportUpgrade(session.Catalog, member, scenario).HasValue),
                11615 => Array.FindIndex(members, member => member.CharacterId == 0 && member.Row == 0),
                11100 => Array.FindIndex(members, member => member.Row != 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                9950 => Array.FindIndex(members, member => member.CharacterId == 2 && member.Row != 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                9825 => Array.FindIndex(members, member => member.Row == 0 || SupportUpgrade(session.Catalog, member, scenario).HasValue),
                4510 or 9750 or 9835 or 10670 or 10950 or 10960 => Array.FindIndex(members, member => SupportUpgrade(session.Catalog, member, scenario).HasValue),
                _ => Array.FindIndex(members, member => member.CharacterId is 0 or 3 && member.Row == 0)
            };
            if (index >= 0)
            {
                PartyMember member = members[index];
                SupportAbility? support = scenario is 9605 or 9615 or 11615 ? null : SupportUpgrade(session.Catalog, member, scenario);
                bool changeRow = scenario switch
                {
                    4510 or 9750 or 9835 or 10670 or 10950 or 10960 => false,
                    9605 or 9615 or 9825 => member.Row == 0,
                    11690 => false,
                    11615 => member.Row == 0,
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
                    PartyAction action = changeRow ? PartyAction.Row : PartyAction.Support;
                    if (menu.Page == PartyPage.Main)
                    {
                        return Press(menu.Action == action ? Ff9Session.ConfirmButton : 0x40);
                    }
                    if (menu.Action == action)
                    {
                        if (menu.Page == PartyPage.Character)
                        {
                            return Press(menu.Character == index ? Ff9Session.ConfirmButton : 0x40);
                        }
                        if (menu.Page == PartyPage.Support && menu.Character == index)
                        {
                            int selected = menu.Choices(session.Catalog, session.Progress)[menu.Cursor];
                            return Press((SupportAbility)selected == support ? Ff9Session.ConfirmButton : 0x40);
                        }
                    }
                }
            }
        }
        return menu == null ? null : Press(Ff9Session.CancelButton);
    }

    internal static FieldInput TelescopeInput(Ff9Session session, ref int band, FieldInput confirm)
    {
        if (session.State.Bubble == 1)
        {
            return confirm;
        }

        // Sweep alternating rows of the visible panorama. The field script
        // displays an exclamation mark only over a new landmark.
        const int stride = 3;
        Vector2 center = session.CameraCenter();
        int x = (band & 1) == 0 ? 412 : 100;
        int y = 100 + Math.Max(0, band) * 15;
        int dx = Math.Abs(x - center.X) <= stride / 2f ? 0 : Math.Sign(x - center.X);
        int dz = Math.Abs(y - center.Y) <= stride / 2f ? 0 : Math.Sign(center.Y - y);
        if (dx == 0 && dz == 0)
        {
            band = band == 9 ? -1 : band + 1;
        }
        int horizontal = dx > 0 ? 0x20 : dx < 0 ? 0x80 : 0;
        int vertical = dz > 0 ? 0x10 : dz < 0 ? 0x40 : 0;
        return new FieldInput(horizontal | vertical, dx, dz);
    }

    // The story choices follow discovery order. Each accepted part is
    // removed from the list. Both conclusions work after the first three.
    private static int? StoryChoice(byte[] globals, int part)
    {
        int row = 0;
        for (int i = 0; i < 5; i++)
        {
            int fragment = globals[0x10d + i * 2];
            if (fragment == part)
            {
                return row;
            }
            if (fragment > part)
            {
                row++;
            }
        }
        return null;
    }

    internal static int? Choice(Ff9Session session, int scenario, DialogState dialog, bool repeated = false)
    {
        return (session.State.Map, scenario, dialog.Owner, dialog.TextId) switch
        {
            (563, 3118, 15, 99) => 2,
            (601, 3700, 4, 91) => GearPurchase(session, LindblumShop) >= 0 ? 1 : 2,
            (601, 3700, 4, 92) or (551, 3700, 13, 101) => 2,
            (657, 3700, 17, 356) => 1,
            (1103, 4910, 15, 188) => 1,
            (1104, 4910, 23, 214) => 1,
            (1107, 4910, 15, 235) => 1,
            (1254, 5510, 8, 102 or 103 or 104) => StoryChoice(session.Machine.Globals, 104 - dialog.TextId),
            (1254, 5510, 8, 101 or 105 or 224 or 230) => 0,
            (1600, 6890, 133, _) => 0,
            (2110, 9330, 8, 109) => 1,
            (2204, 9812, 2, 251) => 2,
            (2204, 9812, 2, 262) => 3,
            (2204, 9812, 2, 252) => 1,
            (2351, 9950, 15, 239) => 1,
            (2800, 11615 or 11765, 24, 111) => 0,
            (2750, 11100 or 11615 or 11765, 1, 79) => ChangeCrew(session.Progress.Party) ? 1 : 0,
            (2712, 10980, 16, 348) or (2713, 10980, 6, 348) => 0,
            (2655, 10903, 8, 3) or (2706, 10960, 5, 3) => GearPurchase(session, BranBalShop) >= 0 ? 3 : 6,
            (2504, 10600, 15, 3) => GearPurchase(session, IpsenShop) >= 0 ? 3 : 6,
            // Think, then push once more when the same choices return.
            (2508, 10540, 8, 227) when repeated => 2,
            (2508, 10540, 8, >= 224 and <= 228) => dialog.TextId - 223,
            (2508, 10540, 8, 229) => 6,
            (2250, 9700, 4, 3) => GearPurchase(session, OeilvertShop) >= 0 ? 3 : 6,
            (2151, 9370, 2, 102 or 103) => 2,
            (2925, 11765, 4, 455) => RestockBeforeMemoria(session) ? 3 : NeedsTent(session) ? 1 : 4,
            (2925, 11765, 4, 456 or 458) => 0,
            (2916, 11700, 4, 454) => 2,
            (2905 or 2909 or 2916, _, _, 454 or 455) => NeedsTent(session) ? 1 : dialog.ChoiceCount - 1,
            (2905 or 2909 or 2916, _, _, 458) => 0,
            (1553, 6300, 7, 3) => NeedsTent(session) ? 1 : 6,
            _ => null
        };
    }

    internal static bool WatchEvent(FieldState field, int scenario)
    {
        return field.Map is 350 or 356 && scenario == 2600 && field.ActiveTimeEventIcon > 0;
    }

    internal sealed class Footpath
    {
        private sealed record Step(WorldLocation Location, float Cost, Step? Previous);

        private readonly Stack<Vector2> route = [];
        private (int X, int Z, int Tag)? destination;
        private Vector2 last;
        private int stalled;

        internal FieldInput Approach(Ff9Session session, WorldState state, int x, int z, int tag)
        {
            if (session.World == null || session.WorldPosition is not { } here)
            {
                return default;
            }

            // The input loop may sample the same world tick twice.
            // Replan after sustained obstruction or a change of destination.
            Vector2 start = new(here.Position.X, here.Position.Z);
            Vector2 goal = new Vector2(x, z) / WorldGrid.FixedPointScale;
            stalled = start == last ? stalled + 1 : 0;
            if (destination != (x, z, tag) || stalled == 3 || route.TryPeek(out var next) && Vector2.DistanceSquared(start, next) > 4)
            {
                stalled = 0;
                route.Clear();
                Search(session.World, state, here, goal, tag);
                destination = (x, z, tag);
            }
            last = start;
            while (route.TryPeek(out next) && Vector2.DistanceSquared(start, next) < 0.16f)
            {
                route.Pop();
            }
            if (route.TryPeek(out next))
            {
                return state.Steer(next.X - start.X, next.Y - start.Y);
            }
            return tag != 0 && here.EventTag == tag ? default : state.Steer(goal.X - start.X, goal.Y - start.Y);
        }

        // Include surface height when walking below bridges, and keep the
        // projected terrain of each step for the next shoreline check.
        private void Search(WorldResources world, WorldState state, WorldLocation from, Vector2 goal, int tag)
        {
            WorldMotionProfile profile = world.Controllers[state.Control];
            PriorityQueue<Step, float> pending = new();
            HashSet<(int X, int Z, int Layer)> seen = [];
            pending.Enqueue(new Step(from, 0, null), 0);
            while (pending.TryDequeue(out Step? current, out _) && seen.Count < 65536)
            {
                WorldLocation location = current.Location;
                if (!seen.Add(((int)location.Position.X, (int)location.Position.Z, location.Layer)))
                {
                    continue;
                }
                if (tag != 0 ? location.EventTag == tag : Vector2.DistanceSquared(new Vector2(location.Position.X, location.Position.Z), goal) < 4)
                {
                    for (Step? point = current; point?.Previous != null; point = point.Previous)
                    {
                        route.Push(new Vector2(point.Location.Position.X, point.Location.Position.Z));
                    }
                    return;
                }
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dz == 0)
                        {
                            continue;
                        }
                        float x = location.Position.X + dx;
                        float z = location.Position.Z + dz;
                        if (!world.TryProject(x - dx * 0.5f, z - dz * 0.5f, out WorldLocation midpoint, actorHeight: location.Position.Y) || !world.Traversable(profile, location.Terrain, midpoint.Terrain) ||
                            !world.TryProject(x, z, out WorldLocation target, actorHeight: midpoint.Position.Y) || !world.Traversable(profile, midpoint.Terrain, target.Terrain))
                        {
                            continue;
                        }
                        float cost = current.Cost + Vector3.Distance(target.Position, location.Position);
                        float estimate = Vector2.Distance(new Vector2(x, z), goal);
                        pending.Enqueue(new Step(target, cost, current), cost + estimate);
                    }
                }
            }
        }
    }

    // From Lindblum, clear the western headlands of the Mist Continent, then
    // approach the eastern beach of the Outer Continent from open water.
    private static readonly Vector2[] OuterContinentCourse =
    [
        new(862, -1107), new(849, -1112), new(821, -1112), new(777, -1064),
        new(733, -768), new(793, -700), new(1105, -448), new(1109, -416), new(1062, -357)
    ];

    private static readonly Vector2[] KieraCourse =
    [
        new(1064, -360), new(1109, -416), new(1190, -464),
        new(1247, -467), new(1274, -437), new(1273, -352)
    ];

    private static FieldInput Sail(Ff9Session session, WorldState world, ReadOnlySpan<Vector2> course)
    {
        FieldActor ship = session.State.Actors[session.Machine.ControlId];
        Vector2 position = new Vector2(ship.Position.X, ship.Position.Z) / WorldGrid.FixedPointScale;
        if (Vector2.DistanceSquared(position, course[^1]) < 144 && session.TryWorldDismount(out _))
        {
            return (session.State.LastButtons & Ff9Session.CancelButton) == 0 ? new FieldInput(Ff9Session.CancelButton) : default;
        }

        // Reacquire the nearest leg after a restore or a return from the deck.
        int target = 1;
        float nearest = float.PositiveInfinity;
        for (int i = 1; i < course.Length; i++)
        {
            Vector2 start = course[i - 1];
            Vector2 leg = course[i] - start;
            float fraction = Math.Clamp(Vector2.Dot(position - start, leg) / leg.LengthSquared(), 0, 1);
            float distance = Vector2.DistanceSquared(position, start + leg * fraction);
            if (distance < nearest)
            {
                nearest = distance;
                target = i;
            }
        }
        if (target + 1 < course.Length && Vector2.DistanceSquared(position, course[target]) < 2)
        {
            target++;
        }
        Vector2 delta = (course[target] - position) * WorldGrid.FixedPointScale;
        return world.SteerVehicle(session.World!.Controllers[world.Control], ship, delta.X, delta.Y);
    }

    internal static FieldInput WorldInput(Ff9Session session, WorldState world, int scenario, FieldInput confirm, Footpath path)
    {
        FieldState field = session.State;
        if (field.Map == 9003 && scenario == 9400 && world.Control == 7)
        {
            return field.Dialogs.ContainsKey(3) ? default : Sail(session, world, OuterContinentCourse);
        }
        Vector3 position = field.Actors[session.Machine.ControlId].Position;
        if (field.Map == 9007 && world.Control == 8 || field.Map == 9008 && world.Control == 9)
        {
            if (field.Dialogs.ContainsKey(3))
            {
                return default;
            }

            if (world.Control == 9 && scenario is 11100 or 11615 or 11765 && ChangeCrew(session.Progress.Party))
            {
                return (field.LastButtons & Ff9Session.MenuButton) == 0 ? new FieldInput(Ff9Session.MenuButton) : default;
            }

            // Ipsen needs open ground for landing. The four shrines and the portal use
            // the descent button over their airborne interaction prompts.
            bool toIpsen = scenario == 10400 || scenario == 10600 && GearPurchase(session, IpsenShop) >= 0;
            bool toDaguerreo = scenario is 11615 or 11765 && RestockBeforeMemoria(session);
            Vector2 destination = scenario switch
            {
                _ when toIpsen => new(50000, -119950),
                >= 10600 and < 10620 => new(57280, -155550),
                >= 10620 and < 10640 => new(129179, -29265),
                >= 10640 and < 10660 => new(129602, -231617),
                >= 10660 and < 10680 => new(299263, -94277),
                10700 => new(117048, -82660),
                _ when toDaguerreo => new(100865, -262400),
                11100 or 11615 or 11765 => new(196158, -81825),
                _ => default
            };
            if (destination == default)
            {
                return default;
            }

            FieldActor airship = field.Actors[session.Machine.ControlId];
            Vector2 delta = destination - new Vector2(position.X, position.Z);
            bool descend = toIpsen || toDaguerreo
                ? delta.LengthSquared() < 730 * 730 && session.TryWorldDismount(out _)
                : delta.LengthSquared() < 6000 * 6000 && field.Dialogs.ContainsKey(7);
            if (descend)
            {
                return (field.LastButtons & Ff9Session.CancelButton) == 0 ? new FieldInput(Ff9Session.CancelButton) : default;
            }
            return world.SteerVehicle(session.World!.Controllers[world.Control], airship, delta.X, delta.Y);
        }
        if ((field.Map == 9007 && scenario == 10600 && GearPurchase(session, IpsenShop) < 0 || field.Map == 9008 && scenario is 11615 or 11765 && !RestockBeforeMemoria(session)) && field.Actors.GetValueOrDefault(6) is { } airshipOnGround)
        {
            if (session.TouchingWorldActor(airshipOnGround))
            {
                return confirm;
            }
            return path.Approach(session, world, (int)airshipOnGround.Position.X, (int)airshipOnGround.Position.Z, 0);
        }
        if (field.Map == 9003 && scenario == 9450)
        {
            if (world.Control == 7)
            {
                return Sail(session, world, KieraCourse);
            }
            if (position.X < 280000 && field.Actors.GetValueOrDefault(6) is { } ship)
            {
                if (session.TouchingWorldActor(ship))
                {
                    return confirm;
                }
                return path.Approach(session, world, (int)ship.Position.X, (int)ship.Position.Z, 0);
            }
        }
        if (field.Map == 9000 && scenario == 3700 && session.Progress.Party.Contains(5) && position is { X: < 241664, Z: < -238000 })
        {
            // Walk around the southern edge of the marsh before heading north.
            return world.Steer(242176 - position.X, -243712 - position.Z);
        }
        if (field.Map == 9000 && scenario == 4600 && position.Z > -196700)
        {
            // Clear the mountains south of Burmecia before turning west.
            return world.Steer(243500 - position.X, -197500 - position.Z);
        }
        (int X, int Z, int Tag) goal = (field.Map, scenario) switch
        {
            (9000, 2411) => (306700, -203720, 0x9895),
            (9011, 2540) => (280448, -206717, 0x9989),
            (9000, 3700) when !session.Progress.Party.Contains(5) => (239319, -241340, 0x9d75),
            (9000, 5690) => (239319, -241340, 0x9d75),
            (9000, 3700) => (250880, -225024, 0x9b79),
            (9000, 3760) => (247064, -183102, 0x9679),
            (9002, 4390) => (326089, -243870, 0x9d9d),
            (9000, 4600) => (231307, -199773, 0x9871),
            (9003, 5990 or 6000 or 6212) => (231339, -90610, 0x8b71),
            (9008, 11615 or 11765) => (98048, -262144, 0xa02d),
            (9003, 6130 or 9400) => (244139, -99541, 0x8c75),
            (9003, 9450) => (313344, -64188, 0x8799),
            (9003, 9910) => (96512, -61714, 0x872d),
            (9007, 10400 or 10600) => (50094, -121344, 0x8e19),
            (9005, 9605 or 9615) => (102046, -204249, 0x9831),
            (9003, 6310 or 6795) when position.X >= 220000 => (232350, -50081, 0x8671),
            (9003, 6795) => (217906, -70356, 0x8869),
            (9003, 6890) when position.X >= 220000 && session.Progress.ItemCount(Potion) < 30 && GearPurchase(session, MadainShop) >= 0 => (232350, -50081, 0x8671),
            (9003, 6690 or 6890) when position.X >= 220000 => (226135, -60191, 0x876d),
            (9003, 6690 or 6890) => (199884, -85448, 0x8a61),
            _ => default
        };
        if (goal.Tag == 0)
        {
            return default;
        }
        if (field.Dialogs.ContainsKey(7) && session.WorldPosition?.EventTag == goal.Tag)
        {
            return confirm;
        }
        if (field.Map is 9003 or 9005 or 9007 or 9008)
        {
            return path.Approach(session, world, goal.X, goal.Z, goal.Tag);
        }
        return world.Steer(goal.X - position.X, goal.Z - position.Z);
    }

    private static bool NeedsTent(Ff9Session session)
    {
        if (session.Progress.ItemCount(Tent) == 0 || session.Progress.Party.Find(1) is not { } vivi)
        {
            return false;
        }
        // There is no chance to replenish MP between the last confrontations.
        return session.State.Map == 2925 ? vivi.Mp < vivi.MaxMp : vivi.Mp < 30;
    }

    private static bool NeedsIceBrand(Ff9Session session)
    {
        return (session.Machine.Globals[0x1c3f >> 3] & 128) == 0;
    }

    internal static bool CanConfirm(Ff9Session session, int scenario, string interaction)
    {
        // Only one of the two platforms reaches the northern alcove.
        return (session.State.Map, scenario, interaction) != (1202, 5075, "14/3") || !NeedsIceBrand(session) || session.Machine.MapVariables[0x22] == 0;
    }

    internal static bool WaitForTarget(FieldState field, int scenario, string interaction)
    {
        return (field.Map, scenario, interaction) is (657, 3700, "4/3" or "22/3") or (1202, 5075 or 5120, "14/3" or "16/3") or (1202, 5100, "15/3") or (2504, 10600, "15/3") or (2655, 10903, "8/3") or (2706, 10960, "5/3");
    }

    internal static FieldInput? FaceInteraction(FieldState field, int scenario, string interaction)
    {
        return (field.Map, scenario, interaction) switch
        {
            // The spring is usable from inside the region while facing the water.
            (253, 2280, "12/2") => new FieldInput(0, -1, 0),
            // The lift and trolley only show a prompt while facing the panel.
            (601, 3700, "5/2") or (2153, 9370, "6/2") or (2151, _, "3/2") => new FieldInput(0, 1, 0),
            (603, 3700, "7/2") or (2160, 9320, "6/2") => new FieldInput(0, -1, 0),
            _ => null
        };
    }

    private static bool VisitedObservatory(Ff9Session session) => (session.Machine.Globals[0x1c3] & 64) != 0;

    // Some switches are polled directly by the field script, without a region
    // or an actor to target. Approach the chosen point and use its visible prompt.
    internal static Vector3? PromptTarget(Ff9Session session, int scenario)
    {
        bool FlagSet(int bit) => (session.Machine.Globals[bit >> 3] & (1 << (bit & 7))) != 0;
        return (session.State.Map, scenario) switch
        {
            (2212, 9890) when !FlagSet(0xe0d) => new Vector3(1284, -1500, -678),
            (2213, 9825) when !FlagSet(0xdff) => new Vector3(-360, 0, -140),
            (2213, 9825) when !FlagSet(0xde7) => new Vector3(360, 0, -140),
            (2215, 9825) when !FlagSet(0xdfd) => new Vector3(-1800, -375, 1370),
            (2215, 9825) when !FlagSet(0xdfc) => new Vector3(-1500, -375, 2900),
            (2215, 9825) when !FlagSet(0xdfb) => new Vector3(-1030, -375, 1880),
            (2215, 9825) when !FlagSet(0xdf6) && session.State.Actors[session.Machine.ControlId].Position.X > 0 => new Vector3(1510, -375, 1800),
            (2215, 9825) when FlagSet(0xdf6) && !FlagSet(0xdfa) && session.State.Actors[session.Machine.ControlId].Position.X < 0 => new Vector3(-310, -375, 1500),
            (2215, 9825) when FlagSet(0xdfa) && !FlagSet(0xdf5) => new Vector3(760, -375, 1470),
            (2215, 9825) when FlagSet(0xdf5) && !FlagSet(0xdf7) => new Vector3(2040, -375, 2950),
            (2215, 9825) when FlagSet(0xdf7) && !FlagSet(0xdf8) => new Vector3(2320, -375, 1520),
            (2216, 9825) when !FlagSet(0xdf4) => new Vector3(2020, -1485, 3050),
            (2216, 9825) when !FlagSet(0xde5) => new Vector3(2660, -1485, 2440),
            (2217, 9825) when FlagSet(0xdf4) && !FlagSet(0xdef) => new Vector3(200, -2621, 2370),
            (2217, 9825) when session.Machine.Globals[2] == 88 && !FlagSet(0xdee) => new Vector3(30, -2625, -2920),
            (2217, 9825) when session.Machine.Globals[2] == 89 && !FlagSet(0xded) => new Vector3(-2930, -4307, -1120),
            (2217, 9825) when session.Machine.Globals[2] == 90 && !FlagSet(0xde4) => new Vector3(620, -4306, -3130),
            (2220, 9825) when !FlagSet(0xdf3) => new Vector3(-1240, 0, 2890),
            (2220, 9825) when !FlagSet(0xdf0) => new Vector3(-1300, -1537, 3360),
            (2220, 9825) when FlagSet(0xde4) && !FlagSet(0xdf1) => new Vector3(700, -757, 3780),
            (2220, 9825) when FlagSet(0xded) && FlagSet(0xde8) != FlagSet(0xdf2) => new Vector3(700, 0, 3680),
            // Light both candles to reveal each bloodstone, then leave one flame per statue.
            (2221, 9825) when !FlagSet(0xdec) => new Vector3(2580, 0, 1510),
            (2221, 9825) when FlagSet(0xdeb) == FlagSet(0xde3) => new Vector3(1720, 0, 1210),
            (2221, 9825) when !FlagSet(0xde3) => new Vector3(2180, 0, 510),
            (2221, 9825) when !FlagSet(0xdea) && session.State.Actors[session.Machine.ControlId].Position.X < 0 => new Vector3(-1380, 0, 1130),
            (2221, 9825) when FlagSet(0xdea) && FlagSet(0xde9) == FlagSet(0xde2) => new Vector3(-2120, 0, 1190),
            (2221, 9825) when FlagSet(0xdea) && !FlagSet(0xde2) => new Vector3(-2230, 0, 400),
            (2925, 11765) when RestockBeforeMemoria(session) || NeedsTent(session) => new Vector3(-436, 1330, 1831),
            (2916, 11700) when ChangingEquipment(session.Progress) => new Vector3(790, -1131, 1338),
            (2916, 11765) when NeedsTent(session) => new Vector3(790, -1131, 1338),
            (2905, 11630 or 11765) when NeedsTent(session) => new Vector3(386, 0, 589),
            (2909, 11660 or 11765) when NeedsTent(session) => new Vector3(476, -1100, 4474),
            (2222, 9825) when session.State.Actors.ContainsKey(3) && !FlagSet(0xde8) => new Vector3(-2820, 890, 2490),
            _ => null
        };
    }

    internal static Vector3? Destination(Ff9Session session, int scenario)
    {
        FieldState field = session.State;
        return (field.Map, scenario) switch
        {
            (116, 1155) => field.Actors.GetValueOrDefault(2)?.Position,
            (153, 1190) when field.Actors.ContainsKey(3) => new Vector3(-1648, -616, 242),
            (154, 1190) => new Vector3(0, -5, -4620),
            (164, 1190) => new Vector3(472, -13309, 2170),
            (552, 3700) when field.Actors[session.Machine.ControlId].Position.Z > 6000 && GearPurchase(session, LindblumShop) < 0 => new Vector3(-300, -225, 5600),
            (555, 3700) when field.Actors[session.Machine.ControlId].Position.X < 3000 && GearPurchase(session, LindblumShop) >= 0 => new Vector3(3250, -350, 4100),
            (556, 3175) => (field.Actors.GetValueOrDefault(14) ?? field.Actors.GetValueOrDefault(16))?.Position,
            (559, 3175) when field.Actors.GetValueOrDefault(21)?.Position.Z < 0 => new Vector3(300, 0, -1800),
            (567, 3175) when !field.Actors.ContainsKey(24) => field.Actors.GetValueOrDefault(19)?.Position,
            (568, 3175) when field.Actors.ContainsKey(24) => new Vector3(485, 0, -400),
            (568, 3175) => field.Actors.GetValueOrDefault(18)?.Position,
            (614, 3165 or 3700) when field.Actors.GetValueOrDefault(13)?.Position.Y < 0 => new Vector3(3300, 0, 287),
            (751, 3800) when field.Actors[session.Machine.ControlId].Position.Z < 4250 => new Vector3(-1000, 5, 4450),
            (752, 3820) when field.Actors[session.Machine.ControlId].Position.Z < 3500 => new Vector3(1750, 0, 3840),
            (759, 3880) when field.Actors[session.Machine.ControlId].Position.Y > -850 => new Vector3(1730, -919, 2500),
            (762, 3880) when field.Actors[session.Machine.ControlId].Position.Z < 0 => new Vector3(-1780, -781, 400),
            (813, 3760) => new Vector3(385, -600, -600),
            (1105, 4910) => field.Actors.GetValueOrDefault(5)?.Position,
            (1104, 4910) => field.Actors.GetValueOrDefault(12)?.Position,
            (1202, 5100) when field.Actors[session.Machine.ControlId].Position.Y > 1000 => new Vector3(1620, 889, 0),
            (1203, 5075 or 5120 or 5140) when field.Actors[session.Machine.ControlId].Position.Y < 9000 => new Vector3(-741, 10508, 75),
            (1203, 5100) when field.Actors[session.Machine.ControlId].Position.Y > 6000 => new Vector3(-286, 5270, -1837),
            (1204, 5075) when field.Actors[session.Machine.ControlId].Position.Y < -500 => new Vector3(-931, -232, 3037),
            (1204, 5100) when field.Actors[session.Machine.ControlId].Position.Y > -1200 => new Vector3(-3274, -1535, 2010),
            (1201, 5160) when session.Machine.MapVariables[0x20] == 1 => new Vector3(110, -438, 0),
            (1460, 6208) when session.Machine.Globals[2] == 5 && field.Actors[session.Machine.ControlId].Position.Z < 840 => new Vector3(1720, 95, 1060),
            (1501, 6100) when field.Actors[session.Machine.ControlId].Position.Z < -450 => new Vector3(-960, -90, -180),
            (1504, 6270) when field.Actors[session.Machine.ControlId].Position.X < 3450 => new Vector3(3720, 1642, 94),
            (1215, 5050) when field.Actors[session.Machine.ControlId].Position.Y > -1600 => new Vector3(0, -1716, -4100),
            (1214, 5050) when field.Actors[session.Machine.ControlId].Position.Y > -1400 => new Vector3(0, -1499, 900),
            (1209, 5030) when field.Actors[session.Machine.ControlId].Position is { Y: > -7000 } and ({ X: > -4800 } or { Z: > 2400 }) => new Vector3(-5340, -4621, 1810),
            (1806, 8340 or 8600) when field.Actors[session.Machine.ControlId].Position.Y > -1400 => new Vector3(-197, -1499, 883),
            (1807, 8340 or 8600) when field.Actors[session.Machine.ControlId].Position.Y > -1600 => new Vector3(-440, -1716, -3940),
            (1866, 7200) => new Vector3(-200, 0, -1220),
            (1913, 7300) when field.Actors[session.Machine.ControlId].Position.Y < -300 => new Vector3(1490, -97, 0),
            (2006, 8600) => new Vector3(-2895, -2021, 2062),
            (2008, 8340 or 8600) => new Vector3(1230, -3745, 245),
            (2050, 8000) => new Vector3(0, 0, 560),
            (2053, 8000) when field.Actors[session.Machine.ControlId].Position.Z > 0 => new Vector3(-110, 0, -1740),
            (2164 or 2165, 9320) when field.Actors[session.Machine.ControlId].Position.Y < -1 => new Vector3(3300, 0, 287),
            (2164 or 2165, 9330) when field.Actors[session.Machine.ControlId].Position.Y > -1000 => new Vector3(3470, -1128, -200),
            (2172, 9050) when !VisitedObservatory(session) => new Vector3(1433, -1349, 1297),
            (2172, 9050) when field.Actors[session.Machine.ControlId].Position.Y < 370 => new Vector3(1495, 374, -1468),
            (2211, 9860) when field.Actors[session.Machine.ControlId].Position.Z < 0 => new Vector3(-4300, -690, 1840),
            (2211, 9835) when field.Actors[session.Machine.ControlId].Position.Y < 0 => new Vector3(4272, 127, -4025),
            (2211, 9550) when field.Actors[session.Machine.ControlId].Position.Z > 0 => new Vector3(270, -1942, 3435),
            (2250, 9700) when field.Actors[session.Machine.ControlId].Position.Z < -500 && !VisitOeilvertShop(session) => new Vector3(-809, -420, -108),
            (2713, 10980) when field.Actors[session.Machine.ControlId].Position.X > -2100 => new Vector3(-2480, -97, -665),
            _ => null
        };
    }

    internal static string? Objective(Ff9Session session, int scenario, Vector3 position)
    {
        FieldState field = session.State;
        PartyState party = session.Progress.Party;
        bool FlagSet(int bit) => (session.Machine.Globals[bit >> 3] & (1 << (bit & 7))) != 0;

        return (field.Map, scenario) switch
        {
            (51, 1410) => "12/2",
            (54, 1400 or 1410) => "4/3",
            (55, 1400 or 1410) => "7/2",
            (57, 1500) => "7/2",
            (100, 1000) => "15/2",
            (101, 1000) => "16/2",
            (102, 1000) => "8/2",
            (103, 1000) => "28/3",
            (103, 1150) => "22/2",
            (105, 1150 or 1152) => "11/2",
            (106, 1152 or 1153) => "14/2",
            (115, 1154 or 1155) => "15/3",
            (153, 1190) => "23/2",
            (154, 1190) => "8/2",
            (158, 1190) => "2/2",
            (159, 1190) => "11/2",
            (160, 1190) => "5/2",
            (162, 1190) => "3/2",
            (163 or 164 or 165, 1190) => "2/2",
            (200, 2260) => "8/2",
            (202, 2055 or 2200) => "12/2",
            (202, 2095) => "11/2",
            (202, 2100) => "9/3",
            (202, 2250 or 2260) => "10/2",
            (204, 2055 or 2225) => "10/2",
            (204, 2095 or 2250) => "8/2",
            (205, 2055 or 2225) => "11/2",
            (205, 2095 or 2250) => "9/2",
            (205, 2200) => "10/2",
            (206, 2005 or 2260) => "25/2",
            (207, 2055 or 2225) => "16/3",
            (207, 2060 or 2250) => "13/2",
            (250, 2010 or 2260) => "8/2",
            (251, 2010) => "12/2",
            (251, 2260) => "11/2",
            (252, 2260 or 2270) => "9/2",
            (253, 2280) when party.Slots.Any(slot => party.Find(slot) is { } member && (member.Hp < member.MaxHp || member.Mp < member.MaxMp)) => "12/2",
            (253, 2270 or 2280) => "11/2",
            (254, 2280) => "1/2",
            (256, 2280) => "3/2",
            (258, 2300) => "5/2",
            (259, 2300) => "11/2",
            // Confirm the two lower jumps and the final climb before walking to the upper exit.
            (301, 2505) when position.Z < -4740 => "9/3",
            (301, 2505) when position.Z < -4340 => "10/3",
            (301, 2505) when position.Z < -2140 => "7/3",
            (301, 2505) => "13/2",
            (302, 2505) when !FlagSet(0x1c66) => "15/2",
            (302, 2505 or 2510) => "13/2",
            (303, 2505) when !FlagSet(0x1c64) => "17/2",
            (303 or 304, 2505 or 2510) => "14/2",
            (305, 2505 or 2510) => "4/2",
            (307, 2505 or 2510 or 2525) => "10/2",
            (309, >= 2525) => "5/2",
            (310, 2525) when position.X > -450 => "2/3",
            (310, 2525) when position.Z > -3500 => "4/3",
            (310, 2525) => "7/2",
            (311, >= 2525) => "4/2",
            (350, 2600) when field.Actors.ContainsKey(34) => "34/3",
            (350, 2600) when !FlagSet(0x81f) => "22/2",
            (350, 2600) => "19/2",
            (350, 2610) when SupplyPurchase(session, ItemShop) >= 0 => "23/2",
            (350, 2610 or 2640) => "18/2",
            (350, 2650) => "25/3",
            (350, 2660) => "22/2",
            (351, 2610 or 2640) => "18/2",
            (351, 2600 or 2650) => "16/2",
            (352, 2610) => "19/3",
            (352, 2640) => "14/2",
            (354, 2610) when WeaponPurchase(session) >= 0 => "3/3",
            (354, 2610) => "10/2",
            (355, 2610) when SupplyPurchase(session, ItemShop) >= 0 => "16/3",
            (355, 2610) => "17/2",
            (356, 2600) => "8/2",
            (404, 2700) when position.Y < -500 => "4/3",
            (404, 2700 or 2710 or 2711) => "6/2",
            (406, 2710 or 2711) => "8/2",
            (407, 2711) => "20/2",
            (408, 2711) => "14/2",
            (402 or 403, 2730) => "9/2",
            (455, 2800 or 2805) => "6/2",
            (455, 2810) => "7/2",
            (456, 2800) => "4/2",
            (457, 2805) => "4/3",
            (504, 2910 or 2915) => "14/3",
            (507, 2910 or 2915) => "9/2",
            (554, 3110) => "3/2",
            (553, 3110) => "7/2",
            (555, 3175) when FlagSet(0xa22) => "19/2",
            (555, 3175) => "21/2",
            (559, 3175) when field.Actors.ContainsKey(24) => "24/2",
            (559, 3175) => "28/2",
            (552, 3110) => "22/2",
            (552, 3175) => "19/2",
            (551, 3110) => "13/2",
            (551, 3175) => "11/2",
            (563, 3175) when FlagSet(0xa37) => "15/2",
            (563, 3110 or 3170 or 3175) => "14/2",
            (566, 3110) => "23/2",
            (566, 3175) when FlagSet(0xa37) => "22/2",
            (566, 3175) when field.Actors.ContainsKey(21) => "21/2",
            (566, 3175) => "23/2",
            (567, 3110) => "22/2",
            (567, 3175) when FlagSet(0xa37) => "21/2",
            (567, 3175) when field.Actors.ContainsKey(24) => "24/2",
            (567, 3175) => "23/2",
            (568, 3175) => "23/2",
            (565, 3118) => "13/2",
            (567, 3118) => "21/2",
            (566, 3118) => "22/2",
            (563, 3118) => "15/2",
            (610, 3118) => "5/2",
            (614, 3118) => "12/2",
            (613, 3118) => "14/2",
            (612, 3118) => "7/2",
            (611, 3118) => "8/2",
            (611, 3120 or 3165) => "9/2",
            (612, 3120 or 3125 or 3140 or 3165) => "6/2",
            (613, 3125) => "7/3",
            (613, 3130) => "14/2",
            (612, 3130) => "2/3",
            (613, 3140) => "15/2",
            (613, 3165) => "13/2",
            (614, 3165) => "11/2",
            (610, 3165) => "7/2",
            (617, 3140) => "10/2",
            (616, 3140) => "8/2",
            (618, 3700) => "14/2",
            (619, 3700) => "8/2",
            (617, 3700) => "11/2",
            (601, 3700) when session.Machine.Globals[2] == 39 && GearPurchase(session, LindblumShop) >= 0 => "6/2",
            (601, 3700) => "5/2",
            (613, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "13/2" : "15/2",
            (614, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "11/2" : "12/2",
            (610, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "7/2" : "5/2",
            (551, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "11/2" : "13/2",
            (552, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "19/2" : "22/2",
            (555, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "19/2" : "22/2",
            (559, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "27/2" : "28/2",
            (562, 3700) => GearPurchase(session, LindblumShop) >= 0 ? "9/3" : "8/2",
            (603, 3700) => "7/2",
            (602, 3700) when SupplyPurchase(session, DragonGateShop) >= 0 => "6/3",
            (602, 3700) => "7/2",
            (650, 3700 or 5690) when !party.Contains(5) => "6/2",
            (652, 3700 or 5690) when !party.Contains(5) => "10/2",
            (655, 3700 or 5690) when !party.Contains(5) => "3/2",
            (657, 3700) when !party.Contains(5) && (session.Machine.MapVariables[0x4c] & 0x80) == 0 => "4/3",
            (657, 3700 or 5690) when !party.Contains(5) => "22/3",
            (657, 5690) => "12/2",
            (660, 5690) => "7/2",
            (655, 5690) => "6/2",
            (662, 5690) => "11/2",
            (663, 5690) => "2/2",
            (660, 3700) => "5/2",
            (657, 3700) => "15/2",
            (655, 3700) => "4/2",
            (652, 3700) => "7/2",
            (650, 3700) => "7/2",
            (702, 3710) when !FlagSet(0xeef) => "5/3",
            (702, 3710) => "8/2",
            (703, 3720) => "17/2",
            (704, 3720) => "11/2",
            (704, 3730) when !FlagSet(0xeeb) => "13/2",
            (704, 3730) => FlagSet(0xeea) ? "8/2" : "7/2",
            (706, 3730) => FlagSet(0xef0) ? "12/2" : "8/3",
            (751, 3800) => "14/2",
            (752, 3800) => "22/2",
            (752, 3820) => "19/2",
            (753, 3820) => "15/2",
            (754, 3820) => "4/2",
            (755, 3820) => "5/2",
            (755, 3830) when position.Y < -1500 => "9/2",
            (753, 3830) => "14/2",
            (754, 3830) => "5/2",
            (752, 3830) => "20/2",
            (755, 3830) => "10/2",
            (756, 3830) => "5/2",
            (757, 3830) => "3/3",
            (757, 3840) => "5/2",
            (757, 3850) => "6/2",
            (756, 3850) => "4/2",
            (755, 3850) => "11/2",
            (752, 3850) => "19/2",
            (754, 3850) => "4/2",
            (753, 3850 or 3860) => "16/2",
            (758, 3870) => "9/2",
            (759, 3870) => "13/2",
            (759, 3880) => "12/2",
            (761 or 762, 3880) => "7/2",
            (763, 3880) => "11/2",
            (800, 3740) => "6/2",
            (801, 3750) when !FlagSet(0x807) => "8/3",
            (801, 3750) when !FlagSet(0x802) => "3/3",
            (801, 3750) when !FlagSet(0x804) => "6/3",
            (801, 3750) when FlagSet(0x801) => (field.Actors[12].Flags & 8) != 0 ? "14/2" : "12/3",
            (801, 3750) => "15/2",
            (801, 3760) => "18/2",
            (802, 3760) => "2/3",
            (803, 4230) => "5/2",
            (804, 4230) => "4/2",
            (805, 4230) when position.X < 0 => "3/2",
            (805 or 808, 4230) => "2/2",
            (807, 4230) => "8/2",
            (807, 4390) => "7/2",
            (809, 4210) => "11/2",
            (810, 4160) => "9/3",
            (810, 4170) => "11/2",
            (810, 4210) => "12/2",
            (908, 4400) => "13/2",
            (912, 4400) => "12/2",
            (904, 4420) => "10/2",
            (906, 4430) => "5/2",
            (906, 4435) => "6/2",
            (904, 4435) => "9/2",
            (912, 4435) => "10/2",
            (900, 4435) => "17/3",
            (916, 4442) when position.Y < -1600 => "5/2",
            (916, 4442) => "3/3",
            (900, 4450) => "9/2",
            (912, 4450) when SupplyPurchase(session, DragonGateShop) >= 0 => position.Y < -5200 ? "14/3" : "13/3",
            (912, 4450) when position.Y > -5200 => "14/3",
            (912, 4450) => "11/2",
            (908, 4450) => "12/2",
            (905, 4450 or 4455) => "10/2",
            (913, 4450 or 4455) => "4/2",
            (914, 4455) => "7/2",
            (914, 4460) => "5/3",
            (914, 4470) => "10/3",
            (950, 4500) => "8/2",
            (951, 4500) => "7/3",
            (951, 4510) => "4/2",
            (950, 4510) => "7/2",
            (952, 4510) => "8/2",
            (953, 4515) => "5/3",
            (953, 4520) => "4/2",
            (952, 4520) => "9/3",
            (1001, 4660) => "4/2",
            (1002, 4660) => FlagSet(0x0f16) ? "5/2" : "4/3",
            (1003, 4660) => "4/2",
            (1004, 4660) => "4/2",
            (1006, 4660) when !FlagSet(0x0f17) => "5/2",
            (1006, 4660) when position is { X: < 200, Y: > 1400 and < 1700 } => "8/3",
            (1006, 4660) when position is { X: < 200, Y: > 700 and < 1150 } => "4/2",
            (1006, 4660) => "9/3",
            (1007, 4660) => FlagSet(0x0f17) ? "4/2" : "2/3",
            (1005, 4660) => "5/2",
            (1008, 4660) => "10/2",
            (1009, 4660) => "3/2",
            (1010, 4660) => "3/2",
            (1011, 4660) => "9/2",
            (1012, 4660) => "9/2",
            (1014, 4660) => "15/2",
            (1015, 4660) => "4/2",
            (1017, 4660) => "5/3",
            (1051, 4700) => "14/2",
            (1053, 4700) => "10/2",
            (1054, 4700) => session.Progress.ItemCount(Potion) < 30 && SupplyPurchase(session, CleyraItemShop) >= 0 ? "5/3" : "10/2",
            (1058, 4700) => "12/2",
            (1059, 4700) => "3/3",
            (1059, 4720) => "7/2",
            (1058, 4720) => "13/2",
            (1054, 4720) => "12/2",
            (1055, 4720 or 4725) => "19/2",
            (1051, 4725 or 4727) => "13/2",
            (1107, 4860) => "13/2",
            (1104, 4860) => SupplyPurchase(session, CleyraItemShop) >= 0 ? "15/3" : "20/2",
            (1105, 4860) => GearPurchase(session, CleyraWeaponShop) >= 0 ? "32/2" : "30/2",
            (1106, 4860) => GearPurchase(session, CleyraWeaponShop) >= 0 ? "4/3" : "17/2",
            (1101, 4860) => "25/3",
            (1100, 4888) => "3/3",
            (1018, 4888) => "5/2",
            (1016, 4888) => "4/2",
            (1014, 4888) => "16/2",
            (1012, 4888) => "12/2",
            (1011, 4888) => "11/2",
            (1010, 4888) => "4/2",
            (1101, 4910) => "19/2",
            (1109, 4980) => "22/2",
            (1151, 5000) => "11/2",
            (1151, 5020) => "12/2",
            (1150, 5020) => "8/3",
            (1209, 5030) => position.Y > -7000 ? "5/3" : "4/2",
            (1212, 5050) => "10/2",
            (1222, 5050) => "3/2",
            (1220, 5050) => "6/2",
            (1219, 5050) => "4/2",
            (1215, 5050) => "5/2",
            (1214, 5050) => "6/2",
            (1224, 5050) => "7/2",
            (1206, 5070) => "12/3",
            (1206, 5075) => "13/2",
            (1202, 5075) when position.Z > 1000 => NeedsIceBrand(session) ? "11/2" : "16/3",
            (1202, 5075 or 5120) => position.X < 0 && position.Y < 1000 ? "14/3" : "20/2",
            (1203, 5075 or 5120 or 5140) => "12/2",
            (1204, 5120 or 5140) => "10/2",
            (1204, 5075) => "8/2",
            (1205, 5080) => "17/2",
            (1205, 5100) => "18/2",
            (1204, 5100) => "6/2",
            (1203, 5100) => "10/2",
            (1202, 5100) => position.X > 0 ? "15/3" : "18/2",
            (1204, 5160) => "10/2",
            (1201, 5160) => "10/2",
            (1251, 5510) => FlagSet(0x854) ? "11/2" : "130/2",
            (1252, 5510) when !FlagSet(0x854) => "15/2",
            (1252, 5510) when !FlagSet(0x850) => "7/2",
            (1252, 5510) => FlagSet(0x853) ? "17/2" : "8/2",
            (1253, 5510) when !FlagSet(0x851) => "6/2",
            (1253, 5510) => FlagSet(0x852) ? "10/2" : "11/2",
            (1254, 5510) when !FlagSet(0x852) => "9/2",
            (1254, 5510) => position.Y > 0 ? "15/2" : "8/2",
            (1302, 5600) => "11/2",
            (1305, 5600) => "13/2",
            (1307, 5670) when SupplyPurchase(session, CleyraItemShop) >= 0 => "10/3",
            (1307, 5670) => GearPurchase(session, OccupiedLindblumShop) >= 0 ? "12/2" : "4/3",
            (1309, 5670) => GearPurchase(session, OccupiedLindblumShop) >= 0 ? "3/3" : "5/2",
            (1352, 5690) => "11/2",
            (1422, 5900) => "12/2",
            (1424, 5900) => "10/2",
            (1411, 5900) => "12/2",
            (1418, 5900) when position.Y < -900 => FlagSet(0xca7) ? "20/2" : "16/3",
            (1418, 5900) => FlagSet(0xca7) ? "18/2" : "19/2",
            (1412, 5900) when FlagSet(0xca6) != FlagSet(0xca7) => (session.Machine.MapVariables[0x27] & 128) == 0 ? "12/3" : "11/3",
            (1412, 5900) => "15/2",
            (1419, 5900) when position.Y < -1500 => "12/2",
            (1419, 5900) when position.Y > 0 => FlagSet(0xca7) ? "9/2" : "10/2",
            (1419, 5900) => FlagSet(0xca6) != FlagSet(0xca7) ? "7/2" : "5/3",
            (1410, 5900) when !FlagSet(0xca7) => "15/2",
            (1406, 5900) when FlagSet(0xca7) => "11/2",
            (1414, 5900) => "12/2",
            (1416, 5900) => "13/2",
            (1420, 5900) when position.Y < -3000 && !FlagSet(0xca4) => "12/3",
            (1420, 5900) => position.Y < -1000 ? "16/3" : "20/2",
            (>= 1405 and <= 1410, 5900) => (session.Machine.MapVariables[0x26] & 128) == 0 ? "8/3" : "7/3",
            (1501 or 1507, 6100) => "9/2",
            (1505, 6100) => "15/3",
            (1505, 6110) => "10/2",
            (1501, 6130) => "8/2",
            (1500, 6130) => "3/2",
            (1463, 6170) => RoutePhase(session) == 3 ? "8/2" : "9/2",
            (1450, 6170) => "7/2",
            (1451, 6170) => "11/2",
            (1451, 6208) => SupplyPurchase(session, VillageItemShop) >= 0 ? "8/2" : "6/2",
            (1460, 6208) when session.Machine.Globals[2] == 6 => SupplyPurchase(session, VillageItemShop) >= 0 ? "4/3" : "5/2",
            (1460, 6208) => "7/2",
            (1454, 6208) => "3/3",
            (1450, 6212) => "6/2",
            (1450, 9410) => "7/2",
            (1451, 9410) => "7/2",
            (1452, 9420) => "10/2",
            (1451, 9420) => "6/2",
            (1450, 9420 or 9430) => "9/2",
            (1458, 9430) => "10/2",
            (1450, 9450) => "6/2",
            (1500, 6240) => "4/2",
            (1501, 6240 or 6260) => "10/2",
            (1502, 6240 or 6260) => "13/2",
            (1509, 6240 or 6260) => "5/2",
            (1503, 6240) => "4/3",
            (1503, 6250) => "9/2",
            (1509, 6250) => "7/2",
            (1502, 6250) => "11/2",
            (1501, 6250) => "9/2",
            (1507, 6250) => "3/3",
            (1505, 6260) => "9/2",
            (1507, 6260) => "8/2",
            (1503, 6260) => "8/2",
            (1504, 6260 or 6270) => "6/2",
            (1551, 6300) => "6/2",
            (1552, 6300) => "5/2",
            (1553, 6300) when NeedsTent(session) => "7/3",
            (1553, 6300) => position.Y > 0 ? "6/3" : "4/2",
            (1554, 6300 or 6305) => "3/2",
            (1555, 6310 or 6795) => "4/2",
            (1556, 6310 or 6795) => "2/2",
            (1557, 6310 or 6795) => "1/2",
            (1555, 6690 or 6890) => "5/2",
            (1556, 6690 or 6890) => "1/2",
            (1557, 6690 or 6890) => "3/2",
            (1600, 6890) => session.Progress.ItemCount(Potion) < 30 && GearPurchase(session, MadainShop) >= 0 ? "133/3" : "8/2",
            (1600, 6620) => "12/3",
            (1600, 6610 or 6622 or 6800) => "7/2",
            (1601, 6615 or 6625 or 6800 or 6840) => "15/2",
            (1601, 6620) => "13/2",
            (1601, 6622 or 6810) => "14/2",
            (1602, 6615 or 6625 or 6800 or 6840) => "7/2",
            (1602, 6620 or 6810) => "6/2",
            (1602, 6850) => "8/3",
            (1603, 6622) => "3/3",
            (1603, 6810) => "128/3",
            (1603, 6625 or 6840) => "9/2",
            (1606, 6800 or 6840) => "23/2",
            (1606, 6810) => "24/2",
            (1607, 6800 or 6840) => "29/2",
            (1607, 6810 or 6850) => "28/2",
            (1650, 6700) => "12/2",
            (1651, 6700) when field.Actors.ContainsKey(8) => "8/2",
            (1651, 6700) when field.Actors.ContainsKey(6) => "6/2",
            (1651, 6700) when field.Actors.ContainsKey(4) => "4/2",
            (1651, 6700) => "2/2",
            (1652, 6700) => "13/2",
            (1653, 6700) => "4/2",
            (1751, 6710) => "4/2",
            (1752, 6710) => "5/2",
            (1753, 6710) => "4/2",
            (1757, 6910) => "5/2",
            (1758, 6910) when field.Actors.ContainsKey(10) => "10/2",
            (1758, 6910) when field.Actors.ContainsKey(8) => "8/2",
            (1758, 6910) when field.Actors.ContainsKey(6) => "6/2",
            (1758, 6910) => "4/2",
            (1806, 7060) => "12/2",
            (1806, 8340) => "9/2",
            (1806, 8600) => "6/2",
            (1807, 8340) => "21/2",
            (1807, 8600) => "20/2",
            (1812, 7200) => "18/2",
            (1821, 8340) => "9/2",
            (1821, 8600) => "10/2",
            (1851, 7010 or 7100) => "15/2",
            (1852, 7010 or 7100) => "9/2",
            (1853, 7010) => "15/2",
            (1853, 7100) => "20/2",
            (1854, 7010 or 7020) => "9/2",
            (1903, 7550) => "14/3",
            (1903, 7600 or 7650 or 7700) => "15/2",
            (1905, 7550) => "8/2",
            (1913, 7300) => "4/2",
            (1914, 7300) => "7/2",
            (1915, 7550) => "9/2",
            (2002, 8400) => "18/2",
            (2003, 8400) => "3/2",
            (2004, 8400) => "1/2",
            (2005, 8400) => "1/2",
            (2006, 8400) => "2/2",
            (2007, 8400 or 8600) => "5/2",
            (2101, 9320) => session.Progress.ItemCount(AlicePotion) == 0 ? "6/2" : "8/2",
            (2102, 9320) => session.Progress.ItemCount(AlicePotion) == 0 ? "8/2" : "10/2",
            (2105, 9320) => session.Progress.ItemCount(AlicePotion) == 0 ? "15/2" : "17/2",
            (2107, 9320) => session.Progress.ItemCount(AlicePotion) == 0 ? "6/3" : "11/2",
            (2110, 9320) => "6/2",
            (2110, 9330) => "8/2",
            (2111, 9320) when session.Progress.ItemCount(StudioPotion) == 0 => FlagSet(0xdda) ? "7/3" : "4/3",
            (2111, 9320 or 9330) => "6/2",
            (2113, 9320) => session.Progress.ItemCount(StudioPotion) == 0 ? "16/2" : "15/2",
            (2113, 9330) => "14/2",
            (2151, 9050 or 9330 or 10010) => session.Machine.MapVariables[0x19] == 3 ? "4/2" : "3/2",
            (2151, 9300 or 9320) => session.Machine.MapVariables[0x19] == 2 ? "4/2" : "3/2",
            (2151, 9370) => "3/2",
            (2153, 9370) => "6/2",
            (2155, 9370) => "2/2",
            (2160, 9320) => "6/2",
            (2160, 9330) => "4/2",
            (2161, 10010) => "7/2",
            (2162, 9050 or 10010) => "8/2",
            (2162, 9300) => "9/2",
            (2163, 9050 or 9330 or 10010) => "10/2",
            (2163, 9300) => "9/2",
            (2163, 9320) => "8/2",
            (2164 or 2165, 9320) => "7/2",
            (2164 or 2165, 9330) => "8/2",
            (2167, 9050) => VisitedObservatory(session) ? "9/2" : "8/2",
            (2168, 9050) => VisitedObservatory(session) ? "4/2" : "5/2",
            (2168, 9300 or 9320 or 9370) => "6/2",
            (2168, 9330 or 10010) => "4/2",
            (2170, 10010) => "6/2",
            (2170, 9050) when !FlagSet(0xe1c) => "6/2",
            (2170, 9050 or 9330) => session.Machine.MapVariables[0x19] == 0 ? "4/3" : "7/2",
            (2170, 9300 or 9320 or 9370) => "8/2",
            (2172, 9050) => "3/2",
            (2173, 9370) => "8/3",
            (2201, 9515) => "8/2",
            (2201, 9810) => "6/2",
            (2201, 9820) => "7/2",
            (2206, 9820 or 9825) => "3/2",
            (2213, 9825) => "2/2",
            (2214, 9825) => "2/2",
            (2215, 9825) when !FlagSet(0xdf6) => "10/2",
            (2215, 9825) when !FlagSet(0xdfa) => "11/2",
            (2215, 9825) when !FlagSet(0xdf9) => "13/3",
            (2215, 9825) when !FlagSet(0xde6) => "14/3",
            (2215, 9825) => "9/2",
            (2217, 9825) when !FlagSet(0xdf6) => "7/2",
            (2217, 9825) when !FlagSet(0xdfa) => "6/2",
            (2216, 9825) => "1/2",
            (2217, 9825) when !FlagSet(0xdf3) => "2/2",
            (2217, 9825) when session.Machine.Globals[2] == 88 => "3/2",
            (2217, 9825) when session.Machine.Globals[2] == 89 && !FlagSet(0xde8) => "10/2",
            (2217, 9825) when session.Machine.Globals[2] is 89 or 94 => "4/2",
            (2217, 9825) when session.Machine.Globals[2] == 90 => "5/2",
            (2220, 9825) when !FlagSet(0xde4) => "12/2",
            (2220, 9825) when !FlagSet(0xde8) => "11/2",
            (2220, 9825) when !FlagSet(0xdee) => "10/2",
            (2220, 9825) => "13/2",
            (2217, 9825) when !FlagSet(0xdea) => "9/2",
            (2217, 9825) => "8/2",
            (2221, 9825) when position.X < -1200 => "12/2",
            (2221, 9825) when !FlagSet(0xde8) => "14/2",
            (2221, 9825) when !FlagSet(0xdea) => "11/2",
            (2221, 9825) => "13/2",
            (2222, 9825) when field.Actors.ContainsKey(3) => "3/2",
            (2222, 9825) when !FlagSet(0xde8) => "2/2",
            (2222, 9825) => "5/3",
            (2222, 9830) => "4/3",
            (2211, 9550) => "13/2",
            (2211, 9835) => "11/3",
            (2207, 9840) => "3/2",
            (2208, 9840) => "6/2",
            (2208, 9860) => "7/2",
            (2207, 9860) => "4/3",
            (2211, 9860) => "10/2",
            (2212, 9890) when position.Y < -1300 => "3/3",
            (2212, 9890) => "7/2",
            (2300, 9910) => "16/2",
            (2301, 9950) => "16/2",
            (2303, 9950) => GearPurchase(session, EstoGazaShop) >= 0 ? "11/3" : "10/2",
            (2302, 9950) => GearPurchase(session, EstoGazaShop) >= 0 ? "10/2" : "11/2",
            (2304, 9950) => "16/2",
            (2305, 9950) => "3/2",
            (2350, 9950) => "5/2",
            (2352, 9950) => "3/2",
            (2351, 9950) when position.Y > 4000 && !FlagSet(0xcbf) => "8/3",
            (2351, 9950) when position.Y > 4000 => "10/3",
            (2351, 9950) => "9/3",
            (2361, 9950) => FlagSet(0xcb1) ? "9/2" : "8/2",
            (2362, 9950) => "6/2",
            (2363, 9950) => "39/2",
            (2364, 9950) => "5/2",
            (2500, 10500 or 10570) => "2/2",
            (2500, 10560) => "3/2",
            (2500, 10590) => "4/2",
            (2502, 10510 or 10570) => "5/2",
            (2504, 10510 or 10570) => "2/3",
            (2505, 10510) => position.Y > 2000 ? "3/3" : "5/2",
            (2503, 10510) => "2/2",
            (2506, 10510) => session.Machine.Globals[2] == 121 ? "2/3" : "6/3",
            (2507, 10510) => "3/2",
            (2508, 10510) => "4/2",
            (2510, 10520) when position.Z > 0 => "14/2",
            (2510, 10520) when session.Progress.ItemCount(278) == 0 => "5/3",
            (2510, 10520) when session.Progress.ItemCount(281) == 0 => "11/3",
            (2510, 10520) when session.Progress.ItemCount(280) == 0 => "9/3",
            (2510, 10520) when session.Progress.ItemCount(279) == 0 => "7/3",
            (2510, 10530 or 10540) => position.Z < 0 ? "15/2" : "13/2",
            (2508, 10540) => "3/2",
            (2507, 10540) => "6/3",
            (2506, 10540) => position.Y < -1600 && position.X < -2600 ? "5/2" : "3/3",
            (2503, 10540) => "1/2",
            (2505, 10540) => position.Y > 2250 ? "2/3" : "4/3",
            (2504, 10550) => "4/2",
            (2502, 10550 or 10580) => "3/2",
            (2504, 10580) => "4/2",
            (2505, 10575) => "6/2",
            (2505, 10580) => "2/3",
            (2500, 10600) => GearPurchase(session, IpsenShop) >= 0 ? "2/2" : "4/2",
            (2502, 10600) => GearPurchase(session, IpsenShop) >= 0 ? "5/2" : "3/2",
            (2504, 10600) => GearPurchase(session, IpsenShop) >= 0 ? "15/3" : "4/2",
            (2550, 10670) => "3/2",
            (2552, 10670) => "5/3",
            (2601, 10830) => "5/2",
            (2602, 10830) => "2/2",
            (2603, 10830 or 10840) => "5/2",
            (2604, 10840 or 10850) => "5/2",
            (2605, 10850 or 10860) => position.Y < -3000 ? "4/3" : position.X > 500 ? "9/3" : "10/3",
            (2606, 10860 or 10880) => "4/2",
            (2607, 10880 or 10890) => "5/2",
            (2650, 10890) => "2/2",
            (2651, 10903) => FlagSet(0x1cfc) ? "7/2" : "8/3",
            (2652, 10903) => FlagSet(0x1cfc) ? "8/3" : "12/2",
            (2654, 10903) when !FlagSet(0x1cfc) => "11/2",
            (2652, 10900 or 10902) => "9/2",
            (2654, 10900 or 10902 or 10905) => "8/2",
            (2657, 10903 or 10910) => "3/2",
            (2654, 10903 or 10910) => "9/2",
            (2656, 10903) => GearPurchase(session, BranBalShop) >= 0 ? "14/2" : "15/2",
            (2653, 10903) => GearPurchase(session, BranBalShop) >= 0 ? "9/2" : "8/2",
            (2655, 10903) when !FlagSet(0xb47) => "5/2",
            (2655, 10903) => GearPurchase(session, BranBalShop) >= 0 ? "8/3" : "7/2",
            (2658, 10903) => "6/3",
            (2658, 10905) => "7/2",
            (2656, 10905) => "13/2",
            (2656, 10915) => "14/2",
            (2653, 10915 or 10920) => "10/2",
            (2652, 10920 or 10925) => "11/2",
            (2659, 10925) => "3/2",
            (2660, 10925) => "5/3",
            (2700, 10930) => "7/2",
            (2701, 10940) => "6/2",
            (2702, 10950) => "20/2",
            (2703, 10950) => position.X > 500 ? "7/3" : "8/3",
            (2705, 10950) => "4/2",
            (2706, 10960) => GearPurchase(session, BranBalShop) >= 0 ? "5/3" : "4/2",
            (2707, 10950) => "4/2",
            (2707, 10960) => "5/2",
            (2708, 10950) => "2/2",
            (2708, 10960) => "3/2",
            (2709, 10960) => session.Progress.TimerVisible ? "4/2" : "3/3",
            (2710, 10960 or 10970) => "2/2",
            (2711, 10970 or 10980) => session.Machine.Globals[0x169] == 4 ? "4/2" : "5/3",
            (2712, 10980) => position.Y > -1000 ? "10/3" : "16/3",
            (2713, 10980) => "6/3",
            (2714, 10980) when position.Y > -1000 => "9/3",
            (2714, 10980) => position.Y > -2000 ? "8/3" : "17/2",
            (2717, 10980 or 10985) => "2/2",
            (2718, 10985) => "2/2",
            (2719, 10985 or 10990) => "7/2",
            (2750, 11100 or 11615 or 11765) => "1/3",
            (2800, 11615 or 11765) => RestockBeforeMemoria(session) ? "19/2" : "21/2",
            (2801, 11615 or 11765) when RestockBeforeMemoria(session) => position.Y > -700 ? "17/3" : "16/2",
            (2801, 11615 or 11765) => position.Y < -700 ? "18/3" : "15/2",
            (2803, 11615 or 11765) => RestockBeforeMemoria(session) ? "17/3" : "24/2",
            (2900, 11610) => "5/2",
            (2901, 11615 or 11765) => RestockBeforeMemoria(session) ? "7/3" : "6/2",
            (2902, 11615 or 11765) => "4/2",
            (2903, 11615 or 11765) => "3/2",
            (2904, 11615 or 11620 or 11765) => "2/2",
            (2905, 11620 or 11630 or 11765) => "4/2",
            (2906, 11630 or 11765) => "10/2",
            (2907, 11630 or 11640 or 11645 or 11765) => "13/2",
            (2908, 11645 or 11650 or 11660 or 11765) => "3/2",
            (2909, 11660 or 11765) => "3/2",
            (2910, 11660 or 11765) => "2/2",
            (2911, 11660 or 11765) => "3/2",
            (2912, 11660 or 11670 or 11765) => "2/2",
            (2913, 11670 or 11765) => "3/2",
            (2914, 11670 or 11680 or 11765) => "12/2",
            (2915, 11680 or 11690 or 11700 or 11765) => "2/2",
            (2916, 11700 or 11765) => "2/2",
            (2917, 11700) => "3/2",
            (2917, 11710 or 11765) => "2/3",
            (2918, 11710 or 11720 or 11765) => position.Y < -1000 ? "2/2" : "4/3",
            (2919, 11720 or 11730 or 11740 or 11765) => "6/2",
            (2921, 11750 or 11760 or 11765) => "4/2",
            (2922, 11760 or 11765) => "3/2",
            (2923, 11765) => "6/2",
            (2924, 11765) => "5/2",
            (2925, 11765) => "3/2",
            (2926, 11765 or 11770) => "5/2",
            (2660, 10995) => "6/2",
            (2659, 10995) => "2/2",
            (2250, 9700) => VisitOeilvertShop(session) ? "4/3" : "1/2",
            (2251, 9700) => "4/2",
            (2251, 9705) => "2/2",
            (2252, 9705) => "4/2",
            (2253, 9705) => "6/3",
            (2253, 9710) => position.Y < -500 ? "1/2" : "7/2",
            (2253, 9715) => "3/2",
            (2254, 9715) => "6/3",
            (2254, 9720) => "3/3",
            (2254, 9725) => "9/3",
            (2254, 9730) => "12/3",
            (2254, 9735) => "1/2",
            (2256, 9735) => "6/2",
            (2257, 9735) => "5/3",
            (2257, 9740) => "4/2",
            (2256, 9740) => "8/2",
            (2253, 9740) => "4/3",
            (2258, 9745) => "2/2",
            (2253, 9745) => "2/2",
            (2252, 9745) => "5/2",
            (2259, 9745) => "6/2",
            (2259, 9750) => "5/2",
            (2255, 9750) => "2/3",
            (2252, 9710) => "3/2",
            (1755, 6730) => session.Machine.MapVariables[0x25] == 0 ? "13/3" : "11/2",
            (1450, 6208) => GearPurchase(session, VillageWeaponShop) >= 0 ? "8/2" : "10/2",
            (1456, 6208) => GearPurchase(session, VillageWeaponShop) >= 0 ? "2/3" : "8/2",
            (615, 3140) => "5/2",
            _ => null
        };
    }
}
