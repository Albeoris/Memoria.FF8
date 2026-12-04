using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    internal bool? CompleteNativeTransportActivity(WorldState state, NativeWorldSalaryState salary, bool controlPathCompleted, bool transferAdmitted)
    {
        if (transferAdmitted)
        {
            return true;
        }
        if (!controlPathCompleted)
        {
            return null;
        }
        if (state.NativeFootRuntime is not null)
        {
            // 559240 resets activity. A foot transfer can set it, and Draw admission runs separately before event selection.
            return false;
        }
        if (state.NativeCarRuntime is not { } car)
        {
            return null;
        }
        NativeWorldInputHistory input = salary.InputHistory ?? throw new InvalidDataException("Completed transport controls require their actual current/prior input publication.");
        if ((input.CurrentButtons & 0x40) == 0 || input.PreviousButtons is ushort previous && (previous & 0x40) != 0 || salary.EventUi?.ScriptMode is > 0)
        {
            return false;
        }
        if (input.PreviousButtons is null)
        {
            return null;
        }
        if (car.CameraTransition is { Flags: not 0 } || (WorldEntryVariables.Read(session.State).EventFlags265 & 128) != 0)
        {
            return false;
        }
        // A refused foot placement can fall back to a recognized parked vehicle.
        if (car.Allocation is not null && car.GardenObjects is null && car.RagnarokObjects is null && !car.AllocatedObjects.Any(item => item.ShapeId is 1 or 2 or 3 or 64 or 65))
        {
            return false;
        }
        return null;
    }
}
