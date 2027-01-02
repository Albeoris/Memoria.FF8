using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public static partial class JunctionTextLayer
{
    // Each entry owns one of the consecutive string sections 31 through 55.
    private static readonly (int Section, int Stride, int Fields, int OriginalCount)[] KernelTables =
    [
        (0, 8, 2, 39), (1, 60, 2, 57), (2, 132, 2, 16), (3, 20, 1, 384), (4, 12, 1, 33),
        (5, 24, 2, 4), (6, 36, 1, 11), (7, 24, 2, 33), (8, 4, 2, 166), (9, 20, 1, 16),
        (11, 8, 2, 20), (12, 8, 2, 19), (13, 8, 2, 19), (14, 8, 2, 20), (15, 8, 2, 5),
        (16, 8, 2, 9), (17, 8, 2, 24), (18, 24, 2, 5), (19, 16, 2, 16), (21, 24, 2, 8),
        (22, 32, 2, 10), (24, 8, 2, 2), (25, 20, 1, 5), (28, 12, 1, 16), (30, 2, 1, 128)
    ];

    internal static void Apply(ModCatalogSnapshot catalog, IResourceSource source, Dictionary<ResourceKey, EncodedResource> resources, List<ModDiagnostic> notices, List<ModDiagnostic> failures)
    {
        ModFile? owner = catalog.Files.FirstOrDefault(file => TextPath(file) == "namedic.msd");
        if (owner is null)
        {
            return;
        }
        try
        {
            var words = ReadPairs(owner);
            ResourceKey dictionaryKey = new("main/namedic.bin");
            if (resources.TryGetValue(dictionaryKey, out EncodedResource? dictionary) && dictionary.Content.Provenance.StartsWith(owner.PackageId + ":", StringComparison.Ordinal))
            {
                ModFile dictionaryFile = catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == dictionary.Content.Provenance);
                Publish(dictionaryFile, resources, dictionaryKey, Read(source, resources, dictionaryKey)!, TextLanguage(catalog, dictionaryFile));
            }
            ModFile? kernel = catalog.Files.FirstOrDefault(file => TextPath(file) == "kernel.msd");
            ResourceKey key = new("main/kernel.bin");
            if (kernel is not null && Read(source, resources, key) is byte[] data)
            {
                owner = kernel;
                bool localized = !resources.ContainsKey(key) && source.Descriptor.Language != "en";
                byte[] translated = TranslateKernel(data, ReadPairs(kernel), words, localized, RequiresWesternEscapes(catalog, kernel, source));
                Publish(kernel, resources, key, translated, TextLanguage(catalog, kernel));
            }
            ModFile? moves = catalog.Files.FirstOrDefault(file => TextPath(file) == "pet_exp.msd");
            ResourceKey records = new("menu/pet_exp.bin");
            ResourceKey messages = new("menu/pet_exp.msg");
            if (moves is not null && Read(source, resources, records) is byte[] training && Read(source, resources, messages) is byte[] text)
            {
                owner = moves;
                byte[] translated = RewriteStrings(training, text, 8, 2, ReadPairs(moves), [], 0, training.Length / 8, !resources.ContainsKey(messages) && source.Descriptor.Language != "en", RequiresWesternEscapes(catalog, moves, source));
                Publish(moves, resources, records, training);
                Publish(moves, resources, messages, translated, TextLanguage(catalog, moves));
            }
            JunctionEnemyText.Apply(catalog, source, resources, notices);
            JunctionMenuText.Apply(catalog, source, resources, notices);
            JunctionFieldText.Apply(catalog, source, resources, notices);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or ArgumentException or NotSupportedException or OverflowException)
        {
            failures.Add(new("Junction.InvalidTextResource", exception.Message, owner.PackageId, owner.RelativePath));
        }
    }

    private static byte[] TranslateKernel(byte[] data, (byte[] Original, byte[] Translation)[] pairs, (byte[] Original, byte[] Translation)[] words, bool localizedBase, bool japanese)
    {
        int[] offsets = NativeKernelDirectory.Read(data);
        int Count(int index, int stride) => (offsets[index + 1] - offsets[index]) / stride;
        bool exactLayout = pairs.Length == KernelTables.Sum(table => Count(table.Section, table.Stride) * table.Fields);
        using MemoryStream result = new();
        result.Write(data.AsSpan(0, offsets[31]));
        int position = 0;
        int section = 31;
        foreach (var table in KernelTables)
        {
            int count = exactLayout ? Count(table.Section, table.Stride) : table.OriginalCount;
            Span<byte> records = result.GetBuffer().AsSpan(offsets[table.Section], offsets[table.Section + 1] - offsets[table.Section]);
            byte[] text = RewriteStrings(records, data.AsSpan(offsets[section], offsets[section + 1] - offsets[section]), table.Stride, table.Fields, pairs, words, position, count, localizedBase && exactLayout, japanese);
            BinaryPrimitives.WriteInt32LittleEndian(result.GetBuffer().AsSpan(4 + 4 * section), checked((int)result.Position));
            result.Write(text);
            position += count * table.Fields;
            section++;
        }
        return result.ToArray();
    }

    private static byte[] RewriteStrings(Span<byte> records, ReadOnlySpan<byte> text, int stride, int fields, (byte[] Original, byte[] Translation)[] pairs, (byte[] Original, byte[] Translation)[] words, int first, int count, bool localizedBase, bool japanese)
    {
        if (records.Length % stride != 0)
        {
            throw new InvalidDataException("A text table references an incomplete record.");
        }
        using MemoryStream result = new();
        Dictionary<string, ushort> offsets = new(StringComparer.Ordinal);
        for (int row = 0; row < records.Length / stride; row++)
        {
            for (int field = 0; field < fields; field++)
            {
                Span<byte> pointer = records.Slice(row * stride + field * 2, 2);
                ushort offset = BinaryPrimitives.ReadUInt16LittleEndian(pointer);
                if (offset == ushort.MaxValue)
                {
                    continue;
                }
                int length = offset < text.Length ? text[offset..].IndexOf((byte)0) : -1;
                if (length < 0)
                {
                    throw new InvalidDataException("A native string is outside its text table.");
                }
                int position = row < count ? first + row * fields + field : -1;
                byte[] translated = localizedBase && (uint)position < pairs.Length
                    ? pairs[position].Translation
                    : Translate(text.Slice(offset, length).ToArray(), pairs, position, words, japanese);
                string identity = Convert.ToHexString(translated);
                if (!offsets.TryGetValue(identity, out ushort address))
                {
                    address = checked((ushort)result.Length);
                    offsets.Add(identity, address);
                    result.Write(translated);
                    result.WriteByte(0);
                    if (result.Length >= ushort.MaxValue)
                    {
                        throw new InvalidDataException("Translated strings exceed their native offset range.");
                    }
                }
                BinaryPrimitives.WriteUInt16LittleEndian(pointer, address);
            }
        }
        return result.ToArray();
    }
}
