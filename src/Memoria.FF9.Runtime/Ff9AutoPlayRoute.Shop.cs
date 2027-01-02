using System.Numerics;

namespace Memoria.FF9.Runtime;

internal static partial class Ff9AutoPlayRoute
{
    private const int Potion = 236;
    private const int HiPotion = 237;
    private const int Ether = 238;
    private const int Elixir = 239;
    private const int PhoenixDown = 240;
    private const int Antidote = 243;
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
    private const int DaguerreoWeaponShop = 19;
    private const int DaguerreoSupplyReserve = 12000;
    private const int DaguerreoItemShop = 30;

    private static bool NeedsDuelSupplies(Ff9Session session)
    {
        // There is no shop in Madain Sari during the kidnapping. The last
        // open counter is on the other side of the mountain path.
        GameProgress progress = session.Progress;
        return progress.ItemCount(Potion) + 3 * progress.ItemCount(HiPotion) < 20 && progress.Gil >= 20 * session.Catalog.Items[Potion].Price;
    }

    private static bool RestockBeforeMemoria(Ff9Session session)
    {
        GameProgress progress = session.Progress;
        bool finalTrip = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 11765;
        return progress.Gil >= 3000 && (progress.ItemCount(HiPotion) < 15 || progress.ItemCount(PhoenixDown) < 15 || finalTrip && progress.ItemCount(Tent) < 3)
            || finalTrip && progress.Gil >= 12000 && progress.ItemCount(HiPotion) < 45;
    }

    private static int StockTarget(int shop, int item, int field, int scenario = 0)
    {
        return (shop, item) switch
        {
            (ItemShop, Potion) => 15,
            (VillageItemShop, Potion) => 40,
            (DaguerreoItemShop, HiPotion) when scenario == 11100 => 20,
            (DaguerreoItemShop, HiPotion) => scenario == 11765 ? 90 : 36,
            // Budget for four consecutive guardians before the next return trip.
            (DaguerreoItemShop, PhoenixDown) when scenario == 11615 => 72,
            (DaguerreoItemShop, PhoenixDown) => scenario == 11765 ? 75 : 32,
            (DaguerreoItemShop, Tent) => scenario == 11765 ? 15 : 3,
            (MadainShop, Potion) => 70,
            (MadainShop, 157) => 4,
            (BranBalShop, PhoenixDown) => field == 2706 ? 20 : 16,
            (BranBalShop, HiPotion) => field == 2706 ? 26 : 28,
            (BranBalShop, 129) => field == 2706 ? 2 : 0,
            (BranBalShop, Tent) => field == 2706 ? 2 : 0,
            (IpsenShop, GaiaGear) => 1,
            (IpsenShop, HiPotion) => 36,
            (IpsenShop, PhoenixDown) => scenario == 10600 ? 28 : 15,
            (EstoGazaShop, HiPotion) => 38,
            (EstoGazaShop, PhoenixDown) => 16,
            (OeilvertShop, HiPotion) => 50,
            (OeilvertShop, PhoenixDown) => 20,
            (OeilvertShop, 125) => 3,
            (OeilvertShop, 85) => 15,
            (OeilvertShop, 242) => 5,
            (OeilvertShop, 248) => 2,
            (OeilvertShop, Tent) => 3,
            (VillageItemShop, HiPotion) => 24,
            (VillageItemShop, PhoenixDown) => 26,
            (VillageItemShop, 242) => 3,
            (DaguerreoWeaponShop, 128) => 2,
            (LindblumShop, 90 or 116) => 3,
            (OccupiedLindblumShop, 118 or 154) => 3,
            (OccupiedLindblumShop, 92) => 4,
            (DragonGateShop, Potion) => field == 912 ? 24 : 45,
            (CleyraItemShop, Potion) => field == 1104 ? 60 : 40,
            (CleyraItemShop, PhoenixDown) => 15,
            // Budget one for the opening status attempt, one for resting and a spare.
            // Buying extra tents here can leave the next party without healing supplies.
            (CleyraItemShop, Tent) => 3,
            (DragonGateShop, PhoenixDown) => field == 912 ? 20 : 18,
            // Both the climb and the summit can require a second attempt at Silence.
            (DragonGateShop, Tent) => field == 602 ? 4 : 2,
            _ => 1
        };
    }

