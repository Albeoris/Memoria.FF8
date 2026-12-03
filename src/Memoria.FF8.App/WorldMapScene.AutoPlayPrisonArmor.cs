using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record WorldPrisonArmorRoute((int X, int Z)[] Approach, (int X, int Z) TrainingEnd);

internal sealed partial class WorldMapScene
{
    private const byte PrisonArmorPortal = 40;
    private const ushort PrisonArmorFormation = 548;

    internal WorldPrisonArmorRoute ReadAutoPlayPrisonArmorRoute()
    {
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } foot)
        {
            throw new NotSupportedException("Prison armor training requires a native walking world owner.");
        }
        const int stride = 512;
        const int sampleDistance = 128;
        const int maximumPositions = 8192;
        byte disc = session.State.DiscProcess!.SavedDisc204;
        WorldState origin = State;
        ushort story = WorldEntryVariables.Read(session.State).StoryWord;
        byte permission = NativeWorldTerrain.PermissionMask(foot.EntityType);
        int radius = NativeWorldTerrain.ProbeRadius(foot.EntityType);
        WorldSpawn spawn = assets.Spawns[PrisonArmorPortal];
        (int X, int Z) start = (spawn.X, spawn.Z);
        (int X, int Z)[] directions = [(1, 0), (0, 1), (-1, 0), (0, -1)];
        Dictionary<(int X, int Z), (int X, int Z)> previous = new() { [start] = start };
        Dictionary<(int X, int Z), WorldGroundSelection?> terrain = [];
        Queue<(int X, int Z)> frontier = new([start]);
        while (previous.Count < maximumPositions && frontier.TryDequeue(out var point))
        {
            if (IsArmorGround(point.X, point.Z))
            {
                foreach ((int x, int z) in directions)
                {
                    const int trainingDistance = 768;
                    if (WalkableSegment(point, x, z, trainingDistance) &&
                        Enumerable.Range(1, trainingDistance / sampleDistance).All(step => IsArmorGround(point.X + x * sampleDistance * step, point.Z + z * sampleDistance * step)))
                    {
                        List<(int X, int Z)> path = [point];
                        while (point != start)
                        {
                            point = previous[point];
                            path.Add(point);
                        }
                        path.Reverse();
                        return new(path.ToArray(), (path[^1].X + x * trainingDistance, path[^1].Z + z * trainingDistance));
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
        throw new NotSupportedException("No walkable native route to the prison armor encounter was found from its castle portal.");

        WorldGroundSelection? Ground(int x, int z)
        {
            if (!terrain.TryGetValue((x, z), out WorldGroundSelection? selected))
            {
                selected = assets.LookupNativeGround(x, z, replacements, []);
                terrain.Add((x, z), selected);
            }
            return selected;
        }

        bool Walkable(int x, int z) => Ground(x, z) is { Ground.Triangle: var triangle } && (triangle.VertexFlags & permission) != 0;

        bool WalkableSegment((int X, int Z) position, int stepX, int stepZ, int distance)
        {
            for (int step = sampleDistance; step <= distance; step += sampleDistance)
            {
                int x = position.X + stepX * step;
                int z = position.Z + stepZ * step;
                if (!Walkable(x, z) || !Walkable(x + radius, z) || !Walkable(x - radius, z) || !Walkable(x, z + radius) || !Walkable(x, z - radius))
                {
                    return false;
                }
                if (Ground(x, z) is { Ground.Triangle: { FieldEntrance: true } triangle } &&
                    SelectAutoPlayEntrance(origin with { X = x, Z = z }, triangle.TextureFlags, story, foot.EntityType) is not null)
                {
                    return false;
                }
            }
            return true;
        }

        bool IsArmorGround(int x, int z) => Ground(x, z) is { Ground.Triangle: var triangle } &&
            assets.ReadRandomEncounterDefinition(x, z, triangle.GroundType, disc) is { Rate: > 0 } encounter && encounter.Formations.Contains(PrisonArmorFormation);
    }

    internal PlayerAction PlanAutoPlayPrisonArmorTraining(WorldPrisonArmorRoute route, bool returning, ref int? waypoint)
    {
        if (returning && waypoint == -1)
        {
            (int x, int z) = ReadTrainingPortal(PrisonArmorPortal);
            return MoveTowardTrainingPoint(x, z);
        }
        int last = route.Approach.Length - 1;
        (int X, int Z) current = (State.X, State.Z);
        int target = waypoint ?? Enumerable.Range(0, route.Approach.Length).MinBy(index => DistanceSquared(route.Approach[index].X, route.Approach[index].Z, current));
        (int X, int Z) point = target > last ? route.TrainingEnd : route.Approach[target];
        if (DistanceSquared(point.X, point.Z, current) <= 96L * 96)
        {
            target = returning ? target - 1 : target == last + 1 ? last : target + 1;
        }
        waypoint = target;
        point = target < 0 ? ReadTrainingPortal(PrisonArmorPortal) : target > last ? route.TrainingEnd : route.Approach[target];
        return MoveTowardTrainingPoint(point.X, point.Z);
    }
}
