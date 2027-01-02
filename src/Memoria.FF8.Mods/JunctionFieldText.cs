using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using static System.Buffers.Binary.BinaryPrimitives;
using static Memoria.FF8.Mods.JunctionTextLayer;

namespace Memoria.FF8.Mods;

/// <summary>Applies Junction text variants to the selected room members and world settings.</summary>
public static class JunctionFieldText
{
    public static void Apply(ModCatalogSnapshot catalog, IResourceSource source, Dictionary<ResourceKey, EncodedResource> resources, List<ModDiagnostic> diagnostics)
    {
        Dictionary<string, ModFile> files = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> rooms = new(StringComparer.Ordinal);
        foreach (ModFile file in catalog.Files)
        {
            if (TextPath(file) is not string path)
            {
                continue;
            }
            if (path.Split('/') is ["field" or "room", string member])
            {
                string room = Path.GetFileNameWithoutExtension(member);
                if (room.Length < 2 || room.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
                {
                    continue;
                }
                rooms.Add(room);
            }
            else if (path is not ("worldmap.msd" or "world_places.msd"))
            {
                continue;
            }
            files.TryAdd(path, file);
        }
        if (files.Count == 0)
        {
            return;
        }

        var words = Words(catalog);
        foreach (string room in rooms)
        {
            ResourceKey messages = new($"field/{room}/{room}.msd");
            ResourceKey program = new($"field/{room}/{room}.jsm");
            ModFile? original = files.GetValueOrDefault($"room/{room}.org");
            ModFile? script = files.GetValueOrDefault($"room/{room}.jsm");
            ModFile? text = files.GetValueOrDefault($"room/{room}.msd");
            ModFile? windows = files.GetValueOrDefault($"field/{room}.win");
            ModFile? lines = files.GetValueOrDefault($"field/{room}.msd");
            bool whole = original is not null && script?.PackageId == original.PackageId && text?.PackageId == original.PackageId;
            byte[]? msd = whole || lines is not null ? Read(source, resources, messages) : null;
            byte[]? jsm = whole || windows is not null ? Read(source, resources, program) : null;
            if (whole && msd is not null && jsm is not null && Matches(original!.ReadBytes(), jsm, msd))
            {
                byte[] translatedScript = script!.ReadBytes();
                byte[] translatedText = text!.ReadBytes();
                if (translatedScript.Length >= 8 && translatedText.Length >= 4)
                {
                    Publish(script, resources, program, translatedScript);
                    Publish(text, resources, messages, translatedText, TextLanguage(catalog, text));
                    continue;
                }
                diagnostics.Add(new("Junction.IncompleteRoom", $"Room {room} has no complete translated script/message pair. Using individual text and window changes.", original.PackageId, original.RelativePath));
            }
            if (lines is not null && msd is not null)
            {
                byte[]? translated = TranslateTable(msd, lines, words, false, source.Descriptor.Language != "en" && !resources.ContainsKey(messages), RequiresWesternEscapes(catalog, lines, source));
                if (translated is not null)
                {
                    Publish(lines, resources, messages, translated, TextLanguage(catalog, lines));
                }
            }
            if (windows is not null && jsm is not null && TranslateWindows(jsm, windows.ReadBytes()))
            {
                Publish(windows, resources, program, jsm);
            }
        }

        if (!files.ContainsKey("worldmap.msd") && !files.ContainsKey("world_places.msd"))
        {
            return;
        }
        ResourceKey key = NativeResourceNames.WorldSettings(source.Descriptor.Language == "ja" ? "jp" : source.Descriptor.Language);
        bool localized = source.Descriptor.Language != "en" && !resources.ContainsKey(key);
        if (Read(source, resources, key) is not { Length: >= 192 } world)
        {
            return;
        }
        foreach ((string name, int section) in new[] { ("worldmap.msd", 13), ("world_places.msd", 31) })
        {
            if (!files.TryGetValue(name, out ModFile? file))
            {
                continue;
            }
            int start = ReadInt32LittleEndian(world.AsSpan(section * 4));
            int end = ReadInt32LittleEndian(world.AsSpan((section + 1) * 4));
            if (start < 192 || start >= end || end > world.Length)
            {
                continue;
            }
            byte[]? replacement = TranslateTable(world.AsSpan(start, end - start), file, words, true, localized, RequiresWesternEscapes(catalog, file, source));
            if (replacement is null)
            {
                continue;
            }
            int delta = replacement.Length - (end - start);
            world = [.. world.AsSpan(0, start), .. replacement, .. world.AsSpan(end)];
            for (int i = section + 1; i < 48; i++)
            {
                Span<byte> offset = world.AsSpan(i * 4);
                WriteInt32LittleEndian(offset, checked(ReadInt32LittleEndian(offset) + delta));
            }
            Publish(file, resources, key, world, TextLanguage(catalog, file));
        }
    }

    private static bool Matches(byte[] checksums, byte[] program, byte[] messages)
    {
        return checksums.Length == 16 && ReadUInt64LittleEndian(checksums) == Checksum(program) && ReadUInt64LittleEndian(checksums.AsSpan(8)) == Checksum(messages);
    }

    private static ulong Checksum(byte[] bytes)
    {
        ulong value = 14695981039346656037;
        foreach (byte item in bytes)
        {
            value = unchecked((value ^ item) * 1099511628211);
        }
        return value;
    }

    private static byte[]? TranslateTable(ReadOnlySpan<byte> table, ModFile file, (byte[] Original, byte[] Translation)[] words, bool world, bool localized, bool japanese)
    {
        // Room offsets may be shared or unordered. World tables have an extra zero sentinel.
        int count = table.Length / 4;
        for (int i = 0; i < count; i++)
        {
            int offset = ReadInt32LittleEndian(table[(i * 4)..]);
            if (world && offset == 0)
            {
                count = i;
                break;
            }
            count = Math.Min(count, offset / 4);
        }
        if (count <= 0)
        {
            return null;
        }
        var pairs = ReadPairs(file);
        using MemoryStream output = new();
        output.SetLength((count + (world ? 1 : 0)) * 4);
        output.Position = output.Length;
        bool changed = false;
        for (int i = 0; i < count; i++)
        {
            int offset = ReadInt32LittleEndian(table[(i * 4)..]);
            if (offset < count * 4 || offset > table.Length)
            {
                return null;
            }
            ReadOnlySpan<byte> rest = table[offset..];
            int end = rest.IndexOf((byte)0);
            byte[] original = (end < 0 ? rest : rest[..end]).ToArray();
            // The paired originals are English. Only stock localized tables with identical slot counts can use ordinals alone.
            byte[] value = localized && count == pairs.Length && pairs[i].Translation.Length > 0 ? pairs[i].Translation : Translate(original, pairs, i, words, japanese);
            changed |= !original.AsSpan().SequenceEqual(value);
            WriteInt32LittleEndian(output.GetBuffer().AsSpan(i * 4), checked((int)output.Position));
            output.Write(value);
            output.WriteByte(0);
            if (world)
            {
                while (output.Position % 4 != 0)
                {
                    output.WriteByte(0);
                }
            }
        }
        return changed ? output.ToArray() : null;
    }

    private static bool TranslateWindows(byte[] script, byte[] changes)
    {
        const int recordSize = 36;
        if (changes.Length % recordSize != 0 || script.Length < 8)
        {
            throw new InvalidDataException("Invalid Junction room window data.");
        }
        bool[] used = new bool[changes.Length / recordSize];
        bool changed = false;
        int pushes = 0;
        for (int pc = ReadUInt16LittleEndian(script.AsSpan(6)); pc <= script.Length - 4; pc += 4)
        {
            uint instruction = ReadUInt32LittleEndian(script.AsSpan(pc));
            uint opcode = instruction > 0xFFFFFF ? instruction >> 24 : instruction;
            if (opcode == 7)
            {
                pushes++;
                continue;
            }
            if (opcode is 0x46 or 0x47 or 0x4A or 0x64 or 0x65 or 0x6F or 0x116)
            {
                int match = -1;
                for (int i = 0; i < used.Length; i++)
                {
                    var record = changes.AsSpan(i * recordSize);
                    int count = ReadUInt16LittleEndian(record[2..]);
                    if (ReadUInt16LittleEndian(record) != opcode || count > 8 || count > pushes)
                    {
                        continue;
                    }
                    int k = 0;
                    while (k < count && ReadInt16LittleEndian(record[(4 + 2 * k)..]) == ReadInt16LittleEndian(script.AsSpan(pc - 4 * (k + 1))))
                    {
                        k++;
                    }
                    if (k == count)
                    {
                        match = i;
                        if (!used[i])
                        {
                            break;
                        }
                    }
                }
                if (match >= 0)
                {
                    used[match] = true;
                    var record = changes.AsSpan(match * recordSize);
                    int count = ReadUInt16LittleEndian(record[2..]);
                    for (int k = 0; k < count; k++)
                    {
                        int value = ReadInt16LittleEndian(record[(20 + 2 * k)..]);
                        Span<byte> target = script.AsSpan(pc - 4 * (k + 1));
                        int replacement = 0x07000000 | (value & 0xFFFFFF);
                        changed |= ReadInt32LittleEndian(target) != replacement;
                        WriteInt32LittleEndian(target, replacement);
                    }
                }
            }
            pushes = 0;
        }
        return changed;
    }
}