    private static int OeilvertBudget(Ff9Session session, int item)
    {
        // Keep enough for revivals in battles where magic is sealed.
        int need = item == HiPotion ? Math.Max(0, 10 - session.Progress.ItemCount(PhoenixDown)) : 0;
        return session.Progress.Gil - need * session.Catalog.Items[PhoenixDown].Price;
    }

    private static int GearPurchase(Ff9Session session, int shop)
    {
        int scenario = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals);
        ReadOnlySpan<int> priorities = shop switch
        {
            // Water protection for the two current light-armour users and the marsh recruit.
            LindblumShop => [90, 116, 3, 151],
            CleyraWeaponShop => [72, 33, 80],
            OccupiedLindblumShop => [73, 117, 154, 118, 92],
            VillageWeaponShop => [4],
            MadainShop => [157, Potion],
            // Golden Hairpins and Carabini Mail teach Auto-Regen.
            DaguerreoWeaponShop => [128, 27, 187, 145, 108],
            BranBalShop when session.State.Map == 2655 => [6, 131, PhoenixDown, HiPotion, Tent],
            BranBalShop => [6, 129, PhoenixDown, HiPotion, Tent],
            // On the way in, replenish battle supplies. Save the armour
            // purchase for the return trip after collecting the mirrors.
            IpsenShop when scenario == 10510 => [PhoenixDown, HiPotion],
            IpsenShop => [GaiaGear, HiPotion, PhoenixDown],
            EstoGazaShop => [76, 5, 53, PhoenixDown, HiPotion],
            // Magic is sealed inside the ruins. Protect all four party members
            // against confusion before upgrading the casters' weapons.
            OeilvertShop when session.Progress.Party.Slots.Contains(7) => [141, 125, 85, HiPotion, PhoenixDown, 22, 242, 248, 106, 182, 75, 66, 159, Tent],
            OeilvertShop => [22, 141, 125, 242, 248, HiPotion, PhoenixDown, 106, 85, 182, 75, 66, 159, Tent],
            _ => []
        };
        int budget = session.Progress.Gil;
        if (shop == DaguerreoWeaponShop)
        {
            // Leave enough gil to replenish supplies at the neighbouring counter.
            budget -= DaguerreoSupplyReserve;
        }
        foreach (int id in priorities)
        {
            if (shop == OeilvertShop)
            {
                budget = OeilvertBudget(session, id);
            }
            if (session.Catalog.Shops[shop].Contains(id) && session.Catalog.Items[id].Price <= budget && MissingStock(session.Progress, shop, id, session.State.Map, scenario) > 0)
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
        int equipped = shop is LindblumShop or CleyraWeaponShop or OccupiedLindblumShop or VillageWeaponShop or MadainShop or OeilvertShop or EstoGazaShop or IpsenShop or BranBalShop or DaguerreoWeaponShop ? progress.Party.Members.Count(member => member.Equipment.Contains(item)) : 0;
        return StockTarget(shop, item, field, scenario) - progress.ItemCount(item) - equipped;
    }

