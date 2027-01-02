using System.Globalization;
using System.Text;

namespace Memoria.FF9.Formats;

/// <summary>Message numbers advance at each STRT marker. TXID selects a new base in sparse banks.</summary>
public static class FieldMessages
{
    public const int NewIconId = 400;

    public static bool TryCharacter(ReadOnlySpan<char> tag, out int index, out bool partySlot)
    {
        partySlot = tag is "PTY1" or "PTY2" or "PTY3" or "PTY4";
        index = partySlot ? tag[3] - '1' : tag switch
        {
            "ZDNE" => 0,
            "VIVI" => 1,
            "DGGR" => 2,
            "STNR" => 3,
            "FRYA" => 4,
            "QUIN" => 5,
            "EIKO" => 6,
            "AMRT" => 7,
            _ => -1
        };
        return index >= 0;
    }

    public static string[][] ReadTables(IReadOnlyDictionary<int, string> messages)
    {
        List<string[]> tables = [];
        foreach (var entry in messages.OrderBy(pair => pair.Key))
        {
            string text = entry.Value;
            int begin = text.IndexOf("[TBLE=", StringComparison.Ordinal);
            if (begin < 0)
            {
                continue;
            }
            int first = text.IndexOf(']', begin) + 1;
            if (first == 0)
            {
                throw new InvalidDataException($"Malformed table marker at message {entry.Key}.");
            }
            int end = text.IndexOf('[', first);
            tables.Add(text[first..(end < 0 ? text.Length : end)].ReplaceLineEndings("\n").Split('\n'));
        }
        return tables.ToArray();
    }

    public static string[] ReadList(ReadOnlySpan<byte> bytes)
    {
        string text = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
        string[] entries = text.Split("[ENDN]", StringSplitOptions.None);
        if (entries.Length > 0 && entries[^1].Length == 0)
        {
            Array.Resize(ref entries, entries.Length - 1);
        }
        return entries;
    }

    public static string PlainText(string text)
    {
        StringBuilder builder = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[' && text.IndexOf(']', i + 1) is int end && end >= 0)
            {
                i = end;
                continue;
            }
            builder.Append(text[i]);
        }
        return builder.ToString();
    }

    public static IReadOnlyDictionary<int, string> Parse(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<char> source = Encoding.UTF8.GetString(bytes);
        Dictionary<int, string> result = [];
        int index = 0;
        int start = -1;
        for (int position = 0; position < source.Length; position++)
        {
            if (source[position] != '[')
            {
                continue;
            }

            ReadOnlySpan<char> tag = source[position..];
            bool begins = tag.StartsWith("[STRT=", StringComparison.Ordinal);
            bool reset = tag.StartsWith("[TXID=", StringComparison.Ordinal);
            if (!begins && !reset && !tag.StartsWith("[ENDN]", StringComparison.Ordinal))
            {
                continue;
            }
            if (start >= 0)
            {
                result[index++] = source[start..position].ToString();
                start = -1;
            }

            if (begins)
            {
                start = position;
            }
            else if (reset)
            {
                int end = tag.IndexOf(']');
                if (end < 7 || !int.TryParse(tag[6..end], NumberStyles.None, CultureInfo.InvariantCulture, out index) || index > ushort.MaxValue)
                {
                    throw new InvalidDataException("Invalid field message index.");
                }
            }
        }

        if (start >= 0)
        {
            result[index] = source[start..].ToString();
        }
        return result;
    }
}
