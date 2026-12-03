using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private const byte KashkabaldCastlePortal = 43;
    private const byte GrandidiCastlePortal = 42;
    private const byte CastlePortalShape = 92;
    private (int X, int Z)[]? autoPlayTrainingWalk;
    private int autoPlayTrainingEndpoint;

    internal WorldTerrainRoute ReadAutoPlayChocoboForestRoute(bool alternate)
    {
        // NG-083: The Grandidi coast leads to the original forest entry of world section7.
        int x = alternate ? 17_600 : 98_112;
        int z = alternate ? 22_336 : -48_320;
        ushort story = WorldEntryVariables.Read(session.State).StoryWord;
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } foot ||
            assets.LookupNativeGround(x, z, replacements, []) is not { Ground.Triangle: var target } ||
            SelectAutoPlayEntrance(State with { X = x, Z = z }, target.TextureFlags, story, foot.EntityType)?.Entry.FieldId != (alternate ? 292 : 290) ||
            assets.LookupNativeGround(State.X, State.Z, replacements, []) is not { Ground: var start })
        {
            throw new NotSupportedException("The selected world does not admit the original Chocobo Forest entrance.");
        }
        WorldTerrainRoute route;
        if (alternate && State.Z > 30_000)
        {
            WorldTerrainRoute first = Plan(State.X, State.Z, (int)start.Height, 6_976, 27_200);
            WorldTerrainWaypoint middle = first.Waypoints[^1];
            WorldTerrainRoute second = Plan(middle.X, middle.RawZ, middle.GroundHeight, x, z);
            route = new(first.Waypoints.Concat(second.Waypoints.Skip(1)).ToArray(), first.ExpandedNodes + second.ExpandedNodes, first.ProbeCount + second.ProbeCount, null);
        }
        else
        {
            route = Plan(State.X, State.Z, (int)start.Height, x, z);
        }
        return route;

        WorldTerrainRoute Plan(int originX, int originZ, int height, int targetX, int targetZ)
        {
            WorldTerrainRoute result = WorldTerrainNavigationGuide.Plan(assets, originX, originZ, height, State.ReplacementMask,
                story, targetX, targetZ, grid: 128, padding: 4096, maximumNodes: 25_000);
            if (result.Waypoints.Count < 2)
            {
                throw new NotSupportedException(result.Refusal ?? "The original Chocobo Forest has no certified foot approach.");
            }
            return result;
        }
    }

    internal WorldTerrainRoute ReadAutoPlayMountedRoute((int X, int Z) target)
    {
        NativeChocoboWorldRuntimeState mount = State.NativeChocoboRuntime ?? throw new InvalidOperationException("The selected world has no mounted Chocobo.");
        int height = -mount.Objects.CurrentGroundHeight!.Value;
        ushort story = WorldEntryVariables.Read(session.State).StoryWord;
        WorldTerrainRoute route = WorldTerrainNavigationGuide.Plan(assets, State.X, State.Z, height, State.ReplacementMask,
            story, target.X, target.Z, grid: 128, padding: 1536, maximumNodes: 10_000, simplify: false, entityType: ChocoboEntity);
        if (route.Waypoints.Count < 2)
        {
            route = WorldTerrainNavigationGuide.Plan(assets, State.X, State.Z, height, State.ReplacementMask,
                story, target.X, target.Z, grid: 64, padding: 3584, maximumNodes: 24_000, simplify: false, entityType: ChocoboEntity);
        }

        if (route.Waypoints.Count < 2)
        {
            throw new NotSupportedException($"Mounted advisory point ({target.X}, {target.Z}): {route.Refusal}");
        }
        return route;
    }

    internal WorldTerrainRoute ReadAutoPlayShoreFootRoute((int X, int Z) target, bool approach = false)
    {
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } ||
            assets.LookupNativeGround(State.X, State.Z, replacements, []) is not { Ground: var start })
        {
            throw new NotSupportedException("The selected shore route requires the original walking world owner.");
        }
        ushort story = WorldEntryVariables.Read(session.State).StoryWord;
        WorldTerrainRoute route = WorldTerrainNavigationGuide.Plan(assets, State.X, State.Z, (int)start.Height, State.ReplacementMask,
            story, target.X, target.Z, grid: approach ? 128 : 64, padding: approach ? 3584 : 1536, maximumNodes: approach ? 24_000 : 10_000, simplify: false);
        if (route.Waypoints.Count < 2)
        {
            throw new NotSupportedException($"Shore advisory point ({target.X}, {target.Z}): {route.Refusal}");
        }
        return route;
    }

    internal PlayerAction PlanAutoPlayChocoboForestWalk(WorldTerrainRoute route, ref int waypoint)
    {
        WorldTerrainWaypoint target = route.Waypoints[waypoint];
        if (waypoint < route.Waypoints.Count - 1 && DistanceSquared(target.X, target.RawZ, (State.X, State.Z)) <= 64L * 64)
        {
            target = route.Waypoints[++waypoint];
        }
        return MoveTowardTrainingPoint(target.X, target.RawZ);
    }

    internal PlayerAction PlanAutoPlayCactuarCourse(ref int endpoint)
    {
        const int rawZ = 58_496;
        const int near = 51_072;
        const int far = 51_840;
        byte disc = session.State.DiscProcess!.SavedDisc204;
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } ||
            assets.LookupNativeGround(near, rawZ, replacements, []) is not { Ground.Triangle.GroundType: 8 } ||
            assets.ReadRandomEncounterDefinition(near, rawZ, 8, disc) is not { Rate: > 0 } encounter ||
            !encounter.Formations.Contains((ushort)709) || !encounter.Formations.Contains((ushort)710) || !encounter.Formations.Contains((ushort)711))
        {
            throw new NotSupportedException("The selected island does not admit its native Cactuar training table.");
        }
        int target = endpoint == 0 ? near : far;
        if (DistanceSquared(target, rawZ, (State.X, State.Z)) <= 64L * 64)
        {
            endpoint ^= 1;
            target = endpoint == 0 ? near : far;
        }
        return MoveTowardTrainingPoint(target, rawZ);
    }

    internal PlayerAction PlanAutoPlayHeavenTraining(ref int endpoint)
    {
        const int rawZ = -53_419;
        const int near = 102_900;
        const int far = 103_600;
        byte disc = session.State.DiscProcess!.SavedDisc204;
        // NG-083: The selected Heaven land polygon uses the fixed-level native encounter table.
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } ||
            assets.LookupNativeGround(near, rawZ, replacements, []) is not { Ground.Triangle: { GroundType: 7, VertexFlags: var startFlags } } || (startFlags & 0x80) == 0 ||
            assets.LookupNativeGround(far, rawZ, replacements, []) is not { Ground.Triangle: { GroundType: 7, VertexFlags: var endFlags } } || (endFlags & 0x80) == 0 ||
            assets.ReadRandomEncounterDefinition(near, rawZ, 7, disc) is not { Rate: > 0 } encounter ||
            !encounter.Formations.Distinct().Order().SequenceEqual((ushort[])[690, 691, 692, 693]))
        {
            throw new NotSupportedException("The selected island does not admit its native level training table.");
        }
        int target = endpoint == 0 ? near : far;
        if (DistanceSquared(target, rawZ, (State.X, State.Z)) <= 64L * 64)
        {
            endpoint ^= 1;
            target = endpoint == 0 ? near : far;
        }
        return MoveTowardTrainingPoint(target, rawZ);
    }

    internal PlayerAction PlanAutoPlayMedicineTraining(ref int endpoint)
    {
        const int x = 75_008;
        const int near = -48_624;
        const int far = -48_112;
        byte disc = session.State.DiscProcess!.SavedDisc204;
        // NG-083: The native Trabia strip admits the original field of Snow Lion encounters.
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } ||
            assets.LookupNativeGround(x, near, replacements, []) is not { Ground.Triangle: { GroundType: 9, VertexFlags: var startFlags } } || (startFlags & 0x80) == 0 ||
            assets.LookupNativeGround(x, far, replacements, []) is not { Ground.Triangle: { GroundType: 9, VertexFlags: var endFlags } } || (endFlags & 0x80) == 0 ||
            assets.ReadRandomEncounterDefinition(x, near, 9, disc) is not { Rate: > 0 } encounter || !encounter.Formations.Contains((ushort)609))
        {
            throw new NotSupportedException("The selected coast does not admit its native Snow Lion encounter table.");
        }
        int target = endpoint == 0 ? near : far;
        if (DistanceSquared(x, target, (State.X, State.Z)) <= 64L * 64)
        {
            endpoint ^= 1;
            target = endpoint == 0 ? near : far;
        }
        return MoveTowardTrainingPoint(x, target);
    }

    internal PlayerAction PlanAutoPlayCactuarReturnApproach() => MoveTowardTrainingPoint(34_320, 46_848);

    internal PlayerAction PlanAutoPlayEncounterTraining(bool completed, bool desertPortal)
    {
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } foot)
        {
            throw new NotSupportedException("Castle defense training requires the original walking world owner.");
        }
        byte portalIndex = desertPortal ? KashkabaldCastlePortal : GrandidiCastlePortal;
        if (completed)
        {
            (int portalX, int portalZ) = ReadTrainingPortal(portalIndex);
            return MoveTowardTrainingPoint(portalX, portalZ);
        }
        autoPlayTrainingWalk ??= ReadAutoPlayTrainingWalk(foot, portalIndex);
        (int x, int z) = autoPlayTrainingWalk[autoPlayTrainingEndpoint];
        if (Math.Abs(State.X - NearWrapped(x, State.X, 262144)) <= 64 && Math.Abs(State.Z - NearWrapped(z, State.Z, 196608)) <= 64)
        {
            autoPlayTrainingEndpoint ^= 1;
            (x, z) = autoPlayTrainingWalk[autoPlayTrainingEndpoint];
        }
        return MoveTowardTrainingPoint(x, z);
    }

    private PlayerAction MoveTowardTrainingPoint(int x, int z) =>
        WorldNavigationGuide.Next(State, NearWrapped(x, State.X, 262144), NearWrapped(z, State.Z, 196608));

    private (int X, int Z)[] ReadAutoPlayTrainingWalk(NativeFootWorldRuntimeState foot, byte portalIndex)
    {
        byte disc = session.State.DiscProcess!.SavedDisc204;
        WorldSpawn spawn = assets.Spawns[portalIndex];
        byte trainingGround = portalIndex == KashkabaldCastlePortal ? (byte)8 : (byte)10;
        ushort verifiedFormation = portalIndex == KashkabaldCastlePortal ? (ushort)677 : (ushort)647;
        var portal = ReadTrainingPortal(portalIndex);
        for (int heading = 0; heading < 24; heading++)
        {
            double angle = heading * Math.Tau / 24;
            double dx = Math.Cos(angle) * 128;
            double dz = Math.Sin(angle) * 128;
            int trainingSteps = 0;
            long portalDistance = DistanceSquared(spawn.X, spawn.Z, portal);
            for (int step = 1; step <= 24; step++)
            {
                int x = spawn.X + (int)Math.Round(dx * step);
                int z = spawn.Z + (int)Math.Round(dz * step);
                long distance = DistanceSquared(x, z, portal);
                if (distance < portalDistance)
                {
                    break;
                }
                portalDistance = distance;
                WorldGroundSelection? ground = assets.LookupNativeGround(x, z, replacements, []);
                if (ground is not { Ground.Triangle: var triangle } ||
                    (triangle.VertexFlags & NativeWorldTerrain.PermissionMask(foot.EntityType)) == 0 || step > 2 && triangle.FieldEntrance)
                {
                    break;
                }
                bool training = !triangle.FieldEntrance && triangle.GroundType == trainingGround &&
                    assets.ReadRandomEncounterDefinition(x, z, triangle.GroundType, disc) is { Rate: > 0 } encounter && encounter.Formations.Contains(verifiedFormation);
                trainingSteps = training ? trainingSteps + 1 : 0;
                if (trainingSteps == 8)
                {
                    // NG-083: Select the training walk from the native encounter table and ground.
                    return [(x, z), (spawn.X + (int)Math.Round(dx * (step - 6)), spawn.Z + (int)Math.Round(dz * (step - 6)))];
                }
            }
        }
        throw new NotSupportedException("No walkable native encounter training segment was found near the castle portal.");
    }

    private (int X, int Z) ReadTrainingPortal(byte portalIndex)
    {
        WorldSpawn spawn = assets.Spawns[portalIndex];
        if (WorldEventRagnarokObjects(State) is { } objects)
        {
            return objects.Objects.Where(item => item.ShapeId == CastlePortalShape)
                .Select(item => (item.Position.X, Z: -item.Position.Z))
                .MinBy(point => DistanceSquared(spawn.X, spawn.Z, point));
        }
        if (WorldEventGardenObjects(State) is { } garden)
        {
            return garden.Objects.Where(item => item.ShapeId == CastlePortalShape)
                .Select(item => (item.Position.X, Z: -item.Position.Z))
                .MinBy(point => DistanceSquared(spawn.X, spawn.Z, point));
        }

        NativeTrainWorldObject portal = WorldEventStaticAllocation(State).Objects.Single(item => item.ShapeId == CastlePortalShape && item.CoordinateIndex == portalIndex);
        return (portal.Pose.X, portal.Pose.RawZ);
    }

    private static long DistanceSquared(int x, int z, (int X, int Z) portal)
    {
        long dx = x - NearWrapped(portal.X, x, 262144);
        long dz = z - NearWrapped(portal.Z, z, 196608);
        return dx * dx + dz * dz;
    }
}
