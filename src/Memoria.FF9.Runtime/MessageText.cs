using System.Globalization;
using System.Text;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public string ItemName(Ff9Resources resources, int id)
    {
        IReadOnlyList<string> bank;
        int offset;
        if (id >= CardBase)
        {
            bank = resources.CardNames;
            offset = id - CardBase;
        }
        else if (id >= ImportantItemBase)
        {
            bank = resources.ImportantItemNames;
            offset = id - ImportantItemBase;
        }
        else
        {
            bank = resources.ItemNames;
            offset = id;
        }
        return (uint)offset < bank.Count ? FieldMessages.PlainText(bank[offset]) : "";
    }

    public string MessageText(Ff9Resources resources, FieldResources field, string source, IReadOnlyDictionary<int, int> values, Func<string, string>? button = null)
    {
        StringBuilder output = new(source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            int end = source[i] == '[' ? source.IndexOf(']', i + 1) : -1;
            if (end < 0)
            {
                output.Append(source[i]);
                continue;
            }

            ReadOnlySpan<char> tag = source.AsSpan(i + 1, end - i - 1);
            i = end;
            int character = tag switch
            {
                "ZDNE" => 0,
                "VIVI" => 1,
                "DGGR" => 2,
                "STNR" => 3,
                "FRYA" => 4,
                "QUIN" => 5,
                "EIKO" => 6,
                "AMRT" => 7,
                "PTY1" or "PTY2" or "PTY3" or "PTY4" => Math.Max(0, Party.Slots[tag[3] - '1']),
                _ => -1
            };
            if (character >= 0)
            {
                output.Append(CharacterName(resources, Party.Members[character]));
                continue;
            }
            if (tag is "PAGE" or "CHOO")
            {
                output.AppendLine();
                continue;
            }
            if (tag.Length < 6 || tag[4] != '=')
            {
                continue;
            }
            ReadOnlySpan<char> args = tag[5..];
            switch (tag[..4])
            {
                case "CBTN":
                case "DBTN":
                    string name = args.ToString();
                    output.Append('[').Append(button?.Invoke(name) ?? name).Append(']');
                    break;
                case "ITEM":
                    output.Append(ItemName(resources, Value(args)));
                    break;
                case "NUMB":
                    output.Append(Value(args));
                    break;
                case "TEXT":
                    int comma = args.IndexOf(',');
                    if (comma > 0 && int.TryParse(args[..comma], CultureInfo.InvariantCulture, out int table) && (uint)table < field.TextTables.Length)
                    {
                        string[] options = field.TextTables[table];
                        int choice = Value(args[(comma + 1)..]);
                        if ((uint)choice < options.Length)
                        {
                            output.Append(options[choice]);
                        }
                    }
                    break;
            }
        }
        return output.ToString().Trim();

        int Value(ReadOnlySpan<char> argument)
        {
            return int.TryParse(argument, CultureInfo.InvariantCulture, out int index) ? values.GetValueOrDefault(index) : 0;
        }
    }
}
