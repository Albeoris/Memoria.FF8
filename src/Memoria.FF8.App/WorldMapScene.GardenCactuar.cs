using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private static WorldState CaptureGardenCactuarDrawPhase(WorldState state)
    {
        if (state.NativeChocoboRuntime is { Objects.Cactuar: { } mountedCactuar } mounted)
        {
            return state with { NativeChocoboRuntime = mounted with { Objects = mounted.Objects with { CactuarDrawPhase = mountedCactuar.Phase } } };
        }
        if (state.NativeGardenRuntime is { Cactuar: { } cactuar } garden)
        {
            return state with { NativeGardenRuntime = garden with { CactuarDrawPhase = cactuar.Phase } };
        }
        return state;
    }

    private WorldState StepChocoboCactuar(WorldState state)
    {
        NativeChocoboWorldRuntimeState mounted = state.NativeChocoboRuntime!;
        if (mounted.Objects.Cactuar is null || NativeWorldEntryControl.DelayAfterCallback(state.Frame, 0) > 0)
        {
            return state;
        }
        // 54E730 advances the same actor for entity49, but only foot entities can trigger contact.
        return state with { NativeChocoboRuntime = mounted with { Objects = AdvanceGardenCactuar(mounted.Objects, mounted.Objects.Forest) } };
    }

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
        garden = AdvanceGardenCactuar(garden, forest);
        NativeFootWorldRuntimeState? foot = state.NativeFootRuntime;
        if (foot is not null)
        {
            foot = foot with { Forest = garden.Forest };
        }
        return state with { NativeGardenRuntime = garden, NativeFootRuntime = foot };
    }

    private NativeGardenWorldRuntimeState AdvanceGardenCactuar(NativeGardenWorldRuntimeState garden, NativeWorldForestState forest)
    {
        int index = garden.Allocation.CactuarIndex;
        NativeGardenWorldObject body = garden.Objects[index];
        (NativeCactuarWorldState cactuar, forest, NativeWorldPathPosition? spawn) = AdvanceCactuar(garden.Cactuar!, forest, body.Position, garden.Allocation.CactuarLoadPosition, garden.GroundCache);
        if (spawn is { } placement)
        {
            body = body with { Position = placement, RotationX = 0, RotationY = 0, RotationZ = 0 };
        }
        return garden with { Cactuar = cactuar, Forest = forest, Objects = garden.Objects.SetItem(index, body) };
    }
}
