using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

public readonly record struct BattleImageMove(int SourceX, int SourceY, int Width, int Height, int X, int Y);

/// <summary>One little-endian draw packet returned by the PC battle effect module.</summary>
public readonly ref struct BattleDrawPacket
{
    private readonly ReadOnlySpan<byte> data;

    public int Length => data.Length;
    public byte Code => data[7];
    public int Kind => Code & 0xFC;
    public bool ScreenCopy => Kind is 0x44 or 0x48;
    public bool PointSample => Kind == 0x4C;
    public bool Textured => (Code & 4) != 0 || Kind == 0x48;
    public bool SemiTransparent => (Code & 2) != 0;
    public bool Shaded => (Code & 16) != 0 || Kind == 0x48;
    public bool Polygon => (Code & 0xE0) == 0x20 || ScreenCopy || PointSample;
    public bool Line => Kind is 0x40 or 0x50;
    public int PolygonSize => (Code & 8) != 0 || ScreenCopy ? 4 : 3;
    public int Palette => Textured ? Word(14) : 0;
    public bool OpensArea => Word(10) != 0;
    public Vector2 Position => Code == 0xE5 ? new Vector2(Word(8), Word(10)) : Point(8);
    public Vector2 LineEnd => Point(Shaded ? 16 : 12);
    public Vector2 SpriteOrigin => Textured ? Texel(12) : default;
    public Vector2 SpriteSize => (Code & 24) switch
    {
        0 => Point(Textured ? 16 : 12),
        8 => Vector2.One,
        16 => new Vector2(8),
        _ => new Vector2(16)
    };

    // The image move ABI packs the first coordinate in the upper half-word.
    // The vertical source origin may be above the visible display.
    public BattleImageMove ImageMove => new(Word(10), Signed(8), Word(14), Word(12), Word(18), Word(16));

    public static int ByteCount(byte words) => (words + 1) * 4;

    public BattleDrawPacket(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8)
        {
            throw new InvalidDataException("Truncated battle draw header.");
        }
        int size = ByteCount(bytes[3]);
        if (size > bytes.Length || size < RequiredBytes(bytes[7]))
        {
            throw new InvalidDataException($"Invalid length {size} for battle draw packet 0x{bytes[7]:X2}.");
        }
        data = bytes[..size];
    }

    private static int RequiredBytes(int code)
    {
        if (code >= 0xE0)
        {
            return code switch
            {
                0xE1 or 0xE2 or 0xE3 or 0xE6 => 8,
                0xE4 or 0xE5 => 12,
                0xE7 => 20,
                _ => throw new InvalidDataException($"Unsupported battle drawing control 0x{code:X2}.")
            };
        }
        // Tag, color word(s), positions and optional interleaved UV words.
        return (code & 0xFC) switch
        {
            0x20 => 20,
            0x24 => 32,
            0x28 => 24,
            0x2C or 0x44 or 0x4C => 40,
            0x30 => 28,
            0x34 => 40,
            0x38 => 36,
            0x3C or 0x48 => 52,
            0x40 => 16,
            0x50 => 20,
            0x60 => 16,
            0x64 => 20,
            0x68 or 0x70 or 0x78 => 12,
            0x6C or 0x74 or 0x7C => 16,
            _ => throw new InvalidDataException($"Unsupported battle primitive 0x{code:X2}.")
        };
    }

    /// <summary>Embedded pages affect the current primitive only. E1 selects the persistent page.</summary>
    public int Page(int current)
    {
        if (Code == 0xE1)
        {
            return Word(4);
        }
        return Kind switch
        {
            0x24 or 0x2C or 0x44 or 0x4C => Word(22),
            0x34 or 0x3C or 0x48 => Word(26),
            _ => current
        };
    }

    public static bool IsDisplay(int page) => (page & 0x180) == 0x100 && (page & 15) < 6;

    public Vector3 Color(int vertex = 0)
    {
        int at = Shaded ? PositionOffset(vertex) - 4 : 4;
        return new Vector3(data[at], data[at + 1], data[at + 2]);
    }

    public Vector2 PolygonPosition(int vertex) => Point(PositionOffset(vertex));
    public Vector2 PolygonTexel(int vertex) => Texel(PositionOffset(vertex) + 4);

    private int PositionOffset(int vertex)
    {
        int stride = 4 + (Shaded ? 4 : 0) + (Textured ? 4 : 0);
        return 8 + vertex * stride;
    }

    private Vector2 Point(int at) => new(Signed(at), Signed(at + 2));
    private Vector2 Texel(int at) => new(data[at], data[at + 1]);
    private int Signed(int at) => BinaryPrimitives.ReadInt16LittleEndian(data[at..]);
    private int Word(int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
}
