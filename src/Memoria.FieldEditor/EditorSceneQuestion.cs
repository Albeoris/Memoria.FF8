using System.Globalization;
using System.Text;

namespace Memoria.FieldEditor;

internal sealed record EditorAnswer(string Label, string Source, int? OriginalIndex = null);

internal sealed record EditorSceneQuestion(string Key, string Prompt, IReadOnlyList<EditorAnswer> Answers, int Initial, int Cancel)
{
    public string Message => string.Join("{Line}", Answers.Select(answer => answer.Label.Trim()).Prepend(Prompt.Trim()));

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Key) || Key.Any(char.IsWhiteSpace) || !SingleLine(Prompt) || Answers.Any(answer => !SingleLine(answer.Label)))
        {
            throw new InvalidDataException("Supply a key, a one-line question and text for each answer.");
        }
        if (Answers.Select(answer => answer.Label.Trim()).Distinct(StringComparer.Ordinal).Count() != Answers.Count)
        {
            throw new InvalidDataException("Give each answer a distinct name.");
        }
        if (Answers.Count is < 2 or > byte.MaxValue || (uint)Initial >= Answers.Count || (uint)Cancel >= Answers.Count)
        {
            throw new InvalidDataException("Choose the initial and cancel answers.");
        }
        static bool SingleLine(string text) => !string.IsNullOrWhiteSpace(text) && text.IndexOfAny(['\n', '\r']) < 0 && !text.Contains("{Line}", StringComparison.Ordinal) && !text.Contains("{Next}", StringComparison.Ordinal) && !text.Contains("{End}", StringComparison.Ordinal);
    }

    public string Compose()
    {
        Validate();
        string prefix = "question_" + Guid.NewGuid().ToString("N") + "_";
        string end = prefix + "end";
        List<string> lines = [FormattableString.Invariant($"ask {Key} 1 {Answers.Count} {Initial + 1} {Cancel + 1}")];
        for (int index = 0; index < Answers.Count; index++)
        {
            bool last = index == Answers.Count - 1;
            string otherwise = last ? end : prefix + (index + 1).ToString(CultureInfo.InvariantCulture);
            lines.Add(FormattableString.Invariant($"if-result eq {index} {otherwise}"));
            if (!string.IsNullOrWhiteSpace(Answers[index].Source))
            {
                lines.Add(Answers[index].Source.Trim());
            }
            if (!last)
            {
                lines.Add($"jump {end}");
            }
            lines.Add($"label {otherwise}");
        }
        string source = string.Join(Environment.NewLine, lines);
        _ = EditorSceneActions.Parse(source);
        return source;
    }
}

internal sealed class EditorQuestionBlock
{
    private sealed record Branch(int Start, EditorSceneCommand Guard, int BodyStart, int BodyEnd, EditorSceneCommand? Jump, EditorSceneCommand Label);

    private readonly string source;
    private readonly string prefix;
    private readonly EditorSceneCommand ask;
    private readonly Branch[] branches;

    public EditorSceneQuestion Question { get; }

    private EditorQuestionBlock(EditorSceneQuestion question, string source, string prefix, EditorSceneCommand ask, Branch[] branches)
    {
        Question = question;
        this.source = source;
        this.prefix = prefix;
        this.ask = ask;
        this.branches = branches;
    }

    public static EditorQuestionBlock? Read(string source, string key, string message, int? sourceLine = null)
    {
        return EditorSceneSyntax.TryRead(source) is { } syntax ? Read(syntax, key, message, sourceLine) : null;
    }

    public static EditorQuestionBlock? Read(EditorSceneSyntax syntax, string key, string message, int? sourceLine = null)
    {
        string[] text = message.ReplaceLineEndings("\n").Split('\n');
        EditorSceneCommand[] commands = syntax.Commands;
        int start = -1;
        for (int index = 0; index < commands.Length; index++)
        {
            if (commands[index].Words is ["ask", var name, ..] && name == key && (sourceLine is null || sourceLine == commands[index].Line))
            {
                start = index;
                break;
            }
        }
        int total = text.Length - 1;
        if (start < 0 || start + 1 >= commands.Length || total is < 2 or > byte.MaxValue
            || commands[start + 1].Words is not ["if-result", "eq", _, var other]
            || other.Split('_') is not ["question", var id, "1"] || !Guid.TryParseExact(id, "N", out _))
        {
            return null;
        }
        EditorSceneCommand ask = commands[start];
        int initial = Number(ask, 4);
        int cancel = Number(ask, 5);
        if (Number(ask, 2) != 1 || Number(ask, 3) != total || initial < 1 || initial > total || cancel < 1 || cancel > total)
        {
            return null;
        }
        string prefix = "question_" + id + "_";
        string end = prefix + "end";
        List<EditorAnswer> answers = [];
        List<Branch> branches = [];
        int guard = start + 1;
        int branchStart = commands[guard].LineStart;
        for (int index = 0; index < total; index++)
        {
            bool last = index == total - 1;
            string target = last ? end : prefix + (index + 1).ToString(CultureInfo.InvariantCulture);
            if (guard >= commands.Length || commands[guard].Words is not ["if-result", "eq", _, var otherwise] || otherwise != target || Number(commands[guard], 2) != index
                || !syntax.Labels.TryGetValue(target, out int label) || label <= guard)
            {
                return null;
            }
            int exit = last ? label : label - 1;
            if (!last && (exit <= guard || commands[exit].Words is not ["jump", var destination] || destination != end))
            {
                return null;
            }
            int bodyStart = guard + 1 < exit ? commands[guard + 1].Start : commands[exit].LineStart;
            int bodyEnd = guard + 1 < exit ? commands[exit - 1].End : bodyStart;
            answers.Add(new(text[index + 1], syntax.Source[bodyStart..bodyEnd], index));
            branches.Add(new(branchStart, commands[guard], bodyStart, bodyEnd, last ? null : commands[exit], commands[label]));
            branchStart = commands[label].NextLine;
            guard = label + 1;
        }
        // The form owns its generated labels. Extra entries or jumps into this block require a source edit.
        if (syntax.Actions.Count(action => action.Target?.StartsWith(prefix, StringComparison.Ordinal) == true) != 2 * total - 1
            || syntax.Labels.Keys.Count(label => label.StartsWith(prefix, StringComparison.Ordinal)) != total)
        {
            return null;
        }
        return new(new(key, text[0], answers, initial - 1, cancel - 1), syntax.Source, prefix, ask, branches.ToArray());

        static int Number(EditorSceneCommand command, int index) => int.Parse(command.Words[index], CultureInfo.InvariantCulture);
    }

