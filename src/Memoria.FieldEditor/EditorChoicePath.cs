using System.Globalization;

namespace Memoria.FieldEditor;

internal sealed record EditorChoicePath(IReadOnlySet<int> Visible, IReadOnlySet<int> Decisions, IReadOnlySet<int> Uncertain)
{
    public static (int Line, string[] Words)[] Commands(string source)
    {
        return source.ReplaceLineEndings("\n").Split('\n').Select((line, index) => (Line: index, Words: line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(command => command.Words.Length > 0 && !command.Words[0].StartsWith('#')).ToArray();
    }

    public static string[][] Lines(string source) => Commands(source).Select(command => command.Words).ToArray();

    public static EditorChoicePath Trace(string[][] lines, int question, int? result)
    {
        var labels = lines.Select((words, index) => (words, index)).Where(item => item.words is ["label", _]).ToDictionary(item => item.words[1], item => item.index, StringComparer.Ordinal);
        HashSet<int> visible = [];
        HashSet<int> decisions = [];
        HashSet<int> uncertain = [];
        HashSet<(int, bool)> visited = [];
        Queue<(int Index, bool IsAnswer)> remaining = new([(0, false)]);
        while (remaining.TryDequeue(out var state))
        {
            int index = state.Index;
            if ((uint)index >= lines.Length || !visited.Add(state))
            {
                continue;
            }
            visible.Add(index);
            string[] words = lines[index];
            string command = words[0];
            if (command is "return" or "stop" or "transfer" || command == "native" && words[1].ToUpperInvariant() is "RET" or "HALT" or "MAPJUMP" or "MAPJUMP3")
            {
                continue;
            }
            bool answer = command == "ask" ? index == question : state.IsAnswer && command is not ("battle" or "give-card" or "native" or "request" or "request-actor" or "shared");
            bool conditional = command == "branch" || command.StartsWith("if-", StringComparison.Ordinal);
            bool? success = null;
            if (command == "if-result" && answer)
            {
                decisions.Add(index);
                if (result is int value)
                {
                    success = Compare(value, words[1], int.Parse(words[2], CultureInfo.InvariantCulture));
                }
            }
            else if (conditional || command is "shared" or "ask" && index != question)
            {
                uncertain.Add(index);
            }
            if ((command is "jump" or "shared" || conditional && success != true) && labels.TryGetValue(command is "jump" or "branch" or "shared" ? words[1] : words[^1], out int target))
            {
                remaining.Enqueue((target, answer));
            }
            if (command != "jump" && success != false)
            {
                remaining.Enqueue((index + 1, answer));
            }
        }
        decisions.ExceptWith(uncertain);
        return new(visible, decisions, uncertain);
    }

    public static bool Compare(int result, string test, int value)
    {
        return test switch
        {
            "eq" => result == value,
            "ne" => result != value,
            "gt" => result > value,
            "lt" => result < value,
            "ge" => result >= value,
            "le" => result <= value,
            "bit-clear" => (result & value) == 0,
            "bit-set" => (result & value) != 0,
            _ => throw new InvalidDataException("Unknown comparison.")
        };
    }
}
