using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private static WorldState CaptureRagnarokCactuarDrawPhase(WorldState state)
    {
        // 5472C0 draws before 54E730 advances the Cactuar process.
        static NativeRagnarokWorldRuntimeState Capture(NativeRagnarokWorldRuntimeState runtime)
        {
            return runtime with { CactuarDrawPhase = runtime.Cactuar?.Phase };
        }
        if (state.NativeRagnarokRuntime is { } ragnarok)
        {
            return state with { NativeRagnarokRuntime = Capture(ragnarok) };
        }
        if (state.NativeCarRuntime is { RagnarokObjects: { } carObjects } car)
        {
            return state with { NativeCarRuntime = car with { RagnarokObjects = Capture(carObjects) } };
        }
        if (state.NativeFootRuntime is { ParkedCar: { Car.RagnarokObjects: { } parkedObjects } parked } foot)
        {
            return state with { NativeFootRuntime = foot with { ParkedCar = parked with { Car = parked.Car with { RagnarokObjects = Capture(parkedObjects) } } } };
        }
        return state;
    }

    private WorldState StepRagnarokCactuar(WorldState state, ref NativeWorldSalaryState salary)
    {
        NativeRagnarokWorldRuntimeState runtime = state.NativeRagnarokRuntime!;
        NativeCactuarWorldState? cactuar = runtime.Cactuar;
        if (cactuar is null || runtime.Transfer is not null || NativeWorldEntryControl.DelayAfterCallback(state.Frame, 0) > 0)
        {
            return state;
        }
        int index = runtime.Objects.Select((item, index) => (item, index)).Single(pair => pair.item.ShapeId == 94).index;
        NativeRagnarokWorldObject body = runtime.Objects[index];
        NativeWorldForestState forest = state.NativeFootRuntime?.Forest ?? runtime.Forest ?? throw new NotSupportedException("Ragnarok Cactuar requires the retained original shared random/particle owner.");
        if (state.NativeFootRuntime is not null && cactuar.CanContact && TryPrepareCactuarContact(state, RagnarokProjection(state), body.Position, ref salary))
        {
            return state;
        }
        NativeWorldPathPosition? seed = cactuar.Phase == 0 ? runtime.Allocation.Objects[index].Position : null;
        (cactuar, forest, NativeWorldPathPosition? spawn) = AdvanceCactuar(cactuar, forest, body.Position, seed, runtime.GroundCache);
        if (spawn is { } placement)
        {
            body = body with { Position = placement, Pitch = 0, Yaw = 0, Roll = 0 };
        }
        runtime = runtime with { Cactuar = cactuar, Forest = forest, Objects = runtime.Objects.SetItem(index, body) };
        NativeFootWorldRuntimeState? foot = state.NativeFootRuntime;
        if (foot is not null)
        {
            foot = foot with { Forest = forest };
        }
        return state with { NativeRagnarokRuntime = runtime, NativeFootRuntime = foot };
    }
}
