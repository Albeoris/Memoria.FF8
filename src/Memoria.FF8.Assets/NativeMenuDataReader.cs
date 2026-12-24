using System.Buffers.Binary;

namespace Memoria.FF8.Assets;

/// <summary>Record and selector bounds for native menu resources.</summary>
public static class NativeMenuDataReader
{
    public static int ItemRecordCount(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        int count = bytes.Length / 4;
        if (bytes.Length % 4 != 0 || count is < 199 or > 256)
        {
            throw new InvalidDataException("Item metadata and prices require complete four-byte records covering the original item domain and any byte-addressable extensions.");
        }
        return count;
    }

    internal static void ValidateRefinementLayout(byte[] bytes, int kind)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentOutOfRangeException.ThrowIfNegative(kind);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(kind, 4);
        if (bytes.Length == 0 || bytes.Length % 8 != 0 || bytes.Length / 8 > 256 || kind == 4 && bytes.Length != 110 * 8)
        {
            throw new InvalidDataException("Native refinement requires complete eight-byte records in its selector domain.");
        }
    }

    public static void ValidateRefinementTable(byte[] bytes, int kind, int itemCount = 199, int magicCount = 57)
    {
        ValidateRefinementLayout(bytes, kind);
        for (int offset = 0; offset < bytes.Length; offset += 8)
        {
            int ingredient = bytes[offset + 5];
            int output = bytes[offset + 7];
            bool validIngredient = kind == 4 ? ingredient == offset / 8 : ingredient > 0 && ingredient < (kind == 2 ? magicCount : itemCount);
            ushort outputCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset + 2));
            if (!validIngredient || output == 0 || output >= (kind is 0 or 2 ? magicCount : itemCount) || bytes[offset + 6] == 0 || outputCount == 0 || kind == 4 && (bytes[offset + 4] != 1 || bytes[offset + 6] > 100 || outputCount > 100))
            {
                throw new InvalidDataException("Native refinement record has an invalid ingredient, output or quantity.");
            }
        }
    }

    internal static void ValidateShopLayout(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length % 32 != 0 || bytes.Length / 32 is < 20 or > 256)
        {
            throw new InvalidDataException("Native shop data requires complete catalogs of sixteen two-byte slots covering the twenty saved shops.");
        }
    }

    public static void ValidateShopCatalogs(byte[] bytes, int itemCount = 199)
    {
        ValidateShopLayout(bytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(itemCount, 199);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(itemCount, 256);
        for (int offset = 0; offset < bytes.Length; offset += 2)
        {
            if (bytes[offset] >= itemCount)
            {
                throw new InvalidDataException("Native shop item lies outside its price and inventory domain.");
            }
        }
    }

    public static void ValidateShopPrices(byte[] bytes)
    {
        _ = ItemRecordCount(bytes);
    }

    internal static void ValidateWeaponRecipeLayout(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length != 33 * 12)
        {
            throw new InvalidDataException("Native weapon recipes require thirty-three twelve-byte records.");
        }
    }

    public static void ValidateWeaponRecipes(byte[] bytes, int itemCount = 199)
    {
        ValidateWeaponRecipeLayout(bytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(itemCount, 199);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(itemCount, 256);
        for (int row = 0; row < 33; row++)
        {
            for (int slot = 0; slot < 4; slot++)
            {
                if (bytes[row * 12 + 4 + slot * 2] >= itemCount)
                {
                    throw new InvalidDataException($"Native weapon recipe {row} material {slot} lies outside the selected {itemCount}-record item domain.");
                }
            }
        }
    }

    public static void ValidateWeaponMessages(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length != 68)
        {
            throw new InvalidDataException("Native weapon message words require their complete fixed record domain.");
        }
    }

    public static void ValidateSolomonRingIngredients(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length != 16 || bytes[12] != 0)
        {
            throw new InvalidDataException("Solomon Ring requires three ingredient records followed by its zero item sentinel.");
        }
        HashSet<byte> ingredients = [];
        for (int offset = 0; offset < 12; offset += 4)
        {
            if (bytes[offset] is 0 or >= 199 || bytes[offset + 1] == 0 || !ingredients.Add(bytes[offset]))
            {
                throw new InvalidDataException("Solomon Ring requires three distinct valid item ingredients with nonzero quantities.");
            }
        }
    }

    public static byte ReadSolomonRingItemId(byte[] items)
    {
        int count = ItemRecordCount(items);
        int[] ringIds = Enumerable.Range(1, count - 1).Where(id => items[id * 4] == 15).ToArray();
        if (ringIds.Length != 1)
        {
            throw new InvalidDataException("Native item metadata requires one unambiguous Solomon Ring selector.");
        }
        return checked((byte)ringIds[0]);
    }
}
