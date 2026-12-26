using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

internal static partial class Ff9AutoPlayRoute
{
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

            if (world.Control == 9 && scenario is 11100 or 11615 or 11620 or 11660 or 11765 && ChangeCrew(session.Progress.Party))
            {
                return (field.LastButtons & Ff9Session.MenuButton) == 0 ? new FieldInput(Ff9Session.MenuButton) : default;
            }

            // Ipsen needs open ground for landing. The four shrines and the portal use
            // the descent button over their airborne interaction prompts.
            bool toIpsen = scenario == 10400 || scenario == 10600 && GearPurchase(session, IpsenShop) >= 0;
            bool toDaguerreo = scenario is 11100 or 11615 or 11620 or 11660 or 11765 && RestockBeforeMemoria(session);
            Vector2 destination = scenario switch
            {
                _ when toIpsen => new(50000, -119950),
                >= 10600 and < 10620 => new(57280, -155550),
                >= 10620 and < 10640 => new(129179, -29265),
                >= 10640 and < 10660 => new(129602, -231617),
                >= 10660 and < 10680 => new(299263, -94277),
                10700 => new(117048, -82660),
                // From the Invincible's initial position the straight path
                // crosses the mountains. Approach the landing from the north.
                11100 when toDaguerreo && position.X > 180700 => new(180000, -98000),
                _ when toDaguerreo => new(100865, -262400),
                11100 or 11615 or 11620 or 11660 or 11765 => new(196158, -81825),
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
        if ((field.Map == 9007 && scenario == 10600 && GearPurchase(session, IpsenShop) < 0 || field.Map == 9008 && scenario is 11100 or 11615 or 11620 or 11660 or 11765 && !RestockBeforeMemoria(session)) && field.Actors.GetValueOrDefault(6) is { } airshipOnGround)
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
            (9008, 11100 or 11615 or 11620 or 11660 or 11765) => (98048, -262144, 0xa02d),
            (9003, 6130 or 9400) => (244139, -99541, 0x8c75),
            (9003, 9450) => (313344, -64188, 0x8799),
            (9003, 9910) => (96512, -61714, 0x872d),
            (9007, 10400 or 10600) => (50094, -121344, 0x8e19),
            (9005, 9605 or 9615) => (102046, -204249, 0x9831),
            (9003, 6800) when NeedsDuelSupplies(session) => (226135, -60191, 0x876d),
            (9003, 6310 or 6795 or 6800) when position.X >= 220000 => (232350, -50081, 0x8671),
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
}
