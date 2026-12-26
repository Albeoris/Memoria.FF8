using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace Memoria.FF9.Formats;

public sealed record FieldMapEntry(string Name, IReadOnlyList<int> Parameters);

/// <summary>Embedded map catalogs and animation folder lists, independent of the event ID dictionaries.</summary>
public static class GameManifest
{
    public static string[] Lines(ReadOnlySpan<byte> data)
    {
        return Encoding.UTF8.GetString(data).TrimStart('\ufeff').Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static IReadOnlyDictionary<string, string[]> AnimationFolders(ReadOnlySpan<byte> data)
    {
        Dictionary<string, string[]> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in Lines(data))
        {
            int split = line.IndexOf(':');
            if (split <= 0)
            {
                throw new InvalidDataException("Invalid animation manifest entry.");
            }
            string folder = line[..split];
            string[] clips = line[(split + 1)..].Split(',', StringSplitOptions.TrimEntries);
            if (clips.Contains("") || !result.TryAdd(folder, clips))
            {
                throw new InvalidDataException($"Invalid animation folder '{folder}'.");
            }
        }
        return result;
    }

    public static IReadOnlyDictionary<int, FieldMapEntry> Fields(ReadOnlySpan<byte> data)
    {
        Dictionary<int, FieldMapEntry> result = [];
        foreach (string line in Lines(data))
        {
            string[] values = line.Split(',', StringSplitOptions.TrimEntries);
            if (values.Length != 12 || values[1].Length == 0)
            {
                throw new InvalidDataException("Invalid field map list entry.");
            }
            int[] parameters = Array.ConvertAll(values[2..], Number);
            if (!result.TryAdd(Number(values[0]), new FieldMapEntry(values[1], parameters)))
            {
                throw new InvalidDataException("Duplicate field map index.");
            }
        }
        return result;
    }

    public static IReadOnlyDictionary<int, string> Battles(ReadOnlySpan<byte> data)
    {
        Dictionary<int, string> result = [];
        foreach (string line in Lines(data))
        {
            string[] values = line.Split(',', StringSplitOptions.TrimEntries);
            if (values.Length != 2 || values[1].Length == 0 || !result.TryAdd(Number(values[0]), values[1]))
            {
                throw new InvalidDataException("Invalid battle map list entry.");
            }
        }
        return result;
    }

    public static int[] BattleMessages(ReadOnlySpan<byte> data)
    {
        string[] lines = Lines(data);
        return Array.ConvertAll(lines, name => name.EndsWith(".mes", StringComparison.OrdinalIgnoreCase) ? Number(name[..^4]) : throw new InvalidDataException("Invalid battle message file name."));
    }

    private static int Number(string value)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : throw new InvalidDataException("Invalid manifest number.");
    }

    /// <summary>The Symbol row selects a column. Some labels are supplied only in the first locale.</summary>
    public static IReadOnlyDictionary<string, string> LocalizedStrings(byte[] csv, string language)
    {
        using TextFieldParser parser = new(new MemoryStream(csv, writable: false), Encoding.UTF8);
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        parser.TrimWhiteSpace = false;
        try
        {
            string[]? header = parser.ReadFields();
            string[]? symbols = parser.ReadFields();
            if (header == null || symbols == null || header.Length != symbols.Length || header[0] != "KEY" || symbols[0] != "Symbol")
            {
                throw new InvalidDataException("Missing localization table header.");
            }
            int column = Array.IndexOf(symbols, language);
            if (column < 1)
            {
                throw new InvalidDataException($"Missing localization column '{language}'.");
            }
            Dictionary<string, string> result = new(StringComparer.Ordinal) { ["Symbol"] = symbols[column] };
            while (parser.ReadFields() is { } row)
            {
                if (row.Length <= 1 || row[0].Length == 0)
                {
                    continue;
                }
                if (row.Length > header.Length)
                {
                    throw new InvalidDataException($"Too many columns in localization row '{row[0]}'.");
                }
                if (row.Length > column)
                {
                    result[row[0]] = row[column];
                }
            }
            return result;
        }
        catch (MalformedLineException e)
        {
            throw new InvalidDataException($"Invalid localization row at line {e.LineNumber}.", e);
        }
    }
}
