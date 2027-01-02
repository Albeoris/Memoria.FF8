using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class BattleAssets
{
    public bool HasEmptyNativeEnemyAiSection(int modelId) => HasEmptyNativeEnemyAiSection(Read($"c0m{modelId:000}.dat"));

    /// <summary>Inspects a valid original DAT directory without inventing an absent AI bank.</summary>
    public static bool HasEmptyNativeEnemyAiSection(ReadOnlySpan<byte> bytes)
    {
        return TryReadEnemyAiSection(bytes, out _, out int start, out int end) && start == end;
    }

    /// <summary>Finds a reachable opcode in the five enemy AI entry points without loading or running the battle. Offsets are relative to the zero-based callback.</summary>
    public static (int Callback, int Offset, string? EnemyName)? FindReachableEnemyOpcode(byte[] bytes, string language, byte opcode)
    {
        if (!TryReadEnemyAiSection(bytes, out int information, out int start, out int end))
        {
            throw new InvalidDataException("Enemy AI inspection requires a bounded two- or eleven-section DAT directory.");
        }
        if (start == end)
        {
            return null;
        }
        var (callbacks, _, _) = ReadEnemyAiCallbacks(bytes, start, end);
        if (NativeBattleAiReachability.FindOpcode(bytes, callbacks, opcode) is not { } match)
        {
            return null;
        }
        string? name = null;
        if (start - information >= 24)
        {
            try
            {
                name = DecodeEnemyName(bytes.AsSpan(information, 24), language);
            }
            catch (Exception exception) when (exception is InvalidDataException or FormatException or ArgumentException or InvalidOperationException)
            {
                // A missing or undecodable display name must not hide a reachable instruction.
            }
        }
        return (match.Callback, match.Offset, name);
    }

    private static bool TryReadEnemyAiSection(ReadOnlySpan<byte> bytes, out int information, out int start, out int end)
    {
        information = start = end = 0;
        if (bytes.Length < 16)
        {
            return false;
        }
        int sections = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        if (sections is not (2 or 11))
        {
            return false;
        }
        int directoryBytes = (sections + 2) * 4;
        if (bytes.Length < directoryBytes)
        {
            return false;
        }
        int previous = directoryBytes;
        for (int index = 0; index <= sections; index++)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(4 + index * 4, 4));
            if (offset < previous || offset > bytes.Length)
            {
                return false;
            }
            previous = offset;
        }
        int aiIndex = sections == 11 ? 7 : 1;
        information = BinaryPrimitives.ReadInt32LittleEndian(bytes[(aiIndex * 4)..]);
        start = BinaryPrimitives.ReadInt32LittleEndian(bytes[(4 + aiIndex * 4)..]);
        end = BinaryPrimitives.ReadInt32LittleEndian(bytes[(8 + aiIndex * 4)..]);
        return true;
    }
}