    public string Replace(EditorSceneQuestion updated)
    {
        updated.Validate();
        string newline = source[ask.LineEnd..ask.NextLine];
        string indent = source[ask.LineStart..ask.Start];
        string end = prefix + "end";
        StringBuilder output = new();
        int cursor = 0;
        ReplaceWord(ask, 1, updated.Key);
        ReplaceNumber(ask, 3, Question.Answers.Count, updated.Answers.Count);
        ReplaceNumber(ask, 4, Question.Initial + 1, updated.Initial + 1);
        ReplaceNumber(ask, 5, Question.Cancel + 1, updated.Cancel + 1);
        CopyTo(branches[0].Start);
        for (int index = 0; index < updated.Answers.Count; index++)
        {
            EditorAnswer answer = updated.Answers[index];
            bool last = index == updated.Answers.Count - 1;
            string target = last ? end : prefix + (index + 1).ToString(CultureInfo.InvariantCulture);
            int original = answer.OriginalIndex ?? (updated.Answers.Count == branches.Length ? index : -1);
            if (original < 0)
            {
                output.Append(indent).Append(FormattableString.Invariant($"if-result eq {index} {target}")).Append(newline);
                if (!string.IsNullOrWhiteSpace(answer.Source))
                {
                    output.Append(answer.Source.ReplaceLineEndings(newline)).Append(newline);
                }
                if (!last)
                {
                    output.Append(indent).Append($"jump {end}").Append(newline);
                }
                output.Append(indent).Append($"label {target}");
                if (!last)
                {
                    output.Append(newline);
                }
                continue;
            }

            Branch branch = branches[original];
            cursor = branch.Start;
            ReplaceNumber(branch.Guard, 2, original, index);
            ReplaceWord(branch.Guard, 3, target);
            CopyTo(branch.BodyStart);
            if (answer.Source.ReplaceLineEndings("\n") == Question.Answers[original].Source.ReplaceLineEndings("\n"))
            {
                CopyTo(branch.BodyEnd);
            }
            else
            {
                output.Append(answer.Source.ReplaceLineEndings(newline));
                if (branch.BodyStart == branch.BodyEnd && answer.Source.Length != 0)
                {
                    output.Append(newline);
                }
                cursor = branch.BodyEnd;
            }
            if (last && branch.Jump is { } jump)
            {
                CopyTo(jump.LineStart);
                cursor = jump.NextLine;
            }
            if (!last && branch.Jump is null)
            {
                CopyTo(branch.Label.LineStart);
                output.Append(indent).Append($"jump {end}").Append(newline);
            }
            ReplaceWord(branch.Label, 1, target);
            CopyTo(branch.Label.LineEnd);
            if (!last)
            {
                output.Append(original == branches.Length - 1 ? newline : source[branch.Label.LineEnd..branch.Label.NextLine]);
            }
        }
        output.Append(source.AsSpan(branches[^1].Label.LineEnd));
        string result = output.ToString();
        if (Read(result, updated.Key, updated.Message.Replace("{Line}", "\n", StringComparison.Ordinal), ask.Line) is null)
        {
            throw new InvalidDataException("The edited branches conflict with the question's control flow.");
        }
        return result;

        void CopyTo(int offset)
        {
            output.Append(source, cursor, offset - cursor);
            cursor = offset;
        }

        void ReplaceNumber(EditorSceneCommand command, int word, int previous, int value)
        {
            if (previous != value)
            {
                ReplaceWord(command, word, value.ToString(CultureInfo.InvariantCulture));
            }
        }

        void ReplaceWord(EditorSceneCommand command, int word, string value)
        {
            CopyTo(command.Offsets[word]);
            output.Append(value);
            cursor += command.Words[word].Length;
        }
    }
}