    private static int SupplyBudget(Ff9Session session, int shop, int item)
    {
        int budget = session.Progress.Gil;
        int nextShop = (shop, session.State.Map) switch
        {
            (CleyraItemShop, 1104) => CleyraWeaponShop,
            (VillageItemShop, _) => VillageWeaponShop,
            _ => -1
        };
        if (shop == DaguerreoItemShop && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 11765)
        {
            return ReserveBudget(session, item, budget, [(PhoenixDown, 32), (HiPotion, 15), (Tent, 7)]);
        }
        if (shop == DaguerreoItemShop && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) is 11615 or 11620 or 11660)
        {
            // Reserve enough for the subsequent guardians. A full stack of
            // Hi-Potions can otherwise take the budget for revivals and camp.
            int scenario = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals);
            int tents = StockTarget(shop, Tent, session.State.Map, scenario);
            return ReserveBudget(session, item, budget, [(Tent, tents), (PhoenixDown, 36)]);
        }
        if (nextShop < 0)
        {
            return budget;
        }
        // Keep enough for the next shop's upgrade. Vivi needs the Ice Staff
        // before leaving Cleyra to exploit the serpents' weakness to ice.
        if (GearPurchase(session, nextShop) is >= 0 and var weapon)
        {
            budget -= session.Catalog.Items[weapon].Price;
        }
        if (shop == CleyraItemShop)
        {
            return budget;
        }
        // The descent through the tree needs feathers against the undead even if
        // the mountain encounter consumes the ordinary revival reserve.
        return ReserveBudget(session, item, budget, [(242, 3), (PhoenixDown, 20), (HiPotion, 12), (Potion, 20)]);
    }

    private static int ReserveBudget(Ff9Session session, int item, int budget, ReadOnlySpan<(int Item, int Count)> essentials)
    {
        foreach ((int id, int count) in essentials)
        {
            if (id == item)
            {
                break;
            }
            int missing = Math.Max(0, count - session.Progress.ItemCount(id));
            budget -= missing * session.Catalog.Items[id].Price;
        }
        return budget;
    }

    private static int SupplyPurchase(Ff9Session session, int shop, int scenario = 0)
    {
        if (shop == DaguerreoItemShop && session.Progress.ItemCount(Antidote) == 0 &&
            PartyMenu.Members(session.Progress).Any(member => (member.Status & (int)BattleCondition.Venom) != 0) &&
            session.Catalog.Shops[shop].Contains(Antidote) && session.Progress.Gil >= session.Catalog.Items[Antidote].Price)
        {
            return Antidote;
        }
        if (shop == DaguerreoItemShop && scenario == 11765 && session.Progress.ItemCount(Tent) < 7 && session.Catalog.Shops[shop].Contains(Tent) && SupplyBudget(session, shop, Tent) >= session.Catalog.Items[Tent].Price)
        {
            return Tent;
        }
        foreach (int item in session.Catalog.Shops[shop])
        {
            int target = StockTarget(shop, item, session.State.Map, scenario);
            if (target > 1 && session.Progress.ItemCount(item) < target && SupplyBudget(session, shop, item) >= session.Catalog.Items[item].Price)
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

    private static int TradeIn(Ff9Session session, int shop, int scenario)
    {
        // Keep equipped items and unique finds. Sell older shop gear one piece
        // at a time until the weapon and supplies for the next journey are covered.
        int shortfall = -session.Progress.Gil;
        ReadOnlySpan<int> purchases = shop switch
        {
            VillageItemShop => [Potion, HiPotion, PhoenixDown, 242],
            DaguerreoItemShop => [PhoenixDown, HiPotion, Tent],
            OeilvertShop => [22, 141, 125, PhoenixDown, HiPotion],
            _ => [6, 129, PhoenixDown, HiPotion, Tent]
        };
        foreach (int id in purchases)
        {
            shortfall += Math.Max(0, MissingStock(session.Progress, shop, id, session.State.Map, scenario)) * session.Catalog.Items[id].Price;
        }
        if (shortfall > 0)
        {
            ReadOnlySpan<int> spare = session.State.Map switch
            {
                1460 => [3, 17, 16, 151, 149, 112, 90, 116, 88],
                2706 => [5, 157, 125, 106],
                2250 => [3, 4, 70, 72, 116, 150, 154],
                2803 => [1, 2, 16, 57, 70, 73, 88, 89, 102, 112, 114, 137, 149, 150, 178, 125, 92, 117, 199],
                _ => [20, 159, 64, 75, 4, 9, 114, 57, 102, 92, 154, 106, 157, 17, 3, 118, 116, 117, 73, 137, 178, 2, 16, 1, 70, 149, 150, 125]
            };
            foreach (int id in spare)
            {
                // Keep a spare vest for transferring Gaia Gear and one set of
                // headgear and armlets for the new party members.
                int reserve = id switch
                {
                    154 => 1,
                    90 or 116 when shop == VillageItemShop => 1,
                    92 => 2,
                    _ => 0
                };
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
            (2802, 11765, DaguerreoWeaponShop) => GearPurchase(session, menu.Shop),
            (2803, 11100 or 11615 or 11620 or 11660 or 11765, DaguerreoItemShop) => SupplyPurchase(session, menu.Shop, scenario),
            (2504, 10510 or 10600, IpsenShop) => GearPurchase(session, menu.Shop),
            (2303, 9950, EstoGazaShop) => GearPurchase(session, menu.Shop),
            (2250, 9700, OeilvertShop) => GearPurchase(session, menu.Shop),
            (354, 2610, WeaponShop) => WeaponPurchase(session),
            (562, 3700, LindblumShop) => GearPurchase(session, LindblumShop),
            (1106, 4860, CleyraWeaponShop) => GearPurchase(session, CleyraWeaponShop),
            (1309, 5670, OccupiedLindblumShop) or (1456, 6208, VillageWeaponShop) or (1600, 6890, MadainShop) => GearPurchase(session, menu.Shop),
            (1104, 4860, CleyraItemShop) or (1307, 5670, CleyraItemShop) or (1460, 6208, VillageItemShop) or (1509, 6800, CleyraItemShop) => SupplyPurchase(session, menu.Shop),
            (355, 2610, ItemShop) or (602, 3700, DragonGateShop) or (912, 4450, DragonGateShop) or (1054, 4700, CleyraItemShop) => SupplyPurchase(session, menu.Shop),
            _ => -1
        };
        int sale = (field.Map, scenario, menu.Shop) is (2655, 10903, BranBalShop) or (2706, 10960, BranBalShop) or (1460, 6208, VillageItemShop) or (2803, 11615, DaguerreoItemShop) or (2250, 9700, OeilvertShop) ? TradeIn(session, menu.Shop, scenario) : -1;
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
            return Press(menu.ChoosingMode ? 0x20 : Ff9Session.CancelButton);
        }
        ShopOffer[] offers = menu.Offers(session.Catalog, session.Progress);
        int target = Array.FindIndex(offers, offer => offer.Item == item);
        if (target < 0 || offers[target].Limit(session.Progress) == 0)
        {
            return Press(Ff9Session.CancelButton);
        }
        if (menu.ChoosingMode)
        {
            return Press(Ff9Session.ConfirmButton);
        }
        if (menu.Cursor != target)
        {
            if (menu.Selling && menu.Quantity == 0 && target % 2 != menu.Cursor % 2)
            {
                return Press(menu.Cursor % 2 != 0 || menu.Cursor + 1 == offers.Length ? 0x80 : 0x20);
            }
            return Press(menu.Quantity > 0 ? Ff9Session.CancelButton : 0x40);
        }
        int needed = sale >= 0 ? 1 : Math.Min(MissingStock(session.Progress, menu.Shop, item, field.Map, scenario), offers[target].Limit(session.Progress));
        if (sale < 0 && menu.Shop == DaguerreoWeaponShop && session.Catalog.Items[item].Price > 0)
        {
            needed = Math.Min(needed, (session.Progress.Gil - DaguerreoSupplyReserve) / session.Catalog.Items[item].Price);
        }
        if (sale < 0 && menu.Shop == OeilvertShop && session.Catalog.Items[item].Price > 0)
        {
            needed = Math.Min(needed, OeilvertBudget(session, item) / session.Catalog.Items[item].Price);
        }
        if (sale < 0 && menu.Shop is VillageItemShop or CleyraItemShop or DaguerreoItemShop && session.Catalog.Items[item].Price > 0)
        {
            needed = Math.Min(needed, SupplyBudget(session, menu.Shop, item) / session.Catalog.Items[item].Price);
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
}
