using System.Globalization;
using System.Numerics;
using Memoria.FF9.Resources;

namespace Memoria.FF8.Mods;

/// <summary>Translates declarative voice cues. A rule with unrecognized conditions cannot become unconditional.</summary>
internal static partial class Ff9BattleVoiceAdapter
{
    internal static IEnumerable<BattleVoiceRule> Read(string document, Func<string, Ff9VoiceVariant> variant)
    {
        List<string> block = [];
        foreach (string line in document.TrimStart('\uFEFF').Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('>') && block.Count > 0)
            {
                if (ReadBlock(block, variant) is { } previous)
                {
                    yield return previous;
                }
                block.Clear();
            }
            if (line.StartsWith('>') || block.Count > 0 && !line.StartsWith('#') && !line.StartsWith("//", StringComparison.Ordinal))
            {
                block.Add(line);
            }
        }
        if (block.Count > 0 && ReadBlock(block, variant) is { } last)
        {
            yield return last;
        }
    }

    private static BattleVoiceRule? ReadBlock(List<string> lines, Func<string, Ff9VoiceVariant> variant)
    {
        string[] header = lines[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        BattleVoiceMoment? moment = header[0] switch
        {
            ">BattleInOut" => BattleVoiceMoment.BattleStart,
            ">Act" => BattleVoiceMoment.CommandPerform,
            ">Hitted" => BattleVoiceMoment.Ability,
            ">StatusChange" => BattleVoiceMoment.Added,
            _ => null
        };
        if (!moment.HasValue || header.Length > 9 || header.Length == 1 && header[0] != ">BattleInOut")
        {
            return null;
        }
        List<BattleVoiceSpeaker> speakers = [];
        foreach (string name in header.Skip(1))
        {
            string[] parts = name.Split(':', 2);
            if (Symbols.TryGetValue("CharacterId_" + name, out long player) && player != byte.MaxValue)
            {
                speakers.Add(new((int)player, null, null));
            }
            else if (parts.Length == 2 && int.TryParse(parts[0], out int battle) && parts[1].Length > 0)
            {
                speakers.Add(new(null, battle, parts[1]));
            }
            else
            {
                return null;
            }
        }
        int priority = 0;
        uint status = 0;
        string[] paths = [];
        Value? condition = null;
        foreach (string line in lines.Skip(1))
        {
            if (line.StartsWith("When", StringComparison.Ordinal))
            {
                if (!Enum.TryParse(line.AsSpan(4), out BattleVoiceMoment trigger) || !Enum.IsDefined(trigger))
                {
                    return null;
                }
                moment = trigger;
            }
            else if (line.StartsWith("Status:", StringComparison.Ordinal))
            {
                if (!Symbols.TryGetValue("BattleStatus_" + line[7..].Trim(), out long bit))
                {
                    return null;
                }
                status = (uint)bit;
            }
            else if (line.StartsWith("Priority:", StringComparison.Ordinal))
            {
                if (!int.TryParse(line.AsSpan(9), out priority))
                {
                    return null;
                }
            }
            else if (line.StartsWith("VoicePath:", StringComparison.Ordinal))
            {
                string path = line[10..].Trim();
                int folder = path.LastIndexOf('/') + 1;
                paths = path[folder..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(name => path[..folder] + name).ToArray();
            }
            else if (line.Contains("[Condition", StringComparison.Ordinal))
            {
                if (condition != null || !line.StartsWith("[Condition]", StringComparison.Ordinal) || !line.EndsWith("[/Condition]", StringComparison.Ordinal) || line.Length <= 23)
                {
                    return null;
                }
                try
                {
                    condition = new ConditionReader(line[11..^12]).Read();
                }
                catch (FormatException)
                {
                    return null;
                }
            }
        }
        bool matches = header[0] switch
        {
            ">BattleInOut" => moment <= BattleVoiceMoment.Flee,
            ">Act" => moment is BattleVoiceMoment.CommandPerform or BattleVoiceMoment.HitEffect,
            ">Hitted" => moment is BattleVoiceMoment.Damaged or BattleVoiceMoment.Healed or BattleVoiceMoment.Ability or BattleVoiceMoment.Missed,
            _ => moment is BattleVoiceMoment.Added or BattleVoiceMoment.Removed && status != 0
        };
        if (!matches || paths.Length == 0)
        {
            return null;
        }
        return new(moment.Value, [.. speakers], priority, status, paths.Select(variant).ToArray(), facts => condition == null || condition(facts) is long value && value != 0);
    }

    private delegate long? Value(BattleVoiceFacts facts);

    // A closed expression grammar. No reflection, dynamic code, script invocation or content access.
    private sealed class ConditionReader(string text)
    {
        private int cursor;
        private int terms;

        internal Value Read()
        {
            Value expression = ReadValue(1);
            SkipSpace();
            return cursor == text.Length ? expression : throw new FormatException();
        }

        private Value ReadValue(int minimum)
        {
            if (++terms > 128)
            {
                throw new FormatException();
            }
            Value value = Primary();
            while (true)
            {
                SkipSpace();
                string? op = Operators.FirstOrDefault(token => text.AsSpan(cursor).StartsWith(token, StringComparison.Ordinal));
                int rank = op switch { "||" => 1, "&&" => 2, "=" or "==" or "!=" or ">=" or "<=" or ">" or "<" => 3, "|" => 4, "&" => 5, _ => 0 };
                if (op == null || rank < minimum)
                {
                    return value;
                }
                cursor += op.Length;
                Value left = value;
                Value right = ReadValue(rank + 1);
                value = facts => left(facts) is long a && right(facts) is long b ? Compare(op, a, b) : null;
            }
        }

        private static readonly string[] Operators = ["||", "&&", "==", "!=", ">=", "<=", ">", "<", "=", "&", "|"];

        private static long Compare(string op, long a, long b) => op switch
        {
            "||" => a != 0 || b != 0 ? 1 : 0,
            "&&" => a != 0 && b != 0 ? 1 : 0,
            "=" or "==" => a == b ? 1 : 0,
            "!=" => a != b ? 1 : 0,
            "<" => a < b ? 1 : 0,
            ">" => a > b ? 1 : 0,
            "<=" => a <= b ? 1 : 0,
            ">=" => a >= b ? 1 : 0,
            "&" => a & b,
            "|" => a | b,
            _ => throw new FormatException()
        };

        private Value Primary()
        {
            if (Take('!'))
            {
                Value operand = ReadValue(6);
                return facts => operand(facts) is long value ? value == 0 ? 1 : 0 : null;
            }
            if (Take('('))
            {
                Value inner = ReadValue(1);
                return Take(')') ? inner : throw new FormatException();
            }
            int start = cursor;
            while (cursor < text.Length && (char.IsAsciiLetterOrDigit(text[cursor]) || text[cursor] == '_'))
            {
                cursor++;
            }
            string name = text[start..cursor];
            if (long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out long constant) || Symbols.TryGetValue(name, out constant))
            {
                return _ => constant;
            }
            if (Take('('))
            {
                Value argument = ReadValue(1);
                Value? second = Take(',') ? ReadValue(1) : null;
                if (!Take(')'))
                {
                    throw new FormatException();
                }
                return name switch
                {
                    "IsCharacterInParty" when second == null => f => argument(f) is long id && id is >= 0 and < 32 ? (f.PartyMask & (1 << (int)id)) != 0 ? 1 : 0 : null,
                    "CheckAnyStatus" when second != null => f => (argument(f) & second(f)) is long bits ? bits == 0 ? 0 : 1 : null,
                    _ => throw new FormatException()
                };
            }
            return name switch
            {
                "BattleId" => f => f.BattleId,
                "ScenarioCounter" => f => f.Scenario,
                "CurrentPartyCount" => f => BitOperations.PopCount((uint)f.PartyMask),
                "CurrentEnemyCount" => f => f.Enemies,
                "VictoryFocusIndex" => f => f.VictoryFocus,
                "CharacterIndex" => f => f.Speaker?.Character,
                "CurrentStatus" => f => f.Speaker?.Status,
                "InTrance" => f => f.Speaker is { } speaker ? (speaker.Status & Symbols["BattleStatus_Trance"]) != 0 ? 1 : 0 : null,
                "Row" => f => f.Speaker?.Row,
                "AbilityId" => f => f.Ability,
                "AbilityRawId" => f => f.RawAbility,
                "CommandId" => f => f.Command,
                "ItemUseId" => f => f.Item,
                "ItemSteal" => f => f.Stolen,
                "TargetStealableItemCount" => f => f.Stealable,
                "IsAbilityMultiTarget" => f => f.Multiple.HasValue ? f.Multiple.Value ? 1 : 0 : null,
                "TargetIsPlayer" => f => f.Target is { } target ? target.Character == byte.MaxValue ? 0 : 1 : null,
                "TargetCharacterIndex" => f => f.Target?.Character,
                "TargetHP" => f => f.Target?.Hp,
                "TargetModelId" => f => f.Target?.Model,
                "CasterCharacterIndex" => f => f.Caster?.Character,
                "EffectTargetFlags" => f => f.TargetFlags,
                "EffectFlags" => f => f.Flags,
                _ => throw new FormatException()
            };
        }

        private void SkipSpace()
        {
            while (cursor < text.Length && char.IsWhiteSpace(text[cursor]))
            {
                cursor++;
            }
        }

        private bool Take(char expected)
        {
            SkipSpace();
            if (cursor >= text.Length || text[cursor] != expected)
            {
                return false;
            }
            cursor++;
            return true;
        }
    }
}
