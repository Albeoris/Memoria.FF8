using System.Buffers.Binary;
using System.Collections;

namespace Memoria.FF7.Formats;

public sealed record PcFieldEntity(string Name, IReadOnlyList<ushort> ScriptOffsets);

public sealed class PcFieldScripts
{
    private PcFieldScripts(byte[] data, byte modelCount, short scale, ushort textOffset, string creator, string name, PcFieldEntity[] entities, uint[] akaoOffsets, IReadOnlyList<ReadOnlyMemory<byte>> texts, bool japaneseText, string field, IFf7TextLocalizer? localizer)
    {
        Data = data;
        ModelCount = modelCount;
        Scale = scale;
        TextOffset = textOffset;
        Creator = creator;
        Name = name;
        Entities = Array.AsReadOnly(entities);
        AkaoOffsets = Array.AsReadOnly(akaoOffsets);
        Texts = texts;
        JapaneseText = japaneseText;
        dialogue = new(texts, japaneseText, localizer, field);
    }
    public ReadOnlyMemory<byte> Data { get; }
    public byte ModelCount { get; }
    public short Scale { get; }
    public ushort TextOffset { get; }
    public string Creator { get; }
    public string Name { get; }
    public IReadOnlyList<PcFieldEntity> Entities { get; }
    public IReadOnlyList<uint> AkaoOffsets { get; }
    public IReadOnlyList<ReadOnlyMemory<byte>> Texts { get; }
    public bool JapaneseText { get; }

    private readonly Ff7DialogueTextTable dialogue;
    public string? Translation(int index) => dialogue.Translation(index);
    public IReadOnlyList<FieldTextToken> ReadText(int index) => dialogue.Read(index);

    public bool IsAudioPointer(int index)
    {
        int relative = BinaryPrimitives.ReadUInt16LittleEndian(Data.Span[(TextOffset + 2 + index * 2)..]);
        int start = TextOffset + relative;
        return AkaoOffsets.Contains((uint)start) && Data.Span[start..].StartsWith("AKAO"u8);
    }

    public static PcFieldScripts Read(ReadOnlySpan<byte> source, bool japaneseText = false)
    {
        return ReadLocalized(source, japaneseText, string.Empty, null);
    }

    public static PcFieldScripts ReadLocalized(ReadOnlySpan<byte> source, bool japaneseText, string field, IFf7TextLocalizer? localizer)
    {
        BinaryCursor cursor = new(source);
        if (cursor.U16() != 0x0502)
        {
            throw new InvalidDataException("Unsupported FF7 PC script section version.");
        }
        byte entityCount = cursor.U8();
        byte models = cursor.U8();
        ushort textOffset = cursor.U16();
        ushort akaoCount = cursor.U16();
        short scale = cursor.I16();
        cursor.Skip(6);
        string creator = cursor.Ascii(8);
        string name = cursor.Ascii(8);
        string[] names = new string[entityCount];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = cursor.Ascii(8);
        }
        uint[] akao = new uint[akaoCount];
        for (int i = 0; i < akao.Length; i++)
        {
            akao[i] = cursor.U32();
            if (akao[i] > source.Length)
            {
                throw new InvalidDataException("FF7 script AKAO offset exceeds its section.");
            }
        }
        int codeStart = checked(cursor.Position + entityCount * 64);
        bool textless = textOffset == source.Length || textOffset == source.Length - 1 && source[textOffset] == 0 || textOffset <= source.Length && akao.Contains((uint)textOffset) && source[textOffset..].StartsWith("AKAO"u8);
        if (textOffset < codeStart || textOffset > source.Length || !textless && textOffset > source.Length - 2)
        {
            throw new InvalidDataException("FF7 script text offset overlaps its directory or exceeds its section.");
        }
        PcFieldEntity[] entities = new PcFieldEntity[entityCount];
        for (int i = 0; i < entities.Length; i++)
        {
            ushort[] entries = new ushort[32];
            for (int script = 0; script < entries.Length; script++)
            {
                entries[script] = cursor.U16();
                // Unused slots can alias the text region; retain the native section-relative address.
                if (entries[script] < codeStart || entries[script] >= source.Length)
                {
                    throw new InvalidDataException($"FF7 entity {i} script {script} entry offset is outside the section payload.");
                }
            }
            entities[i] = new PcFieldEntity(names[i], Array.AsReadOnly(entries));
        }
        byte[] data = source.ToArray();
        if (textless)
        {
            // An empty text allocation can end with one zero padding byte, at section end, or at its first audio allocation.
            return new PcFieldScripts(data, models, scale, textOffset, creator, name, entities, akao, [], japaneseText, field, localizer);
        }
        cursor.Seek(textOffset);
        ushort textCount = cursor.U16();
        if (textCount > cursor.Remaining / 2)
        {
            throw new InvalidDataException("FF7 text directory exceeds its section.");
        }
        int[] textStarts = new int[textCount];
        int minimumTextOffset = 2 + textCount * 2;
        for (int i = 0; i < textStarts.Length; i++)
        {
            int relative = cursor.U16();
            int start = textOffset + relative;
            if (relative < minimumTextOffset || start >= source.Length)
            {
                throw new InvalidDataException($"FF7 text {i} offset is invalid.");
            }
            textStarts[i] = start;
        }
        return new PcFieldScripts(data, models, scale, textOffset, creator, name, entities, akao, new TextDirectory(data, textStarts, japaneseText), japaneseText, field, localizer);
    }

    private sealed class TextDirectory(byte[] data, int[] starts, bool japaneseText) : IReadOnlyList<ReadOnlyMemory<byte>>
    {
        // Zero means unread. Include the terminator so an empty text has a cached extent of one.
        private readonly int[] extents = new int[starts.Length];

        public int Count => starts.Length;
        public ReadOnlyMemory<byte> this[int index]
        {
            get
            {
                int start = starts[index];
                int extent = Volatile.Read(ref extents[index]);
                if (extent == 0)
                {
                    extent = FieldText.FindTerminatedLength(data.AsSpan(start), japaneseText) + 1;
                    Volatile.Write(ref extents[index], extent);
                }
                return data.AsMemory(start, extent - 1);
            }
        }

        public IEnumerator<ReadOnlyMemory<byte>> GetEnumerator()
        {
            for (int index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
