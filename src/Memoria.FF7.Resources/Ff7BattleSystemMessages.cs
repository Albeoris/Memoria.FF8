using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed class Ff7BattleSystemMessages
{
    public const int PlayerStealSucceeded = 0x2F;
    public const int PlayerStealFailed = 0x30;
    public const int PlayerNothingToSteal = 0x31;
    public const int EscapeSpellBlocked = 0x36;
    public const int LuckySevens = 0x51;
    public const int ItemReceived = 0x52;
    public const int ItemStolen = 0x53;
    public const int GilReceived = 0x54;
    public const int GilStolen = 0x55;
    public const int MorphSucceeded = 0x56;
    private const int MimeWrongLimit = 0x57;
    private const int MimeNothing = 0x58;
    public const int ManipulateFailed = 0x59;
    public const int ManipulateSucceeded = 0x5A;
    public const int InsufficientMp = 0x5B;
    public const int EnemyInsufficientMp = 0x5C;
    public const int EnemySkillLearned = 0x73;

    private sealed record Template(string Prefix, string? Suffix = null, string? AfterSecondArgument = null);

    private readonly Dictionary<int, Template> templates;
    private readonly Dictionary<int, string> itemNames;

    private Ff7BattleSystemMessages(Dictionary<int, Template> templates, IReadOnlyDictionary<int, string> itemNames)
    {
        this.templates = templates;
        this.itemNames = itemNames.ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    public static Ff7BattleSystemMessages Load(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        return installation.KernelText.BattleSystemMessages;
    }

    /// <summary>Reads the original 128-entry battle system text category and its single-argument economy templates.</summary>
    public static Ff7BattleSystemMessages Read(ReadOnlySpan<byte> systemMessageSection, IReadOnlyDictionary<int, string> itemNames, bool japanese = false, IFf7TextLocalizer? localizer = null)
    {
        ArgumentNullException.ThrowIfNull(itemNames);
        if (systemMessageSection.Length < 256 || BinaryPrimitives.ReadUInt16LittleEndian(systemMessageSection) != 256)
        {
            throw new InvalidDataException("The battle system text category requires its original 128-entry directory.");
        }
        IReadOnlyList<ReadOnlyMemory<byte>> strings = KernelTextArchive.ReadExpandedStrings(systemMessageSection, 128, japanese: japanese);
        Dictionary<int, Template> templates = new()
        {
            [PlayerStealSucceeded] = Read(PlayerStealSucceeded, 0xEB),
            [PlayerStealFailed] = Read(PlayerStealFailed, null),
            [PlayerNothingToSteal] = Read(PlayerNothingToSteal, null),
            [EscapeSpellBlocked] = Read(EscapeSpellBlocked, null),
            [LuckySevens] = Read(LuckySevens, null),
            [MorphSucceeded] = Read(MorphSucceeded, 0xEB),
            [MimeWrongLimit] = Read(MimeWrongLimit, 0xED, secondToken: 0xEE),
            [MimeNothing] = Read(MimeNothing, 0xED),
            [ManipulateFailed] = Read(ManipulateFailed, null),
            [ManipulateSucceeded] = Read(ManipulateSucceeded, 0xED, enemyOccurrence: true),
            [InsufficientMp] = Read(InsufficientMp, null),
            [EnemyInsufficientMp] = Read(EnemyInsufficientMp, 0xED, enemyOccurrence: true, allowPlain: true),
            [EnemySkillLearned] = Read(EnemySkillLearned, 0xEE)
        };
        for (int index = ItemReceived; index <= GilStolen; index++)
        {
            templates.Add(index, Read(index, index < GilReceived ? (byte)0xEB : (byte)0xEC));
        }
        return new(templates, itemNames);

        Template Read(int index, byte? token, bool enemyOccurrence = false, byte? secondToken = null, bool allowPlain = false)
        {
            Template original = ReadTemplate(strings[index].Span, token, japanese, enemyOccurrence, secondToken, allowPlain);
            string key = Ff7TextKeys.Kernel(16, index);
            if (localizer?.Find(key) is not { } translated)
            {
                return original;
            }
            string text = Ff7BattleText.Plain(translated);
            string prefix = original.Suffix is not null && token is byte first ? TakeArgument(Ff7BattleText.Parameter(first) + (enemyOccurrence ? Ff7BattleText.Parameter(0xEF) : "")) : "";
            string? middle = secondToken is byte second ? TakeArgument(Ff7BattleText.Parameter(second)) : null;
            if (text.Contains('{') || text.Contains('}'))
            {
                throw new InvalidDataException($"The translated FFVII message '{key}' has an unexpected argument.");
            }
            if (original.Suffix is null)
            {
                return new(text);
            }
            return middle is null ? new(prefix, text) : new(prefix, middle, text);

            string TakeArgument(string argument)
            {
                int position = text.IndexOf(argument, StringComparison.Ordinal);
                if (position < 0 || text.AsSpan(0, position).ContainsAny('{', '}'))
                {
                    throw new InvalidDataException($"The translated FFVII message '{key}' requires {argument}.");
                }
                string before = text[..position];
                text = text[(position + argument.Length)..];
                return before;
            }
        }
    }

    public string? ItemName(ushort id) => itemNames.GetValueOrDefault(id);

    public string FormatItemMessage(int index, ushort itemId)
    {
        if (index is not (PlayerStealSucceeded or ItemReceived or ItemStolen or MorphSucceeded))
        {
            throw new NotSupportedException($"Battle system message {index} is not a supported item template.");
        }
        if (!itemNames.TryGetValue(itemId, out string? name))
        {
            throw new NotSupportedException($"Battle system item identity {itemId} has no supported kernel name.");
        }
        return Format(index, name);
    }

    public string ReadPlainMessage(int index)
    {
        if (index is not (PlayerStealFailed or PlayerNothingToSteal or EscapeSpellBlocked or LuckySevens or ManipulateFailed or InsufficientMp))
        {
            throw new NotSupportedException($"Battle system message {index} is not a supported plain message.");
        }
        return Format(index, "");
    }

    public string FormatMimeFailure(string user, string? source)
    {
        if (source is null)
        {
            return Format(MimeNothing, user);
        }
        Template template = templates[MimeWrongLimit];
        return string.Concat(template.Prefix, user, template.Suffix, source, template.AfterSecondArgument);
    }

    public string FormatManipulateMessage(string enemyName) => Format(ManipulateSucceeded, enemyName);

    public string FormatEnemyInsufficientMp(string enemyName) => Format(EnemyInsufficientMp, enemyName);

    public string FormatEnemySkillLearned(string skillName) => Format(EnemySkillLearned, skillName);

    public string FormatNumberMessage(int index, ushort number)
    {
        if (index is not (GilReceived or GilStolen))
        {
            throw new NotSupportedException($"Battle system message {index} is not a supported number template.");
        }
        return Format(index, number.ToString(CultureInfo.InvariantCulture));
    }

    private string Format(int index, string argument)
    {
        Template template = templates[index];
        return template.Suffix is null ? template.Prefix : string.Concat(template.Prefix, argument, template.Suffix);
    }

    private static Template ReadTemplate(ReadOnlySpan<byte> source, byte? expectedToken, bool japanese, bool enemyOccurrence, byte? secondToken, bool allowPlain)
    {
        StringBuilder text = new();
        string? prefix = null;
        string? middle = null;
        for (int position = 0; position < source.Length; position++)
        {
            byte code = source[position];
            if (code == 0xFF)
            {
                if (expectedToken is null || allowPlain && prefix is null)
                {
                    return new(text.ToString());
                }
                if (prefix is null || secondToken.HasValue && middle is null)
                {
                    throw new InvalidDataException("A battle economy template must consume exactly one argument.");
                }
                return middle is null ? new(prefix, text.ToString()) : new(prefix, middle, text.ToString());
            }
            if (KernelTextArchive.TryReadGlyph(source, ref position, japanese, out string glyph))
            {
                text.Append(glyph);
            }
            else if (code == 0xF8)
            {
                if (++position >= source.Length)
                {
                    throw new InvalidDataException("A battle system color token is truncated.");
                }
            }
            else if (code == expectedToken)
            {
                if (position + 2 >= source.Length || source[position + 1] != 0xFF || source[position + 2] != 0xFF || prefix is not null)
                {
                    throw new InvalidDataException("A battle economy template requires one unbound native WORD argument.");
                }
                prefix = text.ToString();
                text.Clear();
                position += 2;
                if (enemyOccurrence)
                {
                    if (position + 3 >= source.Length || source[position + 1] != 0xEF || source[position + 2] != 0xFF || source[position + 3] != 0xFF)
                    {
                        throw new InvalidDataException("A battle enemy template requires its native occurrence suffix after the name.");
                    }
                    position += 3;
                }
            }
            else if (code == secondToken && prefix is not null && middle is null)
            {
                if (position + 2 >= source.Length || source[position + 1] != 0xFF || source[position + 2] != 0xFF)
                {
                    throw new InvalidDataException("A battle template requires an unbound second actor argument.");
                }
                middle = text.ToString();
                text.Clear();
                position += 2;
            }
            else
            {
                throw new NotSupportedException($"Battle system text control {code:X2} has no supported economy substitution owner.");
            }
        }
        throw new InvalidDataException("A battle system template has no native terminator.");
    }
}
