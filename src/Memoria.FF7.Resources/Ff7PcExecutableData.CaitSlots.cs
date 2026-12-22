using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed class Ff7CaitSlotResources
{
    private readonly byte[] symbols;
    private readonly byte[] outcomes;
    private readonly byte[] modifiers;

    internal Ff7CaitSlotResources(byte[] symbols, byte[] outcomes, byte[] modifiers)
    {
        if (symbols.Any(symbol => symbol > 5) || outcomes.Any(symbol => symbol > 5))
        {
            throw new InvalidDataException("A Cait Sith reel contains an unknown symbol.");
        }
        this.symbols = symbols;
        this.outcomes = outcomes;
        this.modifiers = modifiers;
    }

    public byte Symbol(int reel, int index) => symbols[(reel << 4) + (index & 15)];

    public byte Attack(byte first, byte second, byte third)
    {
        for (int index = 0; index < outcomes.Length; index += 3)
        {
            if (outcomes[index] == first && outcomes[index + 1] == second && outcomes[index + 2] == third)
            {
                return index == 0 ? (byte)0 : (byte)(0x68 + index / 3);
            }
        }
        return 0x6F;
    }

    public byte TransformStat(int index, int total, int participants)
    {
        int average = total / participants;
        return (byte)Math.Clamp(average + average * unchecked((sbyte)modifiers[index]) / 100, 0, byte.MaxValue);
    }
}

public sealed partial class Ff7PcExecutableData
{
    public static Ff7CaitSlotResources LoadCaitSlots(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        return new(image.ReadVirtual(0x91E9D8, 48), image.ReadVirtual(0x8FF278, 21), image.ReadVirtual(0x7B77C8, 8));
    }

    public static PcTextureImage[] LoadCaitSlotImages(Ff7Installation installation)
    {
        using LgpArchive archive = installation.OpenArchive(Ff7ResourceRole.MenuArchive);
        PcTexture upper = ReadPage("ketcy2a.tex", 256);
        PcTexture lower = ReadPage("ketcy2b.tex", 32);
        byte[] coordinates = GetNativeImage(installation).ReadVirtual(0x91EA68, 3 * 32);
        Dictionary<(int Left, int Top, int Palette), PcTextureImage> decoded = [];
        PcTextureImage[] images = new PcTextureImage[18];
        for (int reel = 0; reel < 3; reel++)
        {
            for (int symbol = 0; symbol < 6; symbol++)
            {
                int offset = reel * 32 + symbol * 4;
                int left = BinaryPrimitives.ReadUInt16LittleEndian(coordinates.AsSpan(offset));
                int top = BinaryPrimitives.ReadUInt16LittleEndian(coordinates.AsSpan(offset + 2));
                int palette = symbol == 0 ? 1 : 2;
                if (!decoded.TryGetValue((left, top, palette), out PcTextureImage? image))
                {
                    if (left + 64 > upper.Width || top + 96 > upper.Height + lower.Height)
                    {
                        throw new InvalidDataException("A Slots symbol extends past its native texture pages.");
                    }
                    uint[] pixels = new uint[64 * 96];
                    PcTextureImage? upperReplacement = upper.GetExternalImage(palette);
                    PcTextureImage? lowerReplacement = lower.GetExternalImage(palette);
                    for (int y = 0; y < 96; y++)
                    {
                        bool split = top + y >= upper.Height;
                        int row = split ? top + y - upper.Height : top + y;
                        PcTexture page = split ? lower : upper;
                        PcTextureImage? replacement = split ? lowerReplacement : upperReplacement;
                        for (int x = 0; x < 64; x++)
                        {
                            int column = left + x;
                            if (replacement is not null)
                            {
                                int source = row * replacement.Height / page.Height * replacement.Width + column * replacement.Width / page.Width;
                                pixels[y * 64 + x] = replacement.Argb.Span[source];
                            }
                            else
                            {
                                byte color = page.Pixels.Span[row * page.Width + column];
                                pixels[y * 64 + x] = page.Palettes[palette][color];
                            }
                        }
                    }
                    image = new(64, 96, pixels);
                    decoded.Add((left, top, palette), image);
                }
                images[reel * 6 + symbol] = image;
            }
        }
        return images;

        PcTexture ReadPage(string name, int height)
        {
            LgpEntry entry = archive.Find(name).Single();
            PcTexture page = installation.BindTexture(PcTexture.Read(archive.ReadEntry(entry)), "menu/" + name);
            if (page.Width != 256 || page.Height != height || page.BytesPerPixel != 1 || page.Palettes.Count < 3)
            {
                throw new InvalidDataException($"Invalid FFVII Slots texture page {name}.");
            }
            return page;
        }
    }
}
