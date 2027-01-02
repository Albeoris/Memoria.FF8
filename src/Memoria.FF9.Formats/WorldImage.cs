using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

public enum WorldDiscFile
{
    AnimatedTextures,
    CommonData,
    HorizontalIndex,
    VerticalIndex,
    Map,
    SystemTextures,
    Navigation,
    HintMap,
    StaticTextures,
    DynamicTextures,
    SpriteTextures
}

public static class WorldImage
{
    internal const int SectorSize = 2048;

    /// <summary>The disc directory gives a start sector and sector count for each file, including padding.</summary>
    public static ReadOnlySpan<byte> File(ReadOnlySpan<byte> image, WorldDiscFile file)
    {
        if ((uint)file > (uint)WorldDiscFile.SpriteTextures)
        {
            throw new ArgumentOutOfRangeException(nameof(file));
        }
        if (image.Length < SectorSize || image.Length % SectorSize != 0)
        {
            throw new InvalidDataException("Truncated world disc image.");
        }
        ReadOnlySpan<byte> entry = image[((int)file * 8)..];
        int sector = BinaryPrimitives.ReadInt32LittleEndian(entry);
        int length = BinaryPrimitives.ReadInt32LittleEndian(entry[4..]);
        if (sector < 1 || length < 1 || sector > image.Length / SectorSize - length)
        {
            throw new InvalidDataException($"Invalid world disc range for {file}.");
        }
        return image.Slice(sector * SectorSize, length * SectorSize);
    }

    public static ReadOnlySpan<byte> Section(ReadOnlySpan<byte> image, int index)
    {
        WorldPack pack = new(File(image, WorldDiscFile.CommonData));
        return pack[index];
    }
}

public readonly record struct WorldPixelAnimation(ushort X, ushort Y, ushort Width, ushort Height, ushort Speed);
public readonly record struct WorldPaletteAnimation(ushort X, ushort Y, ushort Offset, ushort Length, ushort Speed);

/// <summary>Pixel and palette animation descriptors from the common world pack.</summary>
public sealed record WorldTextureAnimations(IReadOnlyList<WorldPixelAnimation> Scrolls, IReadOnlyList<WorldPixelAnimation> Frames, IReadOnlyList<WorldPaletteAnimation> Palettes)
{
    public static WorldTextureAnimations ReadImage(ReadOnlySpan<byte> image)
    {
        ReadOnlySpan<byte> data = WorldImage.Section(image, 6);
        if (data.Length != 300)
        {
            throw new InvalidDataException("Invalid world texture animation record count.");
        }
        WorldPixelAnimation[] scrolls = new WorldPixelAnimation[8];
        WorldPixelAnimation[] frames = new WorldPixelAnimation[4];
        WorldPaletteAnimation[] palettes = new WorldPaletteAnimation[18];
        for (int i = 0; i < scrolls.Length + frames.Length; i++)
        {
            ReadOnlySpan<byte> row = data[(i * 10)..];
            WorldPixelAnimation pixel = new(Word(row, 0), Word(row, 1), Word(row, 2), Word(row, 3), Word(row, 4));
            if (i < scrolls.Length)
            {
                scrolls[i] = pixel;
            }
            else
            {
                frames[i - scrolls.Length] = pixel;
            }
        }
        for (int i = 0; i < palettes.Length; i++)
        {
            ReadOnlySpan<byte> row = data[((scrolls.Length + frames.Length + i) * 10)..];
            palettes[i] = new WorldPaletteAnimation(Word(row, 0), Word(row, 1), Word(row, 2), Word(row, 3), Word(row, 4));
        }
        return new WorldTextureAnimations(scrolls, frames, palettes);
    }

    private static ushort Word(ReadOnlySpan<byte> row, int i) => BinaryPrimitives.ReadUInt16LittleEndian(row[(i * 2)..]);
}
