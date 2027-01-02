using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Runtime;

internal static partial class Ff9AutoPlayRoute
{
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
        if (session.State.Map == 1553 && scenario == 6800 && tag == 12 && !session.State.Actors[id].Pathing)
        {
            return NeedsDuelSupplies(session) ? new FieldInput(0x40, 0, -1) : new FieldInput(0x10, 0, 1);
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
            (1509, 6800, 3, _) => 0,
            (1600, 6890, 133, _) => 0,
            (2110, 9330, 8, 109) => 1,
            (2204, 9812, 2, 251) => 2,
            (2204, 9812, 2, 262) => 3,
            (2204, 9812, 2, 252) => 1,
            (2351, 9950, 15, 239) => 1,
            (2800, 11100 or 11615 or 11620 or 11660 or 11765, 24, 111) => 0,
            (2802, 11765, 29, 131) when NeedsLiftRepair(session) => session.State.Actors[19].Position.Y >= 1000 ? 3 : 2,
            (2802, 11765, 29, 131) => session.State.Actors[17].Position.Y >= 1000 ? 3 : 0,
            (2750, 11100 or 11615 or 11620 or 11660 or 11765, 1, 79) => ChangeCrew(session.Progress.Party) ? 1 : 0,
            (2712, 10980, 16, 348) or (2713, 10980, 6, 348) => 0,
            (2655, 10903, 8, 3) or (2706, 10960, 5, 3) => GearPurchase(session, BranBalShop) >= 0 ? 3 : 6,
            (2504, 10510 or 10600, 15, 3) => GearPurchase(session, IpsenShop) >= 0 ? 3 : 6,
            // Think, then push once more when the same choices return.
            (2508, 10540, 8, 227) when repeated => 2,
            (2508, 10540, 8, >= 224 and <= 228) => dialog.TextId - 223,
            (2508, 10540, 8, 229) => 6,
            (2250, 9700, 4, 3) => GearPurchase(session, OeilvertShop) >= 0 ? 3 : 6,
            (2151, 9370, 2, 102 or 103) => 2,
            (2925, 11765 or 11770, 4, 455) => scenario == 11765 && RestockBeforeMemoria(session) ? 3 : NeedsTent(session) ? 1 : 4,
            (2925, 11765 or 11770, 4, 456 or 458) => 0,
            (2916, 11700, 4, 454) when ChangingEquipment(session.Progress) => 2,
            (2905 or 2909 or 2916, _, _, 454 or 455) => NeedsTent(session) ? 1 : dialog.ChoiceCount - 1,
            (2905 or 2909 or 2916, _, _, 458) => 0,
            (1109, 4980, 16, 3) or (1553, 6300, 7, 3) => NeedsTent(session) ? 1 : 6,
            (1109, 4980, 16, 5) => 0,
            _ => null
        };
    }

    internal static bool WatchEvent(FieldState field, int scenario)
    {
        return field.Map is 350 or 356 && scenario == 2600 && field.ActiveTimeEventIcon > 0;
    }

    private static bool TrainingStage(Ff9Session session)
    {
        if (session.State.Map != 2916)
        {
            return false;
        }
        int scenario = BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals);
        // LV5 Death bypasses Earth absorption and Float. Take a normal
        // training encounter before the guardian if Zidane is vulnerable.
        return scenario == 11765 || scenario == 11700 && session.Progress.Party.Find(0)?.Level % 5 == 0 &&
            session.Progress.ItemCount(Tent) > 0 && session.Progress.ItemCount(PhoenixDown) >= 15;
    }

    private static bool TrainAtRestPoint(Ff9Session session)
    {
        // Crystal World awards AP but no experience. Train near the last
        // staircase with a rest point, keeping supplies for the bosses.
        GameProgress progress = session.Progress;
        if (!TrainingStage(session) || progress.Party.Find(0) is not { Level: < 62 } || progress.ItemCount(PhoenixDown) < 15)
        {
            return false;
        }
        // Regeneration keeps most of the party healthy between strikes.
        // Train until another supply trip will cover a full camp budget.
        if (PartyMenu.Members(progress).Count(member => member.HasSupport(SupportAbility.AutoRegen)) >= 3 && progress.Gil < DaguerreoSupplyReserve)
        {
            return true;
        }
        return progress.ItemCount(Tent) >= 3 && (progress.ItemCount(HiPotion) >= 15 || progress.Gil < 3000);
    }

    private static bool NeedsTent(Ff9Session session)
    {
        if (session.Progress.ItemCount(Tent) == 0)
        {
            return false;
        }
        if (session.State.Map == 1109)
        {
            return PartyMenu.Members(session.Progress).Count(member => member.Hp > 0 && NeedsHealing(member)) >= 2;
        }
        if (session.Progress.Party.Find(1) is not { Hp: > 0 } vivi)
        {
            return false;
        }
        // Fill up at the last rest point before a boss or a series of battles.
        if (session.State.Map is 1553 or 2909 or 2925 or 2926 || session.State.Map == 2916 && BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 11700)
        {
            return vivi.Mp < vivi.MaxMp;
        }
        return vivi.Mp < 30;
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
        return (field.Map, scenario, interaction) is (657, 3700, "4/3" or "22/3") or (1202, 5075 or 5120, "14/3" or "16/3") or (1202, 5100, "15/3") or (2504, 10510 or 10600, "15/3") or (2655, 10903, "8/3") or (2706, 10960, "5/3");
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
            (2925, 11765 or 11770) when scenario == 11765 && RestockBeforeMemoria(session) || NeedsTent(session) => new Vector3(-436, 1330, 1831),
            (2916, 11700) when ChangingEquipment(session.Progress) => new Vector3(790, -1131, 1338),
            (2916, 11700 or 11765) when NeedsTent(session) => new Vector3(790, -1131, 1338),
            (2905, 11630 or 11660 or 11765) when NeedsTent(session) => new Vector3(386, 0, 589),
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
            // The reverse exit lies directly below the upper walkway.
            (2903, 11620 or 11660) when RestockBeforeMemoria(session) && field.Actors[session.Machine.ControlId].Position.Y < -500 => new Vector3(59, 0, -50),
            // Walk past the lever prompt to stand on the lift.
            (2802, 11765) when !NeedsLiftRepair(session) && field.Actors[17].Position.Y >= 1000 && field.Actors[session.Machine.ControlId].Position is { X: > -300, Y: > -700 } => new Vector3(-490, 0, 226),
            // Bracing for three consecutive fights requires both the heavier
            // dagger and enough HP for a single physical strike. Stay on the
            // bridge while the party has the means to recover.
            (2604, 10850) when session.Progress.Party.Find(0) is { Level: < 36 } && session.Progress.Gil < 28000 &&
                session.Progress.ItemCount(PhoenixDown) >= 3 && session.Progress.ItemCount(HiPotion) >= 8 =>
                field.Actors[session.Machine.ControlId].Position.X < 2600 ? new Vector3(4850, -775, 7710) : new Vector3(710, -1127, 5050),
            (2916, 11765) when TrainAtRestPoint(session) => field.Actors[session.Machine.ControlId].Position.Z < -450 ? new Vector3(671, -1131, 888) : new Vector3(-1220, -442, -2033),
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
            (1504, 6270 or 6800) when field.Actors[session.Machine.ControlId].Position.X < 3450 && (scenario == 6270 || !NeedsDuelSupplies(session)) => new Vector3(3720, 1642, 94),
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
}
