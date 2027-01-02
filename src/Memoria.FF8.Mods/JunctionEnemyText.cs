using System.Text;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using static System.Buffers.Binary.BinaryPrimitives;
using static Memoria.FF8.Mods.JunctionTextLayer;
using TextPair = (byte[] Original, byte[] Translation);

namespace Memoria.FF8.Mods;

public static class JunctionEnemyText
{
    private const int NameSize = 24;

    public static void Apply(ModCatalogSnapshot catalog, IResourceSource source, Dictionary<ResourceKey, EncodedResource> resources, List<ModDiagnostic> diagnostics)
    {
        HashSet<ResourceKey> seen = [];
        TextPair[]? words = null;
        foreach (ModFile file in catalog.Files)
        {
            if (TextPath(file) is not string path || !path.StartsWith("battle/c0m", StringComparison.Ordinal) || !path.EndsWith(".msd", StringComparison.Ordinal))
            {
                continue;
            }
            ResourceKey key = new(Path.ChangeExtension(path, ".dat"));
            if (NativeDataResourceFiles.Classify(key) != NativeDataResourceKind.Enemy || !seen.Add(key))
            {
                continue;
            }
            try
            {
                byte[]? data = Read(source, resources, key);
                if (data is null)
                {
                    continue;
                }
                TextPair[] pairs = ReadPairs(file);
                words ??= Words(catalog);
                bool localized = !resources.ContainsKey(key) && source.Descriptor.Language != "en";
                bool japanese = RequiresWesternEscapes(catalog, file, source);
                if (Rewrite(ref data, pairs, words, localized, japanese))
                {
                    Publish(file, resources, key, data, TextLanguage(catalog, file));
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException or UnauthorizedAccessException)
            {
                diagnostics.Add(new("Junction.InvalidEncodedResource", exception.Message, file.PackageId, file.RelativePath));
            }
        }
    }

    private static bool Rewrite(ref byte[] data, TextPair[] pairs, TextPair[] words, bool localized, bool japanese)
    {
        int count = ReadInt32LittleEndian(data);
        if (count is not (2 or 11))
        {
            throw new InvalidDataException("Enemy translations require a two- or eleven-section DAT.");
        }
        int index = count == 11 ? 6 : 0;
        int information = NativeBattleDatDirectory.Section(data, index);
        int scripts = NativeBattleDatDirectory.Section(data, index + 1);
        int end = NativeBattleDatDirectory.Section(data, index + 2);
        if (scripts - information < NameSize)
        {
            throw new InvalidDataException("Enemy information has no room for its name.");
        }
        byte[] name = ReadText(data, information, information + NameSize);
        byte[] translated = localized && pairs[0].Translation.Length > 0 ? pairs[0].Translation : Translate(name, pairs, 0, words, japanese);
        bool changed = !name.AsSpan().SequenceEqual(translated);
        if (changed)
        {
            if (translated.Length >= NameSize)
            {
                throw new InvalidDataException("The translated enemy name exceeds its 24-byte buffer.");
            }
            data.AsSpan(information, NameSize).Clear();
            translated.CopyTo(data, information);
        }
        if (end == scripts || pairs.Length == 1 && words.Length == 0 && !japanese)
        {
            return changed;
        }
        if (end - scripts < 16 || ReadInt32LittleEndian(data.AsSpan(scripts)) != 3)
        {
            throw new InvalidDataException("The enemy script section has no text directory.");
        }
        int list = checked(scripts + ReadInt32LittleEndian(data.AsSpan(scripts + 8)));
        int bank = checked(scripts + ReadInt32LittleEndian(data.AsSpan(scripts + 12)));
        if (list < scripts + 16 || list > bank || bank > end || (bank - list) % 2 != 0)
        {
            throw new InvalidDataException("Invalid enemy text directory offsets.");
        }
        using MemoryStream text = new();
        Dictionary<string, ushort> offsets = new(StringComparer.Ordinal);
        bool textChanged = false;
        byte[] directory = data[list..bank];
        int slots = directory.Length / 2;
        bool matchesLayout = slots == pairs.Length - 1 || slots == pairs.Length && ReadUInt16LittleEndian(directory.AsSpan(directory.Length - 2)) == 0;
        for (int entry = 0; entry < directory.Length; entry += 2)
        {
            int offset = ReadUInt16LittleEndian(directory.AsSpan(entry));
            // Later zeroes alias the first message or pad the offset table. FFFF denotes an absent entry.
            if (offset == ushort.MaxValue || entry > 0 && offset == 0)
            {
                continue;
            }
            byte[] original = ReadText(data, checked(bank + offset), end);
            int position = 1 + entry / 2;
            byte[] replacement = localized && matchesLayout && position < pairs.Length && pairs[position].Translation.Length > 0
                ? pairs[position].Translation
                : Translate(original, pairs, position, words, japanese);
            textChanged |= !original.AsSpan().SequenceEqual(replacement);
            string key = Encoding.Latin1.GetString(replacement);
            if (!offsets.TryGetValue(key, out ushort target))
            {
                if (text.Length >= ushort.MaxValue)
                {
                    throw new InvalidDataException("Translated enemy text exceeds its 16-bit offsets.");
                }
                target = (ushort)text.Length;
                offsets.Add(key, target);
                text.Write(replacement);
                text.WriteByte(0);
            }
            WriteUInt16LittleEndian(directory.AsSpan(entry), target);
        }
        if (!textChanged)
        {
            return changed;
        }
        int length = checked(((int)text.Length + 3) & ~3);
        int delta = length - (end - bank);
        byte[] rebuilt = new byte[checked(data.Length + delta)];
        data.AsSpan(0, list).CopyTo(rebuilt);
        directory.CopyTo(rebuilt, list);
        text.GetBuffer().AsSpan(0, (int)text.Length).CopyTo(rebuilt.AsSpan(bank));
        data.AsSpan(end).CopyTo(rebuilt.AsSpan(bank + length));
        for (int section = index + 2; section <= count; section++)
        {
            WriteInt32LittleEndian(rebuilt.AsSpan((section + 1) * 4), NativeBattleDatDirectory.Section(data, section) + delta);
        }
        data = rebuilt;
        return true;
    }

    private static byte[] ReadText(byte[] data, int start, int end)
    {
        int terminator = start < end ? Array.IndexOf(data, (byte)0, start, end - start) : -1;
        if (terminator < 0)
        {
            throw new InvalidDataException("Unterminated enemy text or invalid offset.");
        }
        return data[start..terminator];
    }
}
