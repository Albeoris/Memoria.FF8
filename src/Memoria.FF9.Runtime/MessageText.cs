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
        foreach (MessagePart part in MessageParts(resources, field, source, values, button))
        {
            switch (part.Kind)
            {
                case MessagePartKind.Button:
                    output.Append('[').Append(part.Text).Append(']');
                    break;
                case MessagePartKind.Choice:
                    output.AppendLine();
                    break;
                default:
                    output.Append(part.Text);
                    break;
            }
        }
        return output.ToString().Trim();
    }

    public IReadOnlyList<MessagePart> MessageParts(Ff9Resources resources, FieldResources field, string source, IReadOnlyDictionary<int, int> values, Func<string, string>? button = null)
    {
        List<MessagePart> parts = [];
        int position = 0;
        while (position < source.Length)
        {
            int start = source.IndexOf('[', position);
            int end = start < 0 ? -1 : source.IndexOf(']', start + 1);
            if (end < 0)
            {
                AddText(source[position..]);
                break;
            }
            if (start > position)
            {
                AddText(source[position..start]);
            }
            position = end + 1;
            ReadOnlySpan<char> tag = source.AsSpan(start + 1, end - start - 1);
            if (tag.Length == 6 && int.TryParse(tag, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int color))
            {
                parts.Add(new MessagePart(MessagePartKind.Color, "", color));
                continue;
            }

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
                AddText(CharacterName(resources, Party.Members[character]));
                continue;
            }
            if (tag is "PAGE" or "CHOO")
            {
                parts.Add(tag is "CHOO" ? new MessagePart(MessagePartKind.Choice, "") : new MessagePart(MessagePartKind.Text, "\n"));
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
                    parts.Add(new MessagePart(MessagePartKind.Button, button?.Invoke(name) ?? name));
                    break;
                case "ITEM":
                    AddText(ItemName(resources, Value(args)));
                    break;
                case "NUMB":
                    AddText(Value(args).ToString(CultureInfo.InvariantCulture));
                    break;
                case "TEXT":
                    int comma = args.IndexOf(',');
                    if (comma > 0 && int.TryParse(args[..comma], CultureInfo.InvariantCulture, out int table) && (uint)table < field.TextTables.Length)
                    {
                        string[] options = field.TextTables[table];
                        int choice = Value(args[(comma + 1)..]);
                        if ((uint)choice < options.Length)
                        {
                            AddText(options[choice]);
                        }
                    }
                    break;
                case "ICON":
                    int id = int.Parse(args, CultureInfo.InvariantCulture);
                    parts.Add(new MessagePart(MessagePartKind.Icon, IconText(resources, id), id));
                    break;
                case "CENT":
                    int separator = args.IndexOf(',');
                    parts.Add(new MessagePart(MessagePartKind.Center, "", int.Parse(separator < 0 ? args : args[..separator], CultureInfo.InvariantCulture)));
                    break;
                case "XTAB":
                    parts.Add(new MessagePart(MessagePartKind.Tab, "", int.Parse(args, CultureInfo.InvariantCulture)));
                    break;
                case "FEED":
                    parts.Add(new MessagePart(MessagePartKind.Feed, "", int.Parse(args, CultureInfo.InvariantCulture)));
                    break;
                case "YADD":
                case "YSUB":
                    parts.Add(new MessagePart(MessagePartKind.Vertical, "", (tag[1] == 'A' ? 1 : -1) * int.Parse(args, CultureInfo.InvariantCulture)));
                    break;
            }
        }
        return parts;

        void AddText(string text)
        {
            if (text.Length != 0)
            {
                parts.Add(new MessagePart(MessagePartKind.Text, text));
            }
        }

        int Value(ReadOnlySpan<char> argument)
        {
            return int.TryParse(argument, CultureInfo.InvariantCulture, out int index) ? values.GetValueOrDefault(index) : 0;
        }
    }

    private static string IconText(Ff9Resources resources, int id)
    {
        return id switch
        {
            34 => "0",
            35 => "1",
            39 => "5",
            45 or 174 => "/",
            159 => resources.InterfaceText["Miss"],
            160 => resources.InterfaceText["Death"],
            161 => resources.InterfaceText["Guard"],
            163 => resources.InterfaceText["MPCaption"],
            173 => "9",
            179 => resources.InterfaceText["Critical"],
            _ => ""
        };
    }
}
