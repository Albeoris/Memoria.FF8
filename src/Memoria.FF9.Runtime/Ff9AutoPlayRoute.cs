using System.Numerics;

namespace Memoria.FF9.Runtime;

/// <summary>Story objectives identify field interactions. Only the player controller can approach and activate them.</summary>
internal static class Ff9AutoPlayRoute
{
    internal static FieldInput? ScriptInput(Ff9Session session, int scenario)
    {
        int id = session.Machine.ControlId;
        int? tag = session.Machine.Find(id)?.Tag;
        if ((session.State.Map, scenario, tag) is (115, 1155, 15) or (307, 2525, 45) or (504, 2910, 11) && !session.State.Actors[id].Pathing)
        {
            return new FieldInput(0x10, 0, 1);
        }
        if ((session.State.Map, scenario, tag) is (207, 2060, 50) or (404, 2700, 13) && !session.State.Actors[id].Pathing)
        {
            return new FieldInput(0x40, 0, -1);
        }
        return null;
    }

    private const int Potion = 236;
    private const int PotionTarget = 15;

    private static bool NeedsPotions(Ff9Session session)
    {
        return session.Progress.ItemCount(Potion) < PotionTarget && session.Progress.Gil >= session.ItemPrice(Potion);
    }

    internal static FieldInput ShopInput(Ff9Session session, ShopMenu menu, int scenario)
    {
        FieldState field = session.State;
        FieldInput Press(int button) => (field.LastButtons & button) == 0 ? new FieldInput(button) : default;
        if (field.Map != 355 || scenario != 2610 || menu.Selling || !NeedsPotions(session))
        {
            return Press(Ff9Session.CancelButton);
        }

        ShopOffer[] offers = session.ShopOffers;
        int target = Array.FindIndex(offers, offer => offer.Item == Potion);
        if (target < 0 || offers[target].Limit(session.Progress) == 0)
        {
            return Press(Ff9Session.CancelButton);
        }
        if (menu.Cursor != target)
        {
            return Press(menu.Quantity > 0 ? Ff9Session.CancelButton : 0x40);
        }
        int needed = Math.Min(PotionTarget - session.Progress.ItemCount(Potion), offers[target].Limit(session.Progress));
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

    internal static bool WatchEvent(FieldState field, int scenario)
    {
        return field.Map == 350 && scenario == 2600 && field.ActiveTimeEventIcon > 0;
    }

    internal static FieldInput WorldInput(Ff9Session session, WorldState world, int scenario, FieldInput confirm)
    {
        FieldState field = session.State;
        (int X, int Z, int Tag) goal = (field.Map, scenario) switch
        {
            (9000, 2411) => (306700, -203720, 0x9895),
            (9011, 2540) => (280448, -206717, 0x9989),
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
        Vector3 position = field.Actors[session.Machine.ControlId].Position;
        return world.Steer(goal.X - position.X, goal.Z - position.Z);
    }

    internal static Vector3? Destination(FieldState field, int scenario)
    {
        return (field.Map, scenario) switch
        {
            (116, 1155) => field.Actors.GetValueOrDefault(2)?.Position,
            (153, 1190) when field.Actors.ContainsKey(3) => new Vector3(-1648, -616, 242),
            (154, 1190) => new Vector3(0, -5, -4620),
            (164, 1190) => new Vector3(472, -13309, 2170),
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
            (350, 2610) when NeedsPotions(session) => "23/2",
            (350, 2610 or 2640) => "18/2",
            (350, 2650) => "25/3",
            (350, 2660) => "22/2",
            (351, 2610 or 2640) => "18/2",
            (351, 2650) => "16/2",
            (352, 2610) => "19/3",
            (352, 2640) => "14/2",
            (354, 2610) => "10/2",
            (355, 2610) when NeedsPotions(session) => "16/3",
            (355, 2610) => "17/2",
            (404, 2700) when position.Y < -500 => "4/3",
            (404, 2700 or 2710 or 2711) => "6/2",
            (406, 2710 or 2711) => "8/2",
            (407, 2711) => "20/2",
            (408, 2711) => "14/2",
            (403, 2730) => "9/2",
            (402, 2730) => "9/2",
            (455, 2800 or 2805) => "6/2",
            (455, 2810) => "7/2",
            (456, 2800) => "4/2",
            (457, 2805) => "4/3",
            (504, 2910) => "14/3",
            _ => null
        };
    }
}
