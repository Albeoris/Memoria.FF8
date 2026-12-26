using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

public enum BattleEffectSectionKind : byte
{
    Textures,
    TextureContinuation,
    Data,
    Program,
    ModelTextures,
    Model,
    Supplement,
    Sound,
    Auxiliary,
    ExtraPages,
    Parameters
}

public readonly record struct BattleEffectSection(BattleEffectSectionKind Kind, byte Flags, ReadOnlyMemory<byte> Primary, ReadOnlyMemory<byte> Secondary);
public readonly record struct BattleEffectInstruction(byte Operation, byte A, byte B);

public sealed record BattleEffectGroup(int Bank, IReadOnlyList<BattleEffectSection> Sections)
{
    public ReadOnlyMemory<byte> Program => Sections.Single(section => section.Kind == BattleEffectSectionKind.Program).Primary;

    public IEnumerable<PsgModelBank> ReadModels()
    {
        ReadOnlyMemory<byte> images = default;
        foreach (BattleEffectSection section in Sections)
        {
            if (section.Kind == BattleEffectSectionKind.ModelTextures)
            {
                images = section.Primary;
            }
            else if (section.Kind == BattleEffectSectionKind.Model)
            {
                yield return PsgModelBank.Read(images, section.Primary);
            }
        }
    }

    public IEnumerable<EffectSupplement> ReadAttachments()
    {
        foreach (ReadOnlyMemory<byte> data in ReadSupplements())
        {
            yield return EffectSupplement.Read(data);
        }
    }

    public IEnumerable<ReadOnlyMemory<byte>> ReadSupplements()
    {
        foreach (BattleEffectSection section in Sections)
        {
            if (section.Kind != BattleEffectSectionKind.Supplement)
            {
                continue;
            }
            ReadOnlyMemory<byte> data = section.Primary;
            int directory = BinaryPrimitives.ReadInt32LittleEndian(data.Span);
            if (directory < 8 || directory % 4 != 0 || directory > data.Length)
            {
                throw new InvalidDataException("Invalid effect supplement directory.");
            }
            int start = directory;
            for (int i = 4; i < directory; i += 4)
            {
                int end = BinaryPrimitives.ReadInt32LittleEndian(data.Span[i..]);
                if (end < start || end % 4 != 0 || end > data.Length)
                {
                    throw new InvalidDataException("Invalid effect supplement boundary.");
                }
                yield return data[start..end];
                start = end;
            }
        }
    }

    public FieldTextureBank ReadTextureBank()
    {
        return FieldTextureBank.FromEffect(Sections);
    }
}

/// <summary>Sector directory and control stream of a PC battle effect. All sections reference the original buffer.</summary>
public sealed record BattleEffectArchive(IReadOnlyList<BattleEffectGroup> Groups, IReadOnlyList<BattleEffectInstruction> Instructions)
{
    private const int Sector = 2048;
    private const int StreamStart = Sector / 2;

    public static BattleEffectArchive Read(ReadOnlyMemory<byte> data)
    {
        if (data.Length < Sector || data.Length % Sector != 0)
        {
            throw new InvalidDataException("A battle effect must contain complete sectors.");
        }

        int cursor = 0;
        int offset = Sector;
        int count = Word();
        if (count is 0 or > StreamStart / 4)
        {
            throw new InvalidDataException("Invalid effect group count.");
        }

        BattleEffectGroup[] groups = new BattleEffectGroup[count];
        for (int i = 0; i < count; i++)
        {
            int bank = Word();
            int records = Word();
            if (bank > 1 || records == 0 || records > (StreamStart - cursor) / 4)
            {
                throw new InvalidDataException("Invalid effect group header.");
            }

            BattleEffectSection[] sections = new BattleEffectSection[records];
            for (int j = 0; j < records; j++)
            {
                int descriptor = Word();
                BattleEffectSectionKind kind = (BattleEffectSectionKind)(descriptor & 255);
                byte flags = (byte)(descriptor >> 8);
                if (kind > BattleEffectSectionKind.Parameters)
                {
                    throw new InvalidDataException($"Unknown effect record {kind}.");
                }
                ReadOnlyMemory<byte> primary = Take(Word());
                if (primary.IsEmpty)
                {
                    throw new InvalidDataException("Missing effect section data.");
                }
                ReadOnlyMemory<byte> secondary = kind == BattleEffectSectionKind.Data && flags != 0 ? Take(Word()) : default;
                sections[j] = new(kind, flags, primary, secondary);
            }
            if (sections[0].Kind != BattleEffectSectionKind.Textures || sections.Count(section => section.Kind == BattleEffectSectionKind.Program) != 1)
            {
                throw new InvalidDataException("Invalid effect texture or program directory.");
            }
            groups[i] = new BattleEffectGroup(bank, sections);
        }

        if (offset != data.Length)
        {
            throw new InvalidDataException("Effect data left outside the sector directory.");
        }

        List<BattleEffectInstruction> instructions = [];
        for (int position = StreamStart; position <= Sector - 3; position += 3)
        {
            ReadOnlySpan<byte> command = data.Span.Slice(position, 3);
            if (command[0] == 0)
            {
                return new BattleEffectArchive(groups, instructions.ToArray());
            }
            instructions.Add(new(command[0], command[1], command[2]));
        }
        throw new InvalidDataException("Missing effect sequence terminator.");

        int Word()
        {
            if (cursor > StreamStart - 2)
            {
                throw new InvalidDataException("Effect directory overlaps the control stream.");
            }
            int value = BinaryPrimitives.ReadUInt16LittleEndian(data.Span[cursor..]);
            cursor += 2;
            return value;
        }

        ReadOnlyMemory<byte> Take(int sectors)
        {
            int length = sectors * Sector;
            if (length > data.Length - offset)
            {
                throw new InvalidDataException("Truncated battle effect section.");
            }
            ReadOnlyMemory<byte> block = data.Slice(offset, length);
            offset += length;
            return block;
        }
    }
}
