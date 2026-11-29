using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private bool TryPrepareCactuarContact(WorldState state, NativeWorldPathProjectionCertificate projection, NativeWorldPathPosition position, ref NativeWorldSalaryState salary)
    {
        if (!projection.IsNear(position))
        {
            return false;
        }
        NativeWorldPathWords player = projection.RelativeWords(projection.Origin);
        NativeWorldPathWords target = projection.RelativeWords(position);
        int x = unchecked((short)(player.X - target.X));
        int z = unchecked((short)(player.Z - target.Z));
        if (unchecked((uint)(x * x + z * z)) >= 40000)
        {
            return false;
        }
        // 54E730 returns a formation WORD to the same 53FAC0 battle transition as 541C80.
        RandomEncounterSessionState encounters = salary.RandomEncounters ?? new(false, NativeRandomEncounterState.FromColdProcess(), null);
        salary = salary with { RandomEncounters = encounters with { Pending = new(SceneKind.WorldMap, session.State.FieldId, state.Frame, 712, AllocationProgramSha256) } };
        return true;
    }

    private (NativeCactuarWorldState Cactuar, NativeWorldForestState Forest, NativeWorldPathPosition? Spawn) AdvanceCactuar(NativeCactuarWorldState cactuar, NativeWorldForestState forest, NativeWorldPathPosition position, NativeWorldPathPosition? spawnSeed, NativeWorldGroundCacheState? groundCache)
    {
        NativeWorldPathPosition? spawn = null;
        if (cactuar.Phase == 0)
        {
            forest = forest.DrawRandom(assets.ForestTables.Random, out byte x);
            forest = forest.DrawRandom(assets.ForestTables.Random, out byte z);
            NativeWorldPathPosition seed = spawnSeed!.Value;
            NativeWorldPathPosition proposed = seed with { X = unchecked(seed.X + 16 * x), Z = unchecked(seed.Z - 16 * z) };
            WorldGroundSelection? selected = null;
            bool? admission = null;
            foreach (NativeWorldGroundAlternative alternative in groundCache!.Alternatives)
            {
                WorldGroundSelection? candidate = assets.LookupNativeGround(proposed.X, -proposed.Z, replacements, alternative.Entries);
                bool admit = candidate is not null && candidate.Identity != alternative.CurrentGround && candidate.Ground.Triangle.GroundType == 8;
                if (admission is bool prior && (prior != admit || admit && selected != candidate))
                {
                    throw new NotSupportedException("Native Cactuar proposal differs across retained ground-cache alternatives.");
                }
                admission = admit;
                selected = candidate;
            }
            if (admission!.Value)
            {
                spawn = proposed with { Y = -(int)selected!.Ground.Height };
            }
        }
        cactuar = cactuar.Advance(spawn is not null, out bool emit);
        if (emit)
        {
            forest = forest.EmitCactuarBurst(spawn ?? position, assets.ForestTables.Random, assets.ForestTables.Effects);
        }
        return (cactuar, forest, spawn);
    }
}
