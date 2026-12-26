using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>The world TCB identifies the palettes that belong to its own texture uploads.</summary>
public sealed class WorldSpriteBank
{
    public FieldTextureBank Textures { get; }
    public IReadOnlySet<int> Palettes { get; }

    public WorldSpriteBank(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16)
        {
            throw new InvalidDataException("Missing world palette directory.");
        }

        int textures = BinaryPrimitives.ReadInt32LittleEndian(data);
        int palettes = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        int end = Math.Min(textures, palettes);
        int count = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        if (end < 16 || end > data.Length || count < 0 || count > (end - 16) / 2)
        {
            throw new InvalidDataException("Invalid world palette directory.");
        }
        HashSet<int> ids = [];
        for (int i = 0; i < count; i++)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(data[(16 + i * 2)..]);
            if (id > 0x7fff || !ids.Add(id))
            {
                throw new InvalidDataException($"Invalid world palette {id:X4}.");
            }
        }
        Palettes = ids.ToFrozenSet();
        Textures = FieldTextureBank.Parse(data);
    }

    public bool CanDraw(FieldSps sprite) => ((sprite.TexturePage >> 7) & 3) == 2 || Palettes.Contains(sprite.Palette & 0x7fff);
}

/// <summary>Fixed-position emission records in event coordinates. Width gives the full range of each random offset.</summary>
public readonly record struct WorldEmitter(int Group, Vector3 Center, Vector3 Width, int Sprite, int Scale, int Chance)
{
    public static IReadOnlyList<WorldEmitter> ReadImage(ReadOnlySpan<byte> image)
    {
        const int stride = 64;
        List<WorldEmitter> result = [];
        for (int group = 1; group <= 12; group++)
        {
            ReadOnlySpan<byte> table = WorldImage.Section(image, 40 + group);
            while (true)
            {
                if (table.Length < stride)
                {
                    throw new InvalidDataException($"Missing world emitter terminator in group {group}.");
                }
                int sprite = BinaryPrimitives.ReadInt16LittleEndian(table[36..]);
                if (sprite == -1)
                {
                    break;
                }
                Vector3 center = Point(table);
                Vector3 width = Point(table[12..]);
                int scale = BinaryPrimitives.ReadUInt16LittleEndian(table[38..]);
                int chance = BinaryPrimitives.ReadUInt16LittleEndian(table[40..]);
                if ((uint)sprite >= 40 || chance > 4096 || width.X < 0 || width.Y < 0 || width.Z < 0)
                {
                    throw new InvalidDataException($"Invalid world emitter in group {group}.");
                }
                result.Add(new WorldEmitter(group, center, width, sprite, scale, chance));
                table = table[stride..];
            }
        }
        return result.AsReadOnly();
    }

    private static Vector3 Point(ReadOnlySpan<byte> data) => new(BinaryPrimitives.ReadInt32LittleEndian(data), BinaryPrimitives.ReadInt32LittleEndian(data[4..]), BinaryPrimitives.ReadInt32LittleEndian(data[8..]));
}
