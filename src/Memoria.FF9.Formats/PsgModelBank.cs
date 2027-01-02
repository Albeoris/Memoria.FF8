using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>A model page covers a 128-line band within an indexed PSX texture page.</summary>
public readonly record struct PsgPage(int Page, int Y, int Palette);

/// <summary>Linked texture, model and skeletal motion sections of an effect.</summary>
public sealed record PsgModelBank(PsgModel Model, PshMotion[] Motions, PsgPage[] Pages, FieldTextureBank Textures, FieldTextureTrack[] TextureAnimations)
{
    public static PsgModelBank Read(ReadOnlyMemory<byte> images, ReadOnlyMemory<byte> geometry)
    {
        const int directory = 384;
        const int pageSize = 64 * 128 * 2;
        const int paletteSize = 256 * 2;
        if (images.Length < directory)
        {
            throw new InvalidDataException("Missing PSG bank header.");
        }

        int header = Word(0);
        int count = Word(2);
        int pages = Word(4);
        int palettes = Word(6);
        if (header != directory + 4 * count || header > images.Length || count == 0 || pages is < 1 or > 6 || palettes != pages ||
            Int(8) != pageSize * pages || Int(12) != paletteSize * palettes || images.Length - header < (pageSize + paletteSize) * pages)
        {
            throw new InvalidDataException("Invalid PSG bank directory or texture transfers.");
        }

        // The player overlays the image payload with geometry after the upload.
        // Animation pointers in the surviving directory still include the header.
        int limit = Int(16);
        int modelEnd = Int(20);
        if (modelEnd < header || limit < modelEnd || limit - header > geometry.Length)
        {
            throw new InvalidDataException("Invalid PSG bank model extent.");
        }
        PsgModel model = PsgModel.Read(geometry[..(modelEnd - header)]);
        if (model.Length != modelEnd - header)
        {
            throw new InvalidDataException("PSG bank geometry length mismatch.");
        }
        PshMotion[] motions = new PshMotion[count];
        for (int i = 0; i < count; i++)
        {
            int start = Int(directory + i * 4);
            int end = i + 1 == count ? limit : Int(directory + (i + 1) * 4);
            if (start < modelEnd || start >= end || end > limit)
            {
                throw new InvalidDataException("Invalid PSG motion extent.");
            }
            motions[i] = new PshMotion(geometry.Slice(start - header, end - start), model.Bones.Length);
        }
        ReadOnlyMemory<byte> attributes = geometry.Slice(model.Length, Int(directory) - modelEnd);
        FieldTextureBank textures = new();
        PsgPage[] transfers = new PsgPage[pages];
        textures.Upload(images.Span, header + pages * pageSize, 256, 230, 256, palettes);
        for (int i = 0; i < pages; i++)
        {
            int page = Word(24 + i * 2);
            int y = Word(48 + i * 2);
            if ((page >> 7 & 3) != 1 || y is not (0 or 128))
            {
                throw new InvalidDataException("Invalid PSG texture page format or vertical offset.");
            }
            textures.Upload(images.Span, header + i * pageSize, (page & 15) * 64, (page & 16) * 16 + y, 64, 128);
            transfers[i] = new PsgPage(page, y, (230 + i) * 64 + 16);
        }
        FieldTextureTrack[] animations = attributes.IsEmpty ? [] : FieldTextureTrack.ParsePages(attributes.Span, pages);
        return new PsgModelBank(model, motions, transfers, textures, animations);

        int Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(images.Span[offset..]);
        int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(images.Span[offset..]);
    }
}
