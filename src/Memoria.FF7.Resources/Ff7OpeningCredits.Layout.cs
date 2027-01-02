using System.Buffers.Binary;
using System.Text;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7OpeningCredits
{
    private const int TextureCount = 6 + 4 + 16;

    public static Ff7OpeningCredits Load(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        Ff7PcExecutableImage image = installation.PcExecutableImage;
        using LgpArchive archive = installation.OpenArchive("cr");
        PcTexture[] textures = ReadTextures(image, archive);
        int coordinateScale = BinaryPrimitives.ReadInt32LittleEndian(image.ReadVirtual(0x99C5B8, sizeof(int)));
        return ReadLayout(textures, image.ReadVirtual(0x99B500, 29 * 8), image.ReadVirtual(0x99B5E8, 60 * 32), image.ReadVirtual(0x99C508, 4 * sizeof(float)), image.ReadVirtual(0x99C538, 4 * 8 * sizeof(int)), coordinateScale);
    }

    private static PcTexture[] ReadTextures(Ff7PcExecutableImage image, LgpArchive archive)
    {
        // The high-resolution renderer selects six backdrop tiles, four logo tiles and sixteen name atlases.
        PcTexture[] textures = new PcTexture[TextureCount];
        ReadOnlySpan<byte> table = image.ReadVirtual(0x99C6B0, textures.Length * sizeof(uint));
        for (int index = 0; index < textures.Length; index++)
        {
            uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(table[(index * sizeof(uint))..]);
            ReadOnlySpan<byte> data = image.ReadVirtual(pointer, 20);
            int length = data.IndexOf((byte)0);
            if (length <= 4 || !data[..length].EndsWith(".tim"u8))
            {
                throw new InvalidDataException("Invalid FFVII opening credit texture name.");
            }
            string name = Encoding.ASCII.GetString(data[..(length - 4)]) + ".tex";
            IReadOnlyList<LgpEntry> matches = archive.Find(name);
            if (matches.Count != 1)
            {
                throw new InvalidDataException($"FFVII opening credits require exactly one archive member named '{name}'.");
            }
            textures[index] = archive.ReadTexture(matches[0], name);
        }
        return textures;
    }

    internal static Ff7OpeningCredits ReadLayout(PcTexture[] textures, ReadOnlySpan<byte> ranges, ReadOnlySpan<byte> coordinates, ReadOnlySpan<byte> atlasRows, ReadOnlySpan<byte> velocities, int coordinateScale)
    {
        if (coordinateScale != CanvasWidth / 320 || textures.Length != TextureCount || ranges.IsEmpty || ranges.Length % 8 != 0 || coordinates.Length % 32 != 0 || coordinates.Length > 60 * 32 || atlasRows.Length != 4 * sizeof(float) || velocities.Length != 4 * 8 * sizeof(int))
        {
            throw new InvalidDataException("Invalid FFVII opening credit layout tables.");
        }
        int lineCount = coordinates.Length / 32;
        Page[] pages = new Page[ranges.Length / 8];
        int next = 0;
        int tick = 0;
        for (int index = 0; index < pages.Length; index++)
        {
            int start = Word(ranges, index * 2);
            int end = Word(ranges, index * 2 + 1);
            if (start != next || end > lineCount || end - start is not (2 or 4))
            {
                throw new InvalidDataException("Invalid FFVII opening credit page range.");
            }
            Line[] lines = new Line[end - start];
            int duration = 0;
            for (int line = start; line < end; line++)
            {
                Motion? leader = (line & 1) != 0 ? lines[line - start - 1].Shadow : null;
                Line strip = ReadLine(line, coordinates.Slice(line * 32, 32), velocities, atlasRows, coordinateScale, leader);
                lines[line - start] = strip;
                duration = Math.Max(duration, Math.Max(strip.Shadow.SettledTick, strip.Letters.SettledTick));
            }
            pages[index] = new(tick, duration, lines);
            next = end;
            tick = pages[index].EndTick;
        }
        if (next != lineCount)
        {
            throw new InvalidDataException("FFVII opening credit table has unassigned lines.");
        }
        return new(textures, pages);
    }

    private static Line ReadLine(int line, ReadOnlySpan<byte> data, ReadOnlySpan<byte> velocities, ReadOnlySpan<byte> atlasRows, int coordinateScale, Motion? leader)
    {
        int axis = line & 1;
        int slot = line is 38 or 39 ? 4 + axis : line % 8;
        // Positions use the 320-wide layout. Speeds, atlas rectangles and the shadow's initial one-pixel offset use display pixels.
        int shadowDistance = Math.Abs((Word(data, 6 + axis) - Word(data, 2 + axis)) * coordinateScale - 1);
        int letterDistance = Math.Abs(Word(data, 4 + axis) - Word(data, axis)) * coordinateScale;
        Motion shadow = new(Word(data, 2) * coordinateScale + 1, Word(data, 3) * coordinateScale + 1, Word(velocities, 8 + slot), Word(velocities, 24 + slot), leader?.FollowDelay(shadowDistance) ?? 0, shadowDistance);
        Motion letters = new(Word(data, 0) * coordinateScale, Word(data, 1) * coordinateScale, Word(velocities, slot), Word(velocities, 16 + slot), 0, letterDistance);
        if (shadow.Speed == 0 || letters.Speed == 0)
        {
            throw new InvalidDataException("Invalid FFVII opening credit strip velocity.");
        }
        letters = letters with { Delay = shadow.FollowDelay(letterDistance) };

        // The final packed atlases mix short captions and taller signatures with the regular four-row layout.
        int atlas = 10 + line / 4 + (line is 54 or 58 or 59 ? 1 : 0);
        int defaultTop = (int)(256 * BinaryPrimitives.ReadSingleLittleEndian(atlasRows[(line % 4 * sizeof(float))..]));
        (int top, int height) = line switch
        {
            37 => (defaultTop, 39),
            38 => (102, 39),
            39 => (141, 39),
            54 => (0, 64),
            56 => (128, 54),
            57 => (184, 72),
            58 => (128, 72),
            59 => (64, 64),
            _ => (defaultTop, 64)
        };
        return new(atlas, top, height, letters, shadow);
    }

    private static int Word(ReadOnlySpan<byte> data, int index) => BinaryPrimitives.ReadInt32LittleEndian(data[(index * sizeof(int))..]);
}
