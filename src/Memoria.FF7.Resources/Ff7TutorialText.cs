using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Text commands from PC tutorial scripts in the selected field archive.</summary>
public static class Ff7TutorialText
{
    public static IReadOnlyDictionary<string, string> Export(string path, bool japanese = false, Func<byte, string>? glyph = null)
    {
        using LgpArchive archive = LgpArchive.Open(path);
        return ReadArchive(archive, japanese, glyph, null);
    }

    public static IReadOnlyDictionary<string, string> Load(Ff7Installation installation)
    {
        using LgpArchive archive = installation.OpenArchive(Ff7ResourceRole.FieldArchive);
        return ReadArchive(archive, installation.Language == "ja", null, installation.Localizer);
    }

    public static string Key(string member, int ordinal) => $"ff7.tutorial.{member.ToLowerInvariant()}.{ordinal}";

    private static IReadOnlyDictionary<string, string> ReadArchive(LgpArchive archive, bool japanese, Func<byte, string>? glyph, IFf7TextLocalizer? localizer)
    {
        Dictionary<string, string> rows = new(StringComparer.Ordinal);
        foreach (LgpEntry entry in archive.Entries)
        {
            string name = entry.Name;
            if (name.EndsWith(".tut", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tut.NX", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tut.XOne", StringComparison.OrdinalIgnoreCase))
            {
                AddMember(rows, name, archive.ReadEntry(entry), japanese, glyph, localizer);
            }
        }
        return rows.AsReadOnly();
    }

    internal static void AddMember(Dictionary<string, string> rows, string member, ReadOnlySpan<byte> data, bool japanese = false, Func<byte, string>? glyph = null, IFf7TextLocalizer? localizer = null)
    {
        // The first script offset also gives the byte length of the offset table.
        if (!BinaryPrimitives.TryReadUInt16LittleEndian(data, out ushort start) || start < 2 || start % 2 != 0 || start >= data.Length)
        {
            throw new InvalidDataException($"Invalid tutorial directory in {member}.");
        }
        int ordinal = 0;
        int position = start;
        // A single-script directory can still reserve unused slots before the first command.
        while (position + 1 < data.Length && data[position] == 0xFF && data[position + 1] == 0xFF)
        {
            position += 2;
        }
        for (int slot = 2; slot <= start; slot += 2)
        {
            int end = slot == start ? data.Length : BinaryPrimitives.ReadUInt16LittleEndian(data[slot..]);
            if (slot != start && end == ushort.MaxValue)
            {
                continue;
            }
            if (end <= position || end > data.Length)
            {
                throw new InvalidDataException($"Invalid tutorial offset in {member} at {slot}.");
            }
            while (position < end)
            {
                byte command = data[position++];
                switch (command)
                {
                    case 0x00:
                        position += 2;
                        break;
                    case 0x12:
                        position += 4;
                        break;
                    case >= 0x01 and <= 0x0F:
                    case 0x11:
                    case 0x19:
                        break;
                    case 0x10:
                        ReadOnlySpan<byte> remaining = data[position..end];
                        int length = FieldText.FindTerminatedLength(remaining, japanese);
                        string key = Key(member, ordinal++);
                        IReadOnlyList<FieldTextToken> tokens = Ff7DialogueText.Resolve(remaining[..length], japanese, localizer?.Find(key));
                        rows.Add(key, Ff7DialogueText.Export(tokens, glyph));
                        position += length + 1;
                        break;
                    default:
                        throw new InvalidDataException($"Unsupported tutorial command {command:X2} in {member} at {position - 1}.");
                }
            }
            if (position != end)
            {
                throw new InvalidDataException($"Truncated tutorial command in {member} at {end}.");
            }
        }
    }
}
