using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    private bool TryApplyAutoPlaySecondWagonDigit(Fiber fiber, int objectId, int scriptId, int priority, Jsm.Opcode opcode)
    {
        if (AutoPlayCodeEntry is null || FieldId != 903 || fiber.ObjectId != 10 || fiber.Script.Id != 67 || objectId != 11 || opcode != Jsm.Opcode.REQSW || scriptId is < 72 or > 77)
        {
            return false;
        }
        // TODO(TD-017): direct automatic entry replaces only the original keypad child request.
        int expected = EventMemory.Read(1033, 1).RequireExact();
        if (priority != 1 || expected != scriptId - 71 || fiber.Position - 1 != 1790 + (scriptId - 72) * 8)
        {
            throw new NotSupportedException("Automatic second-wagon entry requires the original digit request and expected digit.");
        }
        int answer = AutoPlayCodeEntry(new(AutoPlayCodePuzzle.Train, expected, true, true));
        if (answer is < 1 or > 6)
        {
            throw new NotSupportedException("Automatic second-wagon entry requires a digit from one through six.");
        }
        WriteGenericEventMemory(1036, 1, NativeScalarValue.Exact(1));
        WriteGenericEventMemory(1037, 1, NativeScalarValue.Exact(answer == expected ? 1 : 0));
        return true;
    }

    private bool TryApplyAutoPlaySecondWagonNavigation(Fiber fiber, Jsm.Opcode opcode, int mask, out int result)
    {
        result = 0;
        if (AutoPlayCodeEntry is null || FieldId != 903 || opcode != Jsm.Opcode.KEYSCAN2)
        {
            return false;
        }
        switch ((fiber.ObjectId, fiber.Script.Id, fiber.Position - 1, mask))
        {
            case (6, 46, 1064, 16384):
                result = HasAutoPlaySecondWagonPatrolWindow() ? 1 : 0;
                return true;
            case (7, 50, 1097, 4096):
            case (9, 58, 1421, 4096):
                result = 1;
                return true;
            default:
                return false;
        }
    }

    private bool HasAutoPlaySecondWagonPatrolWindow()
    {
        // TODO(TD-017): reserve the authored long wait for a complete visit; the final code ends native patrol capture eligibility.
        if (program is null || program.Operations[470].Opcode != Jsm.Opcode.PSHN_L || program.Operations[471].Opcode != Jsm.Opcode.WAIT)
        {
            throw new NotSupportedException("Automatic second-wagon navigation requires the original patrol wait.");
        }
        if (program.Operations[470].Parameter != 360 || program.Operations[587].Opcode != Jsm.Opcode.PSHN_L || program.Operations[587].Parameter != 660 || program.Operations[588].Opcode != Jsm.Opcode.WAIT || program.Operations[590].Opcode != Jsm.Opcode.PSHN_L || program.Operations[590].Parameter != 200 || program.Operations[591].Opcode != Jsm.Opcode.WAIT)
        {
            throw new NotSupportedException("Automatic second-wagon navigation has an unsupported patrol interval.");
        }
        int completed = EventMemory.Read(1038, 1).RequireExact();
        if (completed >= 5)
        {
            return false;
        }
        const int pollingDelay = 1;
        int blueWait = ReadRetainedWait(3, 28, 471, 360);
        int redWait = ReadRetainedWait(4, 34, 588, 660);
        int reserve = completed == 4 ? 260 : 360;
        if (Math.Min(blueWait, redWait) >= reserve - pollingDelay)
        {
            return true;
        }
        if (programHash != "D973B02808E6F369463A51D044E949F8CE81B6C4A5A89F7E75D7C21E470730D0" || blueWait == 0 || redWait == 0)
        {
            return false;
        }

        // Both original guards must finish MOVE to Y=269 before they can check the exposure flag.
        // Keep the full visit reserve for the first four codes. The final code stops
        // exposure at acceptance, measured within 209 callbacks from descent.
        int required = completed == 4 ? 230 : 360;
        return Math.Min(blueWait + GuardApproachLowerBound(3), redWait + GuardApproachLowerBound(4)) >= required;

        int ReadRetainedWait(int objectId, int scriptId, int operation, int maximum)
        {
            return fibers.Where(fiber => !fiber.Complete && fiber.ObjectId == objectId && fiber.Script.Id == scriptId && fiber.Position == operation && fiber.WaitReason == WaitReason.None && fiber.Stack.Count > 0 && fiber.Stack.PeekValue().IsExact && fiber.Stack.Peek() > 0 && fiber.Stack.Peek() <= maximum).Select(fiber => fiber.Stack.Peek()).DefaultIfEmpty(0).Max();
        }

        int GuardApproachLowerBound(int objectId)
        {
            ActorState guard = actors[objectId];
            if (!guard.Active || guard.NativeMovementBaseSpeed is not > 0 || guard.NativeScriptMovement is { Active: true } || ReadNativeScriptPosition(guard) is not { } position)
            {
                return 0;
            }
            int maximumStep = guard.NativeMovementBaseSpeed.Value * 16;
            int snapAllowance = Math.Max(maximumStep, 2 << 12) + 4096;
            long distance = Math.Abs((long)position.Y - (269 << 12));
            return (int)Math.Max(0, (distance - snapAllowance) / maximumStep);
        }
    }
}
