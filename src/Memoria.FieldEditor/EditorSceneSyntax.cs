using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

// Offsets refer to the unmodified UTF-16 text used by the editor. All ranges are half-open.
internal sealed record EditorSceneCommand(int Line, int LineStart, int LineEnd, int NextLine, string[] Words, int[] Offsets, int FirstAction, int ActionCount)
{
    public int Start => Offsets[0];
    public int End => Offsets[^1] + Words[^1].Length;
}

internal sealed record EditorSceneSyntax(string Source, EditorSceneCommand[] Commands, IReadOnlyList<FieldScriptAction> Actions, IReadOnlyDictionary<string, int> Labels)
{
    public IEnumerable<(EditorSceneCommand Command, FieldScriptAction Action)> LocatedActions()
    {
        foreach (EditorSceneCommand command in Commands)
        {
            for (int index = command.FirstAction; index < command.FirstAction + command.ActionCount; index++)
            {
                yield return (command, Actions[index]);
            }
        }
    }

    public static EditorSceneSyntax Read(string source)
    {
        List<FieldScriptAction> actions = [];
        List<EditorSceneCommand> commands = [];
        Dictionary<string, int> labels = new(StringComparer.Ordinal);
        int start = 0;
        int line = 0;
        foreach (ReadOnlySpan<char> content in source.AsSpan().EnumerateLines())
        {
            int end = start + content.Length;
            int next = end == source.Length ? end : end + (source.AsSpan(end).StartsWith("\r\n") ? 2 : 1);
            if (!content.TrimStart().StartsWith("#") && !content.IsWhiteSpace())
            {
                string[] words = content.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                int[] offsets = new int[words.Length];
                int position = start;
                for (int index = 0; index < words.Length; index++)
                {
                    while (char.IsWhiteSpace(source[position]))
                    {
                        position++;
                    }
                    offsets[index] = position;
                    position += words[index].Length;
                }
                int first = actions.Count;
                try
                {
                    EditorSceneActions.ParseLine(words, actions);
                }
                catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
                {
                    throw new InvalidDataException($"Line {line + 1} ({words[0]}): {exception.Message}", exception);
                }
                if (words is ["label", var label] && !labels.TryAdd(label, commands.Count))
                {
                    throw new InvalidDataException($"Line {line + 1} (label): Duplicate label '{label}'.");
                }
                commands.Add(new(line, start, end, next, words, offsets, first, actions.Count - first));
            }
            start = next;
            line++;
        }
        return new(source, commands.ToArray(), actions.AsReadOnly(), labels);
    }

    public static EditorSceneSyntax? TryRead(string source)
    {
        try
        {
            return Read(source);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public static EditorSceneSyntax? Matching(IReadOnlyList<FieldScriptAction> actions, string? authoringSource)
    {
        // Imported actions are authoritative even if the package also includes stale authoring text.
        return authoringSource is not null && TryRead(authoringSource) is { } syntax && syntax.Actions.SequenceEqual(actions) ? syntax : null;
    }

    public static EditorSceneSyntax ForActions(IReadOnlyList<FieldScriptAction> actions, string? authoringSource)
    {
        if (Matching(actions, authoringSource) is { } syntax)
        {
            return syntax;
        }
        EditorSceneSyntax formatted = Read(EditorSceneActions.FormatActions(actions));
        // A label attached to an imported operation becomes a separate line in the low-level view.
        if (formatted.Actions.Count != actions.Count)
        {
            int first = 0;
            for (int index = 0; index < formatted.Commands.Length; index++)
            {
                EditorSceneCommand command = formatted.Commands[index];
                bool attached = command.Words[0] == "label" && actions[first] != formatted.Actions[index];
                formatted.Commands[index] = command with { FirstAction = first, ActionCount = attached ? 0 : 1 };
                if (!attached)
                {
                    first++;
                }
            }
        }
        return formatted with { Actions = actions };
    }
}
