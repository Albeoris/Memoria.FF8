using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private const byte KashkabaldCastlePortal = 43;
    private const byte CastlePortalShape = 92;
    private const ushort KashkabaldCactuarFormation = 677;
    private (int X, int Z)[]? autoPlayTrainingWalk;
    private int autoPlayTrainingEndpoint;

    internal PlayerAction PlanAutoPlayEncounterTraining(bool completed)
    {
        if (State.NativeFootRuntime is not { EntityType: 0 or 1 } foot)
        {
            throw new NotSupportedException("Castle defense training requires the original walking world owner.");
        }
        if (completed)
        {
            NativeTrainWorldObject portal = WorldEventStaticAllocation(State).Objects.Single(item => item.ShapeId == CastlePortalShape && item.CoordinateIndex == KashkabaldCastlePortal);
            return WorldNavigationGuide.Next(State, portal.Position.X, -portal.Position.Z);
        }
        autoPlayTrainingWalk ??= ReadAutoPlayTrainingWalk(foot);
        (int x, int z) = autoPlayTrainingWalk[autoPlayTrainingEndpoint];
        if (Math.Abs(State.X - x) <= 64 && Math.Abs(State.Z - z) <= 64)
        {
            autoPlayTrainingEndpoint ^= 1;
            (x, z) = autoPlayTrainingWalk[autoPlayTrainingEndpoint];
        }
        return WorldNavigationGuide.Next(State, x, z);
    }

    private (int X, int Z)[] ReadAutoPlayTrainingWalk(NativeFootWorldRuntimeState foot)
    {
        byte disc = session.State.DiscProcess!.SavedDisc204;
        WorldSpawn spawn = assets.Spawns[KashkabaldCastlePortal];
        (int X, int Z)[] headings = [(0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)];
        foreach (var direction in headings)
        {
            int sandySteps = 0;
            for (int step = 1; step <= 24; step++)
            {
                int x = spawn.X + direction.X * 128 * step;
                int z = spawn.Z + direction.Z * 128 * step;
                WorldGroundSelection? ground = assets.LookupNativeGround(x, z, replacements, []);
                if (ground is not { Ground.Triangle: { Water: false } triangle } ||
                    (triangle.VertexFlags & NativeWorldTerrain.PermissionMask(foot.EntityType)) == 0 || step > 2 && triangle.FieldEntrance)
                {
                    break;
                }
                bool sandy = triangle is { GroundType: 8, FieldEntrance: false } &&
                    assets.ReadRandomEncounterDefinition(x, z, triangle.GroundType, disc) is { Rate: > 0 } encounter && encounter.Formations.Contains(KashkabaldCactuarFormation);
                sandySteps = sandy ? sandySteps + 1 : 0;
                if (sandySteps == 8)
                {
                    // NG-083: Select the training walk from the native encounter table and ground.
                    return [(x, z), (x - 6 * 128 * direction.X, z - 6 * 128 * direction.Z)];
                }
            }
        }
        throw new NotSupportedException("No walkable native encounter training segment was found near the castle portal.");
    }
}
