using System.Buffers.Binary;
using System.Text;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public static partial class Ff7GameTextExport
{
    private enum TextFormat
    {
        Game,
        Ascii,
        Racer,
        Alphabet,
        Color
    }

    private readonly record struct TextTable(string Name, uint Address, int Width, int Count, TextFormat Format = TextFormat.Game);

    // Addresses refer to the tables in the verified PC image, independent of PE section file offsets.
    private static readonly TextTable[] Tables =
    [
        new("quit", 0x919970, 30, 3),
        new("confirm", 0x9199D0, 4, 2),
        new("config", 0x919EA8, 48, 51),
        new("color", 0x91A838, 6, 3, TextFormat.Color),
        new("volume", 0x91A888, 25, 2),
        new("menu", 0x91A8C0, 20, 23),
        new("control", 0x91ACB0, 50, 19),
        new("pause", 0x91E7E0, 8, 1),
        new("battleStatus", 0x91E828, 10, 32),
        new("coin.prompt", 0x91E9A0, 28, 1),
        new("coin.gil", 0x91E9BC, 4, 1),
        new("coin.after", 0x91E9C0, 8, 1),
        new("coin.balance", 0x91E9C8, 16, 1),
        new("arena.next", 0x91EB88, 16, 1),
        new("arena.choice", 0x91EB98, 24, 1),
        new("arena.points", 0x91EBB0, 22, 4),
        new("arena.handicap", 0x91EC08, 32, 25),
        new("arena.party", 0x91EF28, 34, 3),
        new("party.save", 0x91F0E0, 8, 1),
        new("party", 0x91F140, 38, 6),
        new("party.stat", 0x91F228, 22, 27),
        new("limit", 0x91F4D8, 36, 14),
        new("element", 0x920540, 10, 9),
        new("status", 0x9205A0, 20, 27),
        new("stat", 0x9207C0, 15, 27),
        new("equip", 0x9209A8, 12, 23),
        new("remove", 0x920B18, 36, 4),
        new("materia", 0x920BA8, 20, 42),
        new("magic", 0x920FE8, 20, 14),
        new("item", 0x921168, 12, 11),
        new("manual", 0x9211F0, 34, 25),
        new("character", 0x921CB8, 12, 10),
        new("naming", 0x921D48, 8, 5),
        new("alphabet", 0x921D70, 70, 1, TextFormat.Alphabet),
        new("shop.materia", 0x9229D8, 20, 40),
        new("shop.comparison", 0x922CF8, 2, 2),
        new("shop", 0x922D00, 20, 10),
        new("shop.stat", 0x922DC8, 22, 23),
        new("shop.title", 0x922FC8, 20, 9),
        new("shop.message", 0x923080, 46, 5),
        new("save", 0x925760, 36, 36),
        new("save.error", 0x925C98, 48, 24),
        new("save.slot", 0x926118, 12, 10),
        new("save.level", 0x9261F0, 8, 1),
        new("snowboard.time", 0x9568C0, 16, 2, TextFormat.Ascii),
        new("snowboard.course", 0x956A10, 16, 3, TextFormat.Ascii),
        new("snowboard.best", 0x956DA0, 8, 1, TextFormat.Ascii),
        new("snowboard.continue", 0x956DB0, 12, 1, TextFormat.Ascii),
        new("snowboard.menu", 0x956DBC, 8, 3, TextFormat.Ascii),
        new("snowboard.resume", 0x956DD4, 12, 1, TextFormat.Ascii),
        new("snowboard.option", 0x956DE0, 8, 4, TextFormat.Ascii),
        new("snowboard.off", 0x956E00, 4, 1, TextFormat.Ascii),
        new("snowboard.surface", 0x956E04, 8, 5, TextFormat.Ascii),
        new("snowboard.retry", 0x956E2C, 12, 1, TextFormat.Ascii),
        new("snowboard.exit", 0x956E38, 8, 1, TextFormat.Ascii),
        new("snowboard.technique", 0x956E48, 12, 1, TextFormat.Ascii),
        new("snowboard.score", 0x956E54, 8, 4, TextFormat.Ascii),
        new("snowboard.points", 0x956E74, 12, 3, TextFormat.Ascii),
        new("snowboard.total", 0x956E98, 8, 2, TextFormat.Ascii),
        new("snowboard.rank", 0x956EAC, 8, 5, TextFormat.Ascii),
        new("chocobo.rival", 0x97C8A8, 8, 1),
        new("chocobo.prize", 0x97C9D0, 16, 24),
        new("chocobo.racer", 0x97CC58, 7, 46, TextFormat.Racer)
    ];

    public static string CharacterName(Ff7Installation installation, int identity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(identity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(identity, 9);
        return installation.ExecutableText[Ff7TextKeys.CharacterName(identity)];
    }

    public static string OriginalCharacterName(Ff7Installation installation, int identity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(identity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(identity, 9);
        return installation.OriginalExecutableText[Ff7TextKeys.CharacterName(identity)];
    }

    public static string OriginalTemplateName(Ff7Installation installation, int identity)
    {
        return installation.OriginalExecutableText[Ff7TextKeys.Executable("template", identity)];
    }

    public static IReadOnlyDictionary<uint, string> ExecutableKeys(Ff7Installation installation)
    {
        return Entries(installation).ToDictionary(entry => entry.Address, entry => entry.Key);
    }

    public static IReadOnlyDictionary<string, string> Executable(Ff7Installation installation)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (var entry in Entries(installation))
        {
            byte[] data = installation.PcExecutableImage.ReadVirtual(entry.Address, entry.Width);
            string value = entry.Format switch
            {
                TextFormat.Ascii => Encoding.ASCII.GetString(data.AsSpan(0, Array.IndexOf(data, (byte)0))),
                TextFormat.Racer => string.Concat(data.TakeWhile(code => code != 0).Select(FieldText.DecodeEnglishGlyph)),
                TextFormat.Alphabet => string.Concat(data.Select(FieldText.DecodeEnglishGlyph)),
                TextFormat.Color => string.Concat(data.TakeWhile(code => code != 0xFF).Select(code => (char)('A' + code - 0xB4))),
                _ => Ff7BattleText.Decode(data)
            };
            result.Add(entry.Key, value);
        }
        if (installation.Language == "ja")
        {
            ReadOnlySpan<string> japanese = ["クラウド", "バレット", "ティファ", "エアリス", "レッドXIII", "ユフィ", "ケット・シー", "ヴィンセント", "シド"];
            for (int identity = 0; identity < japanese.Length; identity++)
            {
                result[Ff7TextKeys.CharacterName(identity)] = japanese[identity];
            }
        }
        else if (installation.Language == "fr")
        {
            result[Ff7TextKeys.CharacterName(0)] = "Clad";
            result[Ff7TextKeys.CharacterName(4)] = "Rouge XIII";
        }
        return result;
    }

    private static IEnumerable<(uint Address, string Key, int Width, TextFormat Format)> Entries(Ff7Installation installation)
    {
        foreach (TextTable table in Tables)
        {
            for (int index = 0; index < table.Count; index++)
            {
                string key = table.Name == "character" ? Ff7TextKeys.CharacterName(index) : Ff7TextKeys.Executable(table.Name, index);
                yield return (table.Address + (uint)(table.Width * index), key, table.Width, table.Format);
            }
        }
        for (int identity = 0; identity < 11; identity++)
        {
            yield return (0x921EF8 + (uint)(identity * 132 + 16), Ff7TextKeys.Executable("template", identity), 12, TextFormat.Game);
        }
        byte[] pointers = installation.PcExecutableImage.ReadVirtual(0x91B068, 246 * 4);
        for (int index = 0; index < pointers.Length / 4; index++)
        {
            uint address = BinaryPrimitives.ReadUInt32LittleEndian(pointers.AsSpan(index * 4));
            yield return (address, Ff7TextKeys.Executable("input", index), 32, TextFormat.Ascii);
        }
    }
}
