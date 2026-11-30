using System.Buffers.Binary;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource
{
    internal byte[] SelectBattleModelBytes(ResourceKey key, byte[] selected)
    {
        string file = Path.GetFileName(key.Path);
        if (key.Path != "battle/" + file || file.Length != 10 || !file.StartsWith("c0m", StringComparison.Ordinal) || !file.EndsWith(".dat", StringComparison.Ordinal) ||
            !TryReadTerminalTextureExtent(selected, out int start, out int extent) || selected.Length - start >= extent)
        {
            return selected;
        }

        lock (archiveGate)
        {
            string localized = $"data/lang-{language}/battle";
            string stem = Contains(localized + ".fl") ? localized : "data/battle";
            if (!TripletExtensions.Any(extension => looseData.ContainsKey(stem + extension)) ||
                !TripletExtensions.All(extension => FindStockFile(stem + extension) is not null))
            {
                return selected;
            }
            using IFlArchive installed = OpenTriplet(stem, path => FindStockFile(path)!.OpenRead());
            IFlArchiveEntry? donor = GameArchiveCache.FindEntry(installed, file);
            return donor is null ? selected : CompleteMatchingBattleModelTextureTail(selected, start, extent, GameArchiveCache.ReadEntry(donor));
        }
    }

    internal static byte[] CompleteMatchingBattleModelTextureTail(byte[] selected, int start, int extent, byte[] installed)
    {
        // Only the suffix of a byte-identical terminal TIM pack may come from the embedded archive.
        if (!TryReadTerminalTextureExtent(installed, out int installedStart, out int installedExtent) || installedExtent != extent || installed.Length - installedStart != extent)
        {
            return selected;
        }
        ReadOnlySpan<byte> prefix = selected.AsSpan(start);
        ReadOnlySpan<byte> pack = installed.AsSpan(installedStart);
        if (!pack.StartsWith(prefix))
        {
            return selected;
        }
        byte[] result = new byte[checked(start + extent)];
        selected.CopyTo(result, 0);
        pack[prefix.Length..].CopyTo(result.AsSpan(selected.Length));
        return result;
    }

    internal static bool TryReadTerminalTextureExtent(ReadOnlySpan<byte> bytes, out int start, out int extent)
    {
        start = 0;
        extent = 0;
        if (bytes.Length < 52 || BinaryPrimitives.ReadInt32LittleEndian(bytes) != 11)
        {
            return false;
        }
        start = NativeBattleDatDirectory.Section(bytes, 10);
        ReadOnlySpan<byte> pack = bytes[start..];
        if (pack.Length < 12)
        {
            return false;
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(pack);
        if (count is < 1 or > 16 || pack.Length < (count + 2) * 4 ||
            BinaryPrimitives.ReadInt32LittleEndian(pack[4..]) != (count + 2) * 4)
        {
            return false;
        }
        int last = BinaryPrimitives.ReadInt32LittleEndian(pack[(count * 4)..]);
        extent = BinaryPrimitives.ReadInt32LittleEndian(pack[((count + 1) * 4)..]);
        if (last < (count + 2) * 4 || last > pack.Length - 20 || BinaryPrimitives.ReadUInt32LittleEndian(pack[last..]) != 16)
        {
            return false;
        }
        int image = last + 8;
        if ((BinaryPrimitives.ReadUInt32LittleEndian(pack[(last + 4)..]) & 8) != 0)
        {
            int palette = BinaryPrimitives.ReadInt32LittleEndian(pack[image..]);
            if (palette < 12 || palette > pack.Length - image - 12)
            {
                return false;
            }
            image += palette;
        }
        int imageLength = BinaryPrimitives.ReadInt32LittleEndian(pack[image..]);
        int width = BinaryPrimitives.ReadUInt16LittleEndian(pack[(image + 8)..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(pack[(image + 10)..]);
        return width > 0 && height > 0 && imageLength == 12 + 2L * width * height && (long)image + imageLength == extent;
    }
}
