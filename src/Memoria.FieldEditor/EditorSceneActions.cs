using System.Globalization;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal static class EditorSceneActions
{
    public const string Reference = """
        say <text-key> [window x y]
        ask <text-key> <first> <last> <initial> <cancel> [window x y]
        if-variable <global|field> <name> <eq|ne|lt|le|gt|ge> <value> <otherwise-label>
        if-memory <byte|word|long|saved-byte|saved-word|saved-long> <address> <eq|ne|lt|le|gt|ge|bit-clear|bit-set> <value> <otherwise-label>
        if-result <eq|ne|lt|le|gt|ge> <value> <otherwise-label>
        set <global|field> <name> <value>
        move <x> <y> <z> [stop-distance]
        place <triangle> <x> <y> <z>
        face-player <frames>
        direction <0..255>
        model <number> | animation <clip> | base-animation <idle> <walk> <run>
        speed <value> | wait <frames> | show | hide | disable
        lock-input | restore-input | enable-talk | disable-talk
        request <try|started|returned> <object-id> <slot> <priority>
        request-actor <try|started|returned> <actor-name> <handler-name> <priority>
        battle <formation> <flags> | give-card <card-id>
        transfer <field-id> <triangle> <x> <y> <z> <direction>
        label <name> | jump <label or @original-operation> | return | stop
        push <value> | read <global|field> <name> | write <global|field> <name> | text <text-key>
        branch <label or @original-operation> [high-byte] | native <opcode> [parameter]
        Lines starting with # are notes.
        """;

    public static IReadOnlyList<FieldScriptAction> Parse(string source)
    {
        List<FieldScriptAction> actions = [];
        string[] lines = source.ReplaceLineEndings("\n").Split('\n');
        for (int line = 0; line < lines.Length; line++)
        {
            string[] words = lines[line].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0].StartsWith('#'))
            {
                continue;
            }
            try
            {
                ParseLine(words, actions);
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
            {
                throw new InvalidDataException($"Line {line + 1} ({words[0]}): {exception.Message}", exception);
            }
        }
        return actions.AsReadOnly();
    }

    public static string Format(IReadOnlyList<FieldScriptAction> actions, string? authoringSource = null)
    {
        if (authoringSource is not null)
        {
            try
            {
                if (Parse(authoringSource).SequenceEqual(actions))
                {
                    return authoringSource;
                }
            }
            catch (InvalidDataException)
            {
                // The effective actions own the semantics of an imported contribution.
            }
        }
        List<string> lines = [];
        foreach (FieldScriptAction action in actions)
        {
            if (action.Label is not null)
            {
                lines.Add($"label {action.Label}");
            }
            if (action.Read is { } read)
            {
                lines.Add($"read {ScopeName(read.Scope)} {read.Name}");
            }
            else if (action.Write is { } write)
            {
                lines.Add($"write {ScopeName(write.Scope)} {write.Name}");
            }
            else if (action.Text is { } text)
            {
                lines.Add($"text {text}");
            }
            else if (action.Call is { } call)
            {
                string wait = action.Opcode switch { "REQSW" => "started", "REQEW" => "returned", "GJMP" => "shared", _ => "try" };
                lines.Add(call.Actor is null ? $"request {wait} {call.ObjectId} {call.Slot} {call.Priority}" : $"request-actor {wait} {call.Actor} {call.Handler} {call.Priority}");
            }
            else if (action.Target is { } destination)
            {
                string verb = action.Opcode switch { "JMP" => "jump", "JPF" => "branch", _ => "shared" };
                lines.Add($"{verb} {destination}" + Optional(action.BranchHighByte));
            }
            else if (action.Opcode == "PSHN_L" && action.Parameter is int value)
            {
                lines.Add("push " + value.ToString(CultureInfo.InvariantCulture));
            }
            else if (action.Opcode is { } opcode)
            {
                lines.Add($"native {opcode}" + Optional(action.Parameter));
            }
        }
        return string.Join(Environment.NewLine, lines);

        static string ScopeName(FieldScriptVariableScope scope) => scope == FieldScriptVariableScope.Global ? "global" : "field";
        static string Optional(int? value) => value is int operand ? " " + operand.ToString(CultureInfo.InvariantCulture) : "";
    }

    private static void ParseLine(string[] words, List<FieldScriptAction> actions)
    {
        int operands = words.Length - 1;

        void Arity(int minimum, int? maximum = null)
        {
            if (operands < minimum || operands > (maximum ?? minimum))
            {
                throw new FormatException("Supply the listed command arguments.");
            }
        }

        int Int(int index) => int.Parse(words[index], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        void Native(string name, int? parameter = null) => actions.Add(new() { Opcode = name, Parameter = parameter });

        void Push(int value) => Native("PSHN_L", value);

        void PushArguments(int start, int count)
        {
            for (int index = start; index < start + count; index++)
            {
                Push(Int(index));
            }
        }

        void Compare(string test, int value, string otherwise)
        {
            Push(value);
            if (test is "bit-clear" or "bit-set")
            {
                Native("CAL", 12);
                Push(0);
            }
            Native("CAL", test switch { "eq" or "bit-clear" => 6, "ne" or "bit-set" => 7, "gt" => 8, "lt" => 9, "le" => 10, "ge" => 11, _ => throw new FormatException("Unknown comparison.") });
            actions.Add(new() { Opcode = "JPF", Target = otherwise });
        }

        void Stack(string opcode, int count, int? parameter = null)
        {
            Arity(count);
            PushArguments(1, count);
            Native(opcode, parameter);
        }

        switch (words[0])
        {
            case "say":
            case "ask":
                bool ask = words[0] == "ask";
                int textEnd = ask ? 5 : 1;
                if (operands != textEnd && operands != textEnd + 3)
                {
                    throw new FormatException("Supply a text key and its operands. Window, X and Y are optional as a group.");
                }
                Push(operands == textEnd ? 0 : Int(textEnd + 1));
                actions.Add(new() { Text = words[1] });
                if (ask)
                {
                    PushArguments(2, 4);
                }
                Push(operands == textEnd ? 36 : Int(textEnd + 2));
                Push(operands == textEnd ? 8 : Int(textEnd + 3));
                Native(ask ? "AASK" : "AMESW");
                break;
            case "if-variable":
                Arity(5);
                actions.Add(new() { Read = Variable(words[1], words[2]) });
                Compare(words[3], Int(4), words[5]);
                break;
            case "if-memory":
                Arity(5);
                Native(Memory(words[1]), Int(2));
                Compare(words[3], Int(4), words[5]);
                break;
            case "if-result":
                Arity(3);
                Native("PSHI_L", 0);
                Compare(words[1], Int(2), words[3]);
                break;
            case "set":
                Arity(3);
                Push(Int(3));
                actions.Add(new() { Write = Variable(words[1], words[2]) });
                break;
            case "read":
            case "write":
                Arity(2);
                FieldScriptVariableRef variable = Variable(words[1], words[2]);
                actions.Add(words[0] == "read" ? new() { Read = variable } : new() { Write = variable });
                break;
            case "text":
                Arity(1);
                actions.Add(new() { Text = words[1] });
                break;
            case "move":
                Arity(3, 4);
                PushArguments(1, 3);
                Push(operands == 4 ? Int(4) : 0);
                Native("MOVE");
                break;
            case "place":
                Arity(4);
                PushArguments(2, 3);
                Native("SET3", Int(1));
                break;
            case "face-player":
                Arity(1);
                Push(0);
                Push(Int(1));
                Native("PCTURN");
                break;
            case "direction":
                Stack("DIR", 1);
                break;
            case "model":
                Arity(1);
                Native("SETMODEL", Int(1));
                break;
            case "animation":
                Arity(1);
                Native("ANIMEKEEP", Int(1));
                break;
            case "base-animation":
                Arity(3);
                Push(Int(3));
                Push(Int(2));
                Native("BASEANIME", Int(1));
                break;
            case "speed":
                Stack("MSPEED", 1);
                break;
            case "wait":
                Stack("WAIT", 1);
                break;
            case "battle":
                Stack("BATTLE", 2);
                break;
            case "give-card":
                Stack("GETCARD", 1);
                break;
            case "transfer":
                Arity(6);
                Push(Int(1));
                PushArguments(3, 4);
                Native("MAPJUMP3", Int(2));
                break;
            case "request":
            case "request-actor":
                Arity(4);
                string request = words[1] switch { "try" => "REQ", "started" => "REQSW", "returned" => "REQEW", "shared" => "GJMP", _ => throw new FormatException("Unknown request wait mode.") };
                FieldScriptCall call = words[0] == "request-actor" ? new() { Actor = words[2], Handler = words[3], Priority = Int(4) } : new() { ObjectId = Int(2), Slot = Int(3), Priority = Int(4) };
                actions.Add(new() { Opcode = request, Call = call });
                break;
            case "label":
                Arity(1);
                actions.Add(new() { Label = words[1] });
                break;
            case "jump":
            case "branch":
            case "shared":
                Arity(1, words[0] == "shared" ? 1 : 2);
                string jump = words[0] switch { "jump" => "JMP", "branch" => "JPF", _ => "GJMP" };
                actions.Add(new() { Opcode = jump, Target = words[1], BranchHighByte = operands == 2 ? Int(2) : null });
                break;
            case "push":
                Arity(1);
                Push(Int(1));
                break;
            case "native":
                Arity(1, 2);
                Native(words[1].ToUpperInvariant(), operands == 2 ? Int(2) : null);
                break;
            default:
                Arity(0);
                (string opcode, int? operand) = words[0] switch
                {
                    "show" => ("SHOW", (int?)null), "hide" => ("HIDE", (int?)null), "disable" => ("UNUSE", 0), "lock-input" => ("UCOFF", (int?)null),
                    "restore-input" => ("UCON", (int?)null), "enable-talk" => ("TALKON", (int?)null), "disable-talk" => ("TALKOFF", (int?)null),
                    "return" => ("RET", 8), "stop" => ("HALT", 0), _ => throw new FormatException("Unknown scene command.")
                };
                Native(opcode, operand);
                break;
        }
    }

    private static FieldScriptVariableRef Variable(string scope, string name)
    {
        return new(scope switch { "field" => FieldScriptVariableScope.Field, "global" => FieldScriptVariableScope.Global, _ => throw new FormatException("Use field or global scope.") }, name);
    }

    private static string Memory(string size)
    {
        return size switch { "byte" => "PSHM_B", "word" => "PSHM_W", "long" => "PSHM_L", "saved-byte" => "PSHSM_B", "saved-word" => "PSHSM_W", "saved-long" => "PSHSM_L", _ => throw new FormatException("Unknown memory width or scope.") };
    }
}
