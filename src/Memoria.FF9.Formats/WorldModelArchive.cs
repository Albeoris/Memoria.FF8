using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

public readonly record struct WorldModelRange(ushort Sector, byte ModelSectors, byte TextureSectors);

/// <summary>Two sector ranges per map square. The horizontal and vertical HED files differ in traversal order.</summary>
public sealed class WorldModelIndex
{
    internal const int Length = 2 * WorldImage.SectorSize;
    private readonly WorldModelRange[] entries = new WorldModelRange[WorldGrid.Columns * WorldGrid.Rows * 2];

    public int SectorCount { get; }

    public WorldModelIndex(ReadOnlySpan<byte> header, bool vertical)
    {
        if (header.Length != Length || BinaryPrimitives.ReadUInt16LittleEndian(header) != WorldGrid.Columns || BinaryPrimitives.ReadUInt16LittleEndian(header[2..]) != WorldGrid.Rows)
        {
            throw new InvalidDataException("Invalid world model directory dimensions.");
        }

        int next = Length / WorldImage.SectorSize;
        for (int i = 0; i < entries.Length; i++)
        {
            ReadOnlySpan<byte> row = header[(4 + i * 4)..];
            WorldModelRange entry = new(BinaryPrimitives.ReadUInt16LittleEndian(row), row[2], row[3]);
            if (entry.Sector != next || entry.ModelSectors == 0 && entry.TextureSectors != 0)
            {
                throw new InvalidDataException($"Invalid world model sector range {i}.");
            }

            int square = i / 2;
            if (vertical)
            {
                int column = square / WorldGrid.Rows;
                int line = square % WorldGrid.Rows;
                square = line * WorldGrid.Columns + column;
            }
            entries[square * 2 + i % 2] = entry;
            next += entry.ModelSectors + entry.TextureSectors;
        }
        SectorCount = next;
    }

    public WorldModelRange Range(int column, int row, bool secondForm = false)
    {
        if ((uint)column >= WorldGrid.Columns || (uint)row >= WorldGrid.Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(column), $"World block ({column}, {row}) is outside the grid.");
        }
        return entries[(row * WorldGrid.Columns + column) * 2 + (secondForm ? 1 : 0)];
    }
}

/// <summary>Original NWP geometry and block-local texture packs. Sea squares use the shared model in the common pack.</summary>
public sealed class WorldModelArchive
{
    private readonly ReadOnlyMemory<byte> data;

    public WorldModelIndex Index { get; }

    public WorldModelArchive(ReadOnlyMemory<byte> data, bool vertical)
    {
        if (data.Length < WorldModelIndex.Length)
        {
            throw new InvalidDataException("Missing world model directory.");
        }
        Index = new WorldModelIndex(data.Span[..WorldModelIndex.Length], vertical);
        if (data.Length != Index.SectorCount * WorldImage.SectorSize)
        {
            throw new InvalidDataException("Mismatched world model archive length.");
        }
        this.data = data;
    }

    public ReadOnlySpan<byte> Geometry(int column, int row, bool secondForm = false)
    {
        WorldModelRange range = Index.Range(column, row, secondForm);
        return data.Span.Slice(range.Sector * WorldImage.SectorSize, range.ModelSectors * WorldImage.SectorSize);
    }

    public ReadOnlySpan<byte> Textures(int column, int row, bool secondForm = false)
    {
        WorldModelRange range = Index.Range(column, row, secondForm);
        return data.Span.Slice((range.Sector + range.ModelSectors) * WorldImage.SectorSize, range.TextureSectors * WorldImage.SectorSize);
    }
}
