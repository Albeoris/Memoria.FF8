using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static partial class NativePcSaveConverter
{
    private const int ScanHistoryOffset = 3260;
    private const int RelocatedScanHistoryOffset = 785;
    private const int RelocatedScanHistoryEnd = RelocatedScanHistoryOffset + sizeof(uint) * NativeScannedModels.NativeWordCount;

    private static bool HasRelocatedScanHistory(ReadOnlySpan<byte> scene)
    {
        const int recordSize = 128;
        if (scene.Length != 1024 * recordSize)
        {
            throw new InvalidDataException("Native Scan history import requires the complete selected battle formation table.");
        }
        for (int record = 0; record < scene.Length; record += recordSize)
        {
            if (scene.Slice(record + 56, 8).ContainsAnyInRange((byte)160, byte.MaxValue))
            {
                return true;
            }
        }
        return false;
    }

    private static NativeScannedModels ReadScanHistory(byte[] block, bool relocated)
    {
        int offset = relocated ? Event + RelocatedScanHistoryOffset : Main + ScanHistoryOffset;
        int count = relocated ? NativeScannedModels.NativeWordCount : NativeScannedModels.VanillaWordCount;
        return NativeScannedModels.FromNativeWords(Enumerable.Range(0, count).Select(index => ReadDWord(block, offset + index * sizeof(uint))).ToImmutableArray());
    }
}
