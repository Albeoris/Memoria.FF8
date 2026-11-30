namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffectTaskMemory
{
    internal static NativeBattleModulePoolTask CopyPayload(NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int length)
    {
        return CopyPayload(task, offset, source, 0, length);
    }

    internal static NativeBattleModulePoolTask CopyPayload(NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int sourceOffset, int length)
    {
        if ((uint)length <= 256)
        {
            Span<byte> bytes = stackalloc byte[length];
            Span<bool> known = stackalloc bool[length];
            source.ReadWithKnownness(sourceOffset, bytes, known);
            return task.WriteWithKnownness(offset, bytes, known);
        }

        (byte[] data, bool[] knownness) = source.ReadSnapshot(sourceOffset, length);
        return task.WriteWithKnownness(offset, data, knownness);
    }

    internal static NativeBattleModulePoolTask CopyPayloadWithResourcePointers(ushort effect, NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int length)
    {
        task = CopyPayload(task, offset, source, length);
        // Read live metadata after the store, which invalidates pointers in aliased ranges.
        foreach ((int field, NativeBattleResourcePointer? pointer) in source.EnumerateResourcePointers())
        {
            if (field >= 0 && field + 4 <= length)
            {
                task.WriteResourcePointer(offset + field, pointer ?? throw new NotSupportedException($"Effect{effect} task copies require an observed resource pointer."));
            }
        }
        return task;
    }
}
