using System.Buffers.Binary;
using Memoria.FF8.Resources;
using TextPair = (byte[] Original, byte[] Translation);

namespace Memoria.FF8.Mods;

/// <summary>Applies Junction text pairs to menu resources before the native menu readers resolve their pointers.</summary>
public static class JunctionMenuText
{
    private static readonly ResourceKey Header = new("menu/mngrphd.bin");
    private static readonly ResourceKey Data = new("menu/mngrp.bin");

    private sealed class Translations(TextPair[] pairs, TextPair[] words, bool localizedBase, bool japanese, bool information = false)
    {
        public int Count => pairs.Length;

        public byte[] Translate(byte[] original, int index)
        {
            if (localizedBase && (uint)index < pairs.Length)
            {
                return pairs[index].Translation;
            }
            return JunctionTextLayer.Translate(original, pairs, index, words, japanese, information);
        }
    }

    public static void Apply(ModCatalogSnapshot catalog, IResourceSource source, Dictionary<ResourceKey, EncodedResource> resources, List<ModDiagnostic> diagnostics)
    {
        Dictionary<string, ModFile> files = new(StringComparer.OrdinalIgnoreCase);
        foreach (ModFile file in catalog.Files)
        {
            string? path = JunctionTextLayer.TextPath(file);
            if (path == "mmag.bin")
            {
                files.TryAdd(path, file);
            }
            else if (path?.StartsWith("mngrp/", StringComparison.Ordinal) == true)
            {
                files.TryAdd(path[6..], file);
            }
        }
        ResourceKey magazine = new("menu/mmag.bin");
        if (files.Remove("mmag.bin", out ModFile? pages) && JunctionTextLayer.Read(source, resources, magazine) is { } menu)
        {
            byte[] replacements = pages.ReadBytes();
            int half = replacements.Length / 2;
            const int pageSize = 68;
            for (int i = 0; i + pageSize <= Math.Min(half, menu.Length); i += pageSize)
            {
                Span<byte> page = menu.AsSpan(i, pageSize);
                if (page.SequenceEqual(replacements.AsSpan(i, pageSize)))
                {
                    replacements.AsSpan(half + i, pageSize).CopyTo(page);
                }
            }
            JunctionTextLayer.Publish(pages, resources, magazine, menu);
        }
        if (files.Count == 0)
        {
            return;
        }
        ModFile owner = files.Values.First();
        if (JunctionTextLayer.Read(source, resources, Header) is not { Length: 2048 } header || JunctionTextLayer.Read(source, resources, Data) is not { } data)
        {
            diagnostics.Add(new("Junction.MenuText", "The selected resources lack the menu group or its 256-slot index.", owner.PackageId, owner.RelativePath));
            return;
        }

        Dictionary<int, byte[]> slots = [];
        for (int i = 0; i < 256; i++)
        {
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(i * 8));
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(i * 8 + 4));
            if (length == 0)
            {
                continue;
            }
            if ((offset & 1) == 0 || (ulong)offset - 1 + length > (ulong)data.Length)
            {
                throw new InvalidDataException($"Invalid uncompressed menu slot {i}.");
            }
            slots.Add(i, data.AsSpan((int)offset - 1, (int)length).ToArray());
        }

        HashSet<int> replaced = ReplaceGroups(files, slots);
        TextPair[] words = JunctionTextLayer.Words(catalog);
        bool japanese = JunctionTextLayer.RequiresWesternEscapes(catalog, owner, source);
        bool localizedBase = !source.Descriptor.Language.Equals("en", StringComparison.OrdinalIgnoreCase) && !resources.ContainsKey(Data);
        foreach (int slot in slots.Keys.ToArray())
        {
            if (replaced.Contains(slot) || !files.TryGetValue($"{(slot == 179 ? 177 : slot):D3}.msd", out ModFile? file))
            {
                continue;
            }
            Translations translations = new(JunctionTextLayer.ReadPairs(file), words, localizedBase, japanese);
            byte[] original = slots[slot];
            switch (slot)
            {
                case <= 2:
                    slots[slot] = MenuGroup(original, translations);
                    break;
                case >= 87 and <= 90 or >= 95 and <= 126 or >= 160 and <= 167 or 204:
                    int position = 0;
                    bool test = slot is >= 95 and <= 126;
                    slots[slot] = Table(original, translations, ref position, test, !test);
                    break;
                case 177 or 179:
                    TutorialNames(original, translations);
                    break;
                case >= 196 and <= 200 when slots.TryGetValue(slot - 8, out byte[]? records) && !replaced.Contains(slot - 8):
                    slots[slot] = Refinement(records, original, translations);
                    break;
            }
        }
        if (files.TryGetValue("information.msd", out ModFile? information) && slots.ContainsKey(127) && !replaced.Overlaps(Enumerable.Range(127, 7)))
        {
            Information(slots, new(JunctionTextLayer.ReadPairs(information), words, localizedBase, japanese, information: true));
        }

        using MemoryStream output = new();
        foreach ((int slot, byte[] body) in slots)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(slot * 8), checked((uint)output.Position + 1));
            int size = checked((body.Length + 2047) & ~2047);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(slot * 8 + 4), (uint)size);
            output.Write(body);
            output.SetLength(output.Length + size - body.Length);
            output.Position = output.Length;
        }
        JunctionTextLayer.Publish(owner, resources, Data, output.ToArray(), JunctionTextLayer.TextLanguage(catalog, owner));
        JunctionTextLayer.Publish(owner, resources, Header, header);
    }

    private static HashSet<int> ReplaceGroups(Dictionary<string, ModFile> files, Dictionary<int, byte[]> slots)
    {
        HashSet<int> replaced = [];
        if (!files.TryGetValue("slots.org", out ModFile? manifest))
        {
            return replaced;
        }
        byte[] bytes = manifest.ReadBytes();
        if (bytes.Length % 16 != 0)
        {
            throw new InvalidDataException("A menu slot checksum record must contain 16 bytes.");
        }
        var entries = Enumerable.Range(0, bytes.Length / 16).Select(index => (
            Slot: BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(index * 16)),
            Group: BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(index * 16 + 4)),
            Checksum: BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(index * 16 + 8))));
        foreach (var group in entries.GroupBy(item => item.Group))
        {
            if (!group.All(item => slots.TryGetValue(item.Slot, out byte[]? data) && Checksum(data) == item.Checksum && files.ContainsKey($"{item.Slot:D3}.bin")))
            {
                continue;
            }
            foreach (var item in group)
            {
                slots[item.Slot] = files[$"{item.Slot:D3}.bin"].ReadBytes();
                replaced.Add(item.Slot);
            }
        }
        return replaced;
    }

    private static ulong Checksum(byte[] bytes)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte value in bytes)
        {
            hash = unchecked((hash ^ value) * 1099511628211UL);
        }
        return hash;
    }

    private static byte[] MenuGroup(byte[] data, Translations translations)
    {
        int count = Word(data, 0);
        int position = 0;
        using MemoryStream output = new();
        output.Write(data.AsSpan(0, 2 + 2 * count));
        for (int i = 1; i <= count; i++)
        {
            int offset = Word(data, i * 2);
            if (offset != 0)
            {
                SetWord(output.GetBuffer(), i * 2, (int)output.Length);
                output.Write(Table(data.AsSpan(offset), translations, ref position, false, false));
                Align(output);
            }
        }
        return output.ToArray();
    }

    private static byte[] Table(ReadOnlySpan<byte> data, Translations translations, ref int position, bool test, bool extend)
    {
        int oldCount = Word(data, 0);
        int count = extend ? Math.Max(oldCount, translations.Count) : oldCount;
        using MemoryStream output = new();
        output.Write(new byte[checked((ushort)count) * 2 + 2]);
        SetWord(output.GetBuffer(), 0, count);
        for (int i = 0; i < count; i++)
        {
            int source = i < oldCount ? Word(data, 2 + i * 2) : 0;
            byte[] original = source == 0 ? [] : Text(data, source + (test ? 1 : 0));
            byte[] text = translations.Translate(original, position + i);
            if (source == 0 && text.Length == 0)
            {
                continue;
            }
            // Tutorial readers derive each text's span from the next physical offset.
            SetWord(output.GetBuffer(), 2 + i * 2, (int)output.Length);
            if (test)
            {
                output.WriteByte(source == 0 ? (byte)0 : data[source]);
            }
            output.Write(text);
            output.WriteByte(0);
        }
        position += oldCount;
        return output.ToArray();
    }

    private static byte[] Refinement(byte[] records, byte[] source, Translations translations)
    {
        using MemoryStream output = new();
        for (int offset = 0; offset + 8 <= records.Length; offset += 8)
        {
            if (records.AsSpan(offset, 8).IndexOfAnyExcept((byte)0) < 0)
            {
                continue;
            }
            byte[] original = Text(source, Word(records, offset));
            byte[] text = translations.Translate(original, offset / 8);
            // Refinement records require strictly increasing offsets even for identical descriptions.
            SetWord(records, offset, (int)output.Length);
            output.Write(text);
            output.WriteByte(0);
        }
        return output.Length == 0 ? source : output.ToArray();
    }

    private static void TutorialNames(byte[] records, Translations translations)
    {
        for (int i = 0; i < 16; i++)
        {
            Span<byte> name = records.AsSpan(i * 68, 12);
            byte[] original = name.TrimEnd((byte)0).ToArray();
            byte[] text = translations.Translate(original, i);
            if (!text.AsSpan().SequenceEqual(original))
            {
                name.Clear();
                text.AsSpan(0, Math.Min(text.Length, 11)).CopyTo(name);
            }
        }
    }

    private static void Information(Dictionary<int, byte[]> slots, Translations translations)
    {
        byte[] index = slots[127];
        int count = BinaryPrimitives.ReadInt32LittleEndian(index);
        if ((uint)count > index.Length / 4 - 1)
        {
            throw new InvalidDataException("Invalid menu information page directory.");
        }
        Dictionary<int, MemoryStream> pages = [];
        for (int i = 0; i < count; i++)
        {
            int entry = (i + 1) * 4;
            int offset = Word(index, entry);
            int slot = 128 + Word(index, entry + 2);
            if (slot > 133 || !slots.TryGetValue(slot, out byte[]? source))
            {
                throw new InvalidDataException($"Missing menu information slot {slot}.");
            }
            if (!pages.TryGetValue(slot, out MemoryStream? output))
            {
                pages.Add(slot, output = new());
            }
            int start = (int)output.Length;
            SetWord(index, entry, start);
            output.Write(source.AsSpan(offset, 8));
            int cursor = offset + 8;
            for (int part = 0; part < 2; part++)
            {
                byte[] original = Text(source, cursor);
                cursor += original.Length + 1;
                output.Write(translations.Translate(original, i * 2 + part));
                output.WriteByte(0);
            }
            SetWord(output.GetBuffer(), start + 6, (int)output.Length - start);
            Align(output);
        }
        foreach ((int slot, MemoryStream pagesInSlot) in pages)
        {
            slots[slot] = pagesInSlot.ToArray();
            pagesInSlot.Dispose();
        }
    }

    private static void Align(MemoryStream output)
    {
        while (output.Length % 4 != 0)
        {
            output.WriteByte(0);
        }
    }

    private static int Word(ReadOnlySpan<byte> bytes, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    }

    private static void SetWord(Span<byte> bytes, int offset, int value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[offset..], checked((ushort)value));
    }

    private static byte[] Text(ReadOnlySpan<byte> bytes, int offset)
    {
        int end = (uint)offset < bytes.Length ? bytes[offset..].IndexOf((byte)0) : -1;
        if (end < 0)
        {
            throw new InvalidDataException("Missing terminated menu string.");
        }
        return bytes.Slice(offset, end).ToArray();
    }
}
