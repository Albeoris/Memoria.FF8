using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private WorldState StepGardenCactuar(WorldState state, ref NativeWorldSalaryState salary)
    {
        NativeGardenWorldRuntimeState garden = state.NativeGardenRuntime!;
        NativeCactuarWorldState? cactuar = garden.Cactuar;
        if (cactuar is null || NativeWorldEntryControl.DelayAfterCallback(state.Frame, 0) > 0 || garden.Transfer is { Counter: < 31 })
        {
            return state;
        }
        int index = garden.Allocation.CactuarIndex;
        NativeGardenWorldObject body = garden.Objects[index];
        NativeWorldForestState forest = state.NativeFootRuntime?.Forest ?? garden.Forest;
        if (state.NativeFootRuntime is not null && cactuar.CanContact && TryPrepareCactuarContact(state, GardenProjection(state), body.Position, ref salary))
        {
            return state;
        }
        (cactuar, forest, NativeWorldPathPosition? spawn) = AdvanceCactuar(cactuar, forest, body.Position, garden.Allocation.CactuarLoadPosition, garden.GroundCache);
        if (spawn is { } placement)
        {
            body = body with { Position = placement, RotationX = 0, RotationY = 0, RotationZ = 0 };
        }
        garden = garden with { Cactuar = cactuar, Forest = forest, Objects = garden.Objects.SetItem(index, body) };
        NativeFootWorldRuntimeState? foot = state.NativeFootRuntime;
        if (foot is not null)
        {
            foot = foot with { Forest = forest };
        }
        return state with { NativeGardenRuntime = garden, NativeFootRuntime = foot };
    }
}
