using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>546100/FF1A..FF1D consume the actual548CD0 primary/broad contact indices and native facing comparison.</summary>
public static class WorldAllocatedContactPredicate
{
    public static bool? EvaluateFoot(WorldFieldSelectionInput input, ushort opcode, ushort shape, int bodyYaw, NativeFootWorldRuntimeState foot, Func<int, ushort, bool> canRetainShape)
    {
        NativeTrainWorldAllocation allocation = foot.NormalObjects?.Allocation ?? foot.StationTrains?.Load.Allocation ?? throw new InvalidDataException("Foot contact requires its dense allocation.");
        var objects = allocation.Objects;
        int savedCar = -1;
        if (foot.StationTrains?.Load.SavedVehicleObjects is { IsEmpty: false } appended)
        {
            savedCar = objects.Length;
            objects = objects.AddRange(appended);
        }
        // Only the appended saved car is excluded. Parked cars declared by the
        // script may share its shape and are distinct interaction targets.
        int count = foot.FootObjectCount;
        int? index = SelectContact(opcode, foot.PrimaryContact, foot.BroadContact);
        if (foot.HasCactuarContactSlot && index == objects.Length)
        {
            throw new InvalidDataException("A physical foot contact cannot select the skipped Cactuar slot.");
        }
        if (index == count && foot.HasFootRails && !canRetainShape(count, shape))
        {
            return false;
        }
        if (index is null && !objects.Any(item => unchecked((sbyte)item.ShapeId) == shape))
        {
            return false;
        }
        byte ShapeAt(int slot) => slot < objects.Length ? objects[slot].ShapeId : (byte)94;
        return Evaluate(input, opcode, shape, bodyYaw, foot.PrimaryContact, foot.BroadContact, count, ShapeAt, slot => objects[slot].Position, [allocation.ControlledObjectIndex, savedCar], foot.HasFootRails);
    }

    private static int? SelectContact(ushort opcode, int? primary, int? broad)
    {
        return opcode switch
        {
            0xFF1A or 0xFF1B => primary,
            0xFF1C or 0xFF1D => broad,
            _ => throw new ArgumentOutOfRangeException(nameof(opcode))
        };
    }

    public static bool? Evaluate(WorldFieldSelectionInput input, ushort opcode, ushort shape, int bodyYaw, int? primaryContact, int? broadContact, int objectCount, Func<int, byte> shapeAt, Func<int, NativeWorldPathPosition> positionAt, IReadOnlyCollection<int> excludedIndices, bool hasRailTail = false)
    {
        int? selected = SelectContact(opcode, primaryContact, broadContact);
        if (selected is not int index)
        {
            return null;
        }
        if (index < 0)
        {
            return false;
        }
        if (index == objectCount && hasRailTail)
        {
            // TODO(TD-021): 548CD0 publishes the dense count for a rail hit.
            // 546100 reads the unused slot. Until its residual contents are
            // represented, reject only nonzero shapes absent from this bank.
            if (shape != 0 && !Enumerable.Range(0, objectCount).Any(slot => shape == unchecked((sbyte)shapeAt(slot))))
            {
                return false;
            }
            throw new NotSupportedException($"World contact predicate 0x{opcode:X4}/{shape} requires the original unused slot after a rail hit.");
        }
        if (index >= objectCount)
        {
            throw new InvalidDataException($"World contact predicate 0x{opcode:X4}/{shape} index {index} leaves its actual allocated object bank of {objectCount}.");
        }
        //Native movzx operandWORD compares against movsx shapeBYTE.
        if (shape != unchecked((sbyte)shapeAt(index)) || opcode is 0xFF1B or 0xFF1D && excludedIndices.Contains(index))
        {
            return false;
        }
        if (opcode is 0xFF1A or 0xFF1B)
        {
            return true;
        }
        NativeWorldPathPosition target = positionAt(index);
        int dx = unchecked(target.X - input.X);
        int dz = unchecked(-(target.Z + input.RawZ));
        short targetYaw = unchecked((short)NativeWorldScriptedPathMath.NativeAngle(dz, dx));
        int normalizedTarget = (targetYaw % 4096 + 4096) % 4096;
        short nativeBodyYaw = unchecked((short)bodyYaw);
        int normalizedBody = (nativeBodyYaw % 4096 + 4096) % 4096;
        //558A00 returns a signed shortest delta in(-2048,2048].54682C
        //compares AX directly with512; it does not compare its magnitude.
        short difference = unchecked((short)NativeGardenMotor.Delta(normalizedTarget, normalizedBody));
        return difference <= 512;
    }
}
