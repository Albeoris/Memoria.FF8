using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>An original B84CCC file-directory selection read through the battle archive.</summary>
public sealed record NativeBattleArchiveFile(ushort FileId, string Name, ImmutableArray<byte> Bytes)
{
    private const int OriginalFileCount = 1117;
    private const int FirstExtendedEnemyModel = 144;
    private const int LastExtendedEnemyModel = 199;
    private const int EnemyComIdOffset = 16;

    public int Section(int index) => NativeBattleDatDirectory.Section(Bytes.AsSpan(), index);

    public static ushort EnemyModelFileId(byte combatModel)
    {
        int enemyModel = combatModel - EnemyComIdOffset;
        if (enemyModel is < 0 or > LastExtendedEnemyModel)
        {
            throw new NotSupportedException($"Combat model {combatModel} has no native enemy battle file.");
        }
        // Appended files leave original character and weapon slots in place.
        return checked((ushort)(enemyModel < FirstExtendedEnemyModel ? combatModel + 150 : OriginalFileCount + enemyModel - FirstExtendedEnemyModel));
    }

    public static string? ExtendedEnemyFileName(ushort fileId)
    {
        if (fileId < OriginalFileCount)
        {
            return null;
        }
        int enemyModel = FirstExtendedEnemyModel + fileId - OriginalFileCount;
        if (enemyModel > LastExtendedEnemyModel)
        {
            throw new NotSupportedException($"Native battle file {fileId} lies beyond the supported battle file directory.");
        }
        return $"c0m{enemyModel:000}.dat";
    }
}

public static class NativeBattleDatDirectory
{
    public static int Section(ReadOnlySpan<byte> bytes, int index)
    {
        if (bytes.Length < 8)
        {
            throw new InvalidDataException("Native battle DAT directory requires its complete original resource.");
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        if (count is < 1 or > 16 || bytes.Length < 8 + count * 4 || index < 0 || index > count)
        {
            throw new InvalidDataException("Native battle DAT directory is incomplete or its section selection is invalid.");
        }
        int previous = 8 + count * 4;
        for (int section = 0; section < count; section++)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(bytes[(4 + section * 4)..]);
            if (offset < previous || offset > bytes.Length)
            {
                throw new InvalidDataException("Native battle DAT has an invalid section offset.");
            }
            previous = offset;
        }
        // 507120 consumes section offsets; 482610/52D400 obtain the loaded extent from the file itself.
        return index == count ? bytes.Length : BinaryPrimitives.ReadInt32LittleEndian(bytes[(4 + index * 4)..]);
    }
}
