using System.Buffers.Binary;
using Albeoris.Games.FF8.Imaging.Tim;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleTextureSelection
{
    /// <summary>Restores a complete original TIM when the final selected image is truncated.</summary>
    public static EncodedResource? UseOriginalForIncompleteImage(EncodedResource selected, ResourceContent original, out int texture)
    {
        texture = -1;
        byte[] bytes = Read(selected.Content);
        if (!TryReadTerminalTextureExtent(bytes, out int start, out int extent) || bytes.Length - start >= extent)
        {
            return null;
        }
        byte[]? result = UseCompleteOriginalImage(bytes, start, extent, Read(original), requireMatchingPrefix: false, out texture);
        if (result is null)
        {
            return null;
        }
        ResourceContent content = selected.Content;
        return new EncodedResource(content.Key, content.Format, content.Revision, content.Provenance, result, selected.ExclusiveScope);
    }

    internal static byte[]? UseCompleteOriginalImage(byte[] selected, int start, int extent, byte[] installed, bool requireMatchingPrefix, out int texture)
    {
        texture = -1;
        if (!TryReadTerminalTextureExtent(installed, out int installedStart, out int installedExtent) || installed.Length - installedStart != installedExtent ||
            requireMatchingPrefix && (installedExtent != extent || !installed.AsSpan(installedStart).StartsWith(selected.AsSpan(start))))
        {
            return null;
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(start));
        if (count != BinaryPrimitives.ReadInt32LittleEndian(installed.AsSpan(installedStart)))
        {
            return null;
        }
        int offset = start + BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(start + count * 4));
        int installedOffset = installedStart + BinaryPrimitives.ReadInt32LittleEndian(installed.AsSpan(installedStart + count * 4));
        ReadOnlySpan<byte> originalTim = installed.AsSpan(installedOffset);
        if (!SameImageLayout(selected.AsSpan(offset), originalTim))
        {
            return null;
        }
        _ = TimFile.Read(originalTim);
        byte[] result = new byte[checked(offset + originalTim.Length)];
        selected.AsSpan(0, offset).CopyTo(result);
        originalTim.CopyTo(result.AsSpan(offset));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(start + (count + 1) * 4), result.Length - start);
        texture = count - 1;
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
        if (count is < 1 or > 16 || pack.Length < (count + 2) * 4 || BinaryPrimitives.ReadInt32LittleEndian(pack[4..]) != (count + 2) * 4)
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

    private static bool SameImageLayout(ReadOnlySpan<byte> selected, ReadOnlySpan<byte> original)
    {
        if (!selected[..8].SequenceEqual(original[..8]))
        {
            return false;
        }
        int image = 8;
        if ((BinaryPrimitives.ReadUInt32LittleEndian(selected[4..]) & 8) != 0)
        {
            if (!selected.Slice(image, 12).SequenceEqual(original.Slice(image, 12)))
            {
                return false;
            }
            image += BinaryPrimitives.ReadInt32LittleEndian(selected[image..]);
        }
        return selected.Slice(image, 12).SequenceEqual(original.Slice(image, 12));
    }

    private static byte[] Read(ResourceContent resource)
    {
        using Stream input = resource.OpenRead();
        using MemoryStream data = new();
        input.CopyTo(data);
        return data.ToArray();
    }
}
