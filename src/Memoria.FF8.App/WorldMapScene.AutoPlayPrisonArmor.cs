using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record WorldPrisonArmorRoute((int X, int Z)[] Approach, (int X, int Z) TrainingEnd, bool HasArmorGround);

internal sealed partial class WorldMapScene
{
    private const byte PrisonArmorPortal = 40;
    private const ushort PrisonArmorFormation = 548;

    internal WorldPrisonArmorRoute ReadAutoPlayPrisonArmorRoute(bool returning = false, bool seaside = false)
    {
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } foot)
        {
            throw new NotSupportedException("Prison armor training requires a native walking world owner.");
        }
        int stride = seaside ? 128 : 512;
        int sampleDistance = seaside ? 32 : 128;
        const int maximumPositions = 8192;
        byte disc = session.State.DiscProcess!.SavedDisc204;
        WorldState origin = State;
        ushort story = WorldEntryVariables.Read(session.State).StoryWord;
        byte permission = NativeWorldTerrain.PermissionMask(foot.EntityType);
        int radius = NativeWorldTerrain.ProbeRadius(foot.EntityType);
        (int X, int Z) start = (origin.X, origin.Z);
        WorldSpawn spawn = assets.Spawns[PrisonArmorPortal];
        (int X, int Z) originGrid = seaside ? (44_928, 67_072) : (spawn.X, spawn.Z);
        (int X, int Z) portal = ReadTrainingPortal(PrisonArmorPortal);
        WorldPrisonArmorRoute? fallback = null;
        (int X, int Z)[] directions = [(1, 0), (0, 1), (-1, 0), (0, -1)];
        Dictionary<(int X, int Z), (int X, int Z)> previous = new() { [start] = start };
        Dictionary<(int X, int Z), WorldGroundSelection?> terrain = [];
        Queue<(int X, int Z)> frontier = new();
        int baseX = originGrid.X + stride * (int)Math.Floor((start.X - originGrid.X) / (double)stride);
        int baseZ = originGrid.Z + stride * (int)Math.Floor((start.Z - originGrid.Z) / (double)stride);
        var nearby = from x in Enumerable.Range(-1, 4)
                     from z in Enumerable.Range(-1, 4)
                     select (X: baseX + x * stride, Z: baseZ + z * stride);
        foreach (var point in nearby.OrderBy(point => DistanceSquared(point.X, point.Z, start)))
        {
            if (point == start || WalkableConnector(start, point))
            {
                previous[point] = start;
                frontier.Enqueue(point);
            }
        }
        if (frontier.Count == 0)
        {
            frontier.Enqueue(start);
        }
        while (previous.Count < maximumPositions && frontier.TryDequeue(out var point))
        {
            if (returning && DistanceSquared(point.X, point.Z, portal) <= 512L * 512 && WalkableConnector(point, portal))
            {
                return BuildRoute(point, portal, false);
            }
            if (!returning && TrainingGround(point.X, point.Z) is { } ground && (fallback is null || ground.Formations.Contains(PrisonArmorFormation)))
            {
                foreach ((int x, int z) in directions)
                {
                    int trainingDistance = seaside ? 512 : 768;
                    if (!WalkableSegment(point, x, z, trainingDistance))
                    {
                        continue;
                    }
                    var samples = Enumerable.Range(1, trainingDistance / sampleDistance)
                        .Select(step => TrainingGround(point.X + x * sampleDistance * step, point.Z + z * sampleDistance * step)).ToArray();
                    var end = (point.X + x * trainingDistance, point.Z + z * trainingDistance);
                    if (ground.Formations.Contains(PrisonArmorFormation) && samples.All(sample => sample?.Formations.Contains(PrisonArmorFormation) == true))
                    {
                        return BuildRoute(point, end, true);
                    }
                    if (fallback is null && samples.All(sample => sample is not null))
                    {
                        fallback = BuildRoute(point, end, false);
                    }
                }
            }
            foreach ((int x, int z) in directions)
            {
                var next = (X: point.X + x * stride, Z: point.Z + z * stride);
                if (!previous.ContainsKey(next) && WalkableSegment(point, x, z, stride))
                {
                    previous.Add(next, point);
                    frontier.Enqueue(next);
                }
            }
        }
        return (!seaside ? fallback : null) ?? throw new NotSupportedException("No native training or castle return route was found for the current walking world owner.");

        WorldPrisonArmorRoute BuildRoute((int X, int Z) end, (int X, int Z) destination, bool armor)
        {
            List<(int X, int Z)> path = [end];
            while (end != start)
            {
                end = previous[end];
                path.Add(end);
            }
            path.Reverse();
            return new(path.ToArray(), destination, armor);
        }

        WorldGroundSelection? Ground(int x, int z)
        {
            if (!terrain.TryGetValue((x, z), out WorldGroundSelection? selected))
            {
                selected = assets.LookupNativeGround(x, z, replacements, []);
                terrain.Add((x, z), selected);
            }
            return selected;
        }

        bool Walkable(int x, int z, WorldGround prior) => Ground(x, z) is { Ground: var candidate } &&
            (candidate.Triangle.VertexFlags & permission) != 0 &&
            NativeWorldTerrain.CanSelectUncachedGround(prior.Triangle.GroundType, candidate.Triangle.GroundType, Math.Abs((int)candidate.Height - (int)prior.Height));

        bool WalkableSegment((int X, int Z) position, int stepX, int stepZ, int distance)
            => WalkableConnector(position, (position.X + stepX * distance, position.Z + stepZ * distance), sampleDistance);

        bool WalkableConnector((int X, int Z) from, (int X, int Z) to, int interval = 32)
        {
            if (Ground(from.X, from.Z) is not { Ground: var prior })
            {
                return false;
            }
            int dx = to.X - from.X;
            int dz = to.Z - from.Z;
            int samples = (Math.Max(Math.Abs(dx), Math.Abs(dz)) + interval - 1) / interval;
            for (int step = 1; step <= samples; step++)
            {
                int x = from.X + dx * step / samples;
                int z = from.Z + dz * step / samples;
                if (!Walkable(x, z, prior) || !Walkable(x + radius, z, prior) || !Walkable(x - radius, z, prior) || !Walkable(x, z + radius, prior) || !Walkable(x, z - radius, prior))
                {
                    return false;
                }
                prior = Ground(x, z)!.Ground;
                if (Ground(x, z) is { Ground.Triangle: { FieldEntrance: true } triangle } &&
                    SelectAutoPlayEntrance(origin with { X = x, Z = z }, triangle.TextureFlags, story, foot.EntityType) is not null)
                {
                    return false;
                }
            }
            return true;
        }

        NativeWorldEncounterDefinition? TrainingGround(int x, int z) => Ground(x, z) is { Ground.Triangle: var triangle } &&
            assets.ReadRandomEncounterDefinition(x, z, triangle.GroundType, disc) is { Rate: > 0 } encounter ? encounter : null;
    }

    internal PlayerAction PlanAutoPlayPrisonArmorTraining(WorldPrisonArmorRoute route, bool returning, ref int? waypoint)
    {
        int last = route.Approach.Length - 1;
        (int X, int Z) current = (State.X, State.Z);
        int target = waypoint ?? 0;
        (int X, int Z) point = target > last ? route.TrainingEnd : route.Approach[target];
        if (DistanceSquared(point.X, point.Z, current) <= 64L * 64)
        {
            target = target == last + 1 ? returning ? target : last : target + 1;
        }
        waypoint = target;
        point = target > last ? route.TrainingEnd : route.Approach[target];
        return MoveTowardTrainingPoint(point.X, point.Z);
    }
}
