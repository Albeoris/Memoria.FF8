namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    private static void ValidateCarGardenBody(WorldState world, NativeCarWorldRuntimeState car)
    {
        if (car.GardenObjects is not { } garden)
        {
            return;
        }
        NativeGardenWorldObject foot = garden.Objects[garden.Allocation.FootObjectIndex];
        if (foot.Position != new NativeWorldPathPosition(world.X, world.NativeHeight, -world.Z) || ((foot.RotationY % 4096 + 4096) % 4096) != world.BodyYaw)
        {
            throw new InvalidDataException("Car-allocation Garden foot object differs from the actual controlled body.");
        }
        NativeGardenWorldObject vehicle = garden.Objects[garden.Allocation.SavedCarIndex];
        NativeWorldPathPosition expected = world.NativeFootRuntime?.ParkedCar?.Position ?? new(world.X, world.NativeHeight, -world.Z);
        int yaw = world.NativeFootRuntime?.ParkedCar?.BodyYaw ?? world.BodyYaw;
        if (vehicle.Position != expected || ((vehicle.RotationY % 4096 + 4096) % 4096) != yaw || !NativeWorldForestState.ContentEquals(garden.Forest, world.NativeFootRuntime?.Forest ?? car.Forest))
        {
            throw new InvalidDataException("Car selected from Garden lost its actual parked/current vehicle or shared forest owner.");
        }
    }

    private static bool HasNativeCarArrivalAuthority(GameState state, WorldState world, NativeCarWorldRuntimeState car)
    {
        if (state.WorldArrival is not { } arrival)
        {
            return false;
        }
        if (car.Boarding is { } boarding && (boarding.OriginalPacket != arrival || boarding.SourceWorldFrame > world.Frame))
        {
            return false;
        }
        if (unchecked((byte)arrival.Mode) == car.EntityType)
        {
            return true;
        }
        return car.Boarding is not null;
    }

    public void SetSavedWorldState(NativeSavedWorldState saved)
    {
        saved.Validate();
        State = State with { SavedWorld = saved };
    }

    public void CommitPreparedCarFieldEntry(GameState expectedDeparture, WorldState finalWorld, FieldTransition transition, FieldResourceIdentity destination, NativeSavedWorldCarReturn receipt, NativeWorldSalaryState salary, Action<GameState> validatePrepared)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        GameState departure = RequirePreparedWorldFieldDeparture(expectedDeparture, finalWorld, transition, destination, salary, validatePrepared);
        if (departure.World!.NativeCarRuntime is not { } car || !HasNativeCarArrivalAuthority(departure, departure.World, car) || departure.SavedWorld!.Slot4.ShapeId != car.ShapeId)
        {
            throw new NotSupportedException("Native car-to-field entry requires its unchanged active original vehicle departure.");
        }
        receipt.Validate();
        if (receipt.LastFieldId != departure.FieldId || receipt.SourceWorldFrame != finalWorld.Frame || receipt.StoryWord != departure.Variables.GetValueOrDefault(256) || receipt.Pose != new NativeSavedWorldPose(finalWorld.X, finalWorld.Z, checked((short)finalWorld.NativeHeight), checked((ushort)finalWorld.BodyYaw)) || receipt.CameraYaw96 != finalWorld.CameraYaw || finalWorld.NativeCarRuntime is null || receipt.MapDisplayMode110 != (finalWorld.NativeCarRuntime.MapDisplayMode == 3 ? 0 : finalWorld.NativeCarRuntime.MapDisplayMode))
        {
            throw new InvalidOperationException("The prepared native car save differs from its current world action endpoint.");
        }
        NativeSavedWorldState saved = departure.SavedWorld!;
        if (finalWorld.NativeCarRuntime.RagnarokObjects is { } parkedRagnarok)
        {
            saved = saved.WithRagnarokParking(parkedRagnarok);
        }
        else if (finalWorld.NativeCarRuntime.GardenObjects is { } parkedGarden)
        {
            saved = saved.WithGardenParking(parkedGarden);
        }
        CommitPreparedWorldFieldArrival(departure, finalWorld, transition, destination, saved.WithCarReturn(receipt), salary, validatePrepared);
    }
}
