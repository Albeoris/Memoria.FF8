namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public static NativeSavedWorldState PrepareGardenParkingForFootReturn(NativeSavedWorldState saved, WorldState finalWorld)
    {
        if (finalWorld.NativeFootRuntime?.ParkedCar?.Car.GardenObjects is { } carGarden)
        {
            saved = saved.WithGardenParking(carGarden);
        }
        if (finalWorld.NativeFootRuntime?.ParkedCar?.Car.RagnarokObjects is { } carRagnarok)
        {
            saved = saved.WithRagnarokParking(carRagnarok);
        }
        saved = finalWorld.NativeFootRuntime?.ParkedCar is { } car ? saved.WithCarParking(car) : saved;
        saved = finalWorld.NativeGardenRuntime is NativeGardenWorldRuntimeState garden ? saved.WithGardenParking(garden) : saved;
        return finalWorld.NativeRagnarokRuntime is NativeRagnarokWorldRuntimeState ragnarok ? saved.WithRagnarokParking(ragnarok) : saved;
    }

    public void CommitPreparedGardenFieldEntry(GameState expectedDeparture, WorldState finalWorld, FieldTransition transition, FieldResourceIdentity destination, NativeSavedWorldGardenReturn receipt, NativeWorldSalaryState salary, Action<GameState> validatePrepared)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        GameState departure = RequirePreparedWorldFieldDeparture(expectedDeparture, finalWorld, transition, destination, salary, validatePrepared);
        if (departure.World?.NativeGardenRuntime is null || departure.WorldEntryMemory is null)
        {
            throw new NotSupportedException("Native Garden-to-field entry requires its unchanged actual world allocation and saved/control owners.");
        }
        receipt.Validate();
        NativeSavedWorldGardenReturn actual = NativeSavedWorldGardenReturn.Create(finalWorld, checked((ushort)departure.FieldId), departure.WorldEntryMemory.StoryWord, receipt.MapLocationId);
        if (receipt != actual)
        {
            throw new InvalidOperationException("The prepared Garden save differs from its actual world action endpoint.");
        }
        CommitPreparedWorldFieldArrival(departure, finalWorld, transition, destination, departure.SavedWorld!.WithGardenParking(finalWorld.NativeGardenRuntime!).WithGardenReturn(receipt), salary, validatePrepared);
    }
}
