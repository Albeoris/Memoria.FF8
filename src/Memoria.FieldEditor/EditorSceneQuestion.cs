using System.Globalization;

namespace Memoria.FieldEditor;

internal sealed record EditorAnswer(string Label, string Source);

internal sealed record EditorSceneQuestion(string Key, string Prompt, IReadOnlyList<EditorAnswer> Answers, int Initial, int Cancel)
{
    public string Message => string.Join("{Line}", Answers.Select(answer => answer.Label.Trim()).Prepend(Prompt.Trim()));

    public string Compose(string? labelPrefix = null)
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
        string prefix = labelPrefix ?? "question_" + Guid.NewGuid().ToString("N") + "_";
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

        static bool SingleLine(string text) => !string.IsNullOrWhiteSpace(text) && text.IndexOfAny(['\n', '\r']) < 0 && !text.Contains("{Line}", StringComparison.Ordinal) && !text.Contains("{Next}", StringComparison.Ordinal) && !text.Contains("{End}", StringComparison.Ordinal);
    }
}

internal sealed record EditorQuestionBlock(EditorSceneQuestion Question, string LabelPrefix, string Before, string After)
{
    public string Replace(EditorSceneQuestion updated) => Before + updated.Compose(LabelPrefix) + After;

    public static EditorQuestionBlock? Read(string source, string key, string message, int? sourceLine = null)
    {
        string[] text = message.ReplaceLineEndings("\n").Split('\n');
        string[] lines = source.Split('\n');
        int start = sourceLine ?? Array.FindIndex(lines, line => line.TrimEnd('\r').StartsWith($"ask {key} ", StringComparison.Ordinal));
        if (start < 0 || start + 1 >= lines.Length || text.Length < 3 || text.Length > byte.MaxValue + 1
            || lines[start].TrimEnd('\r').Split(' ') is not ["ask", var actualKey, "1", var count, var first, var back] || key != actualKey
            || !int.TryParse(count, out int total) || total != text.Length - 1
            || !int.TryParse(first, out int initial) || initial < 1 || initial > total
            || !int.TryParse(back, out int cancel) || cancel < 1 || cancel > total
            || lines[start + 1].TrimEnd('\r').Split(' ') is not ["if-result", "eq", "0", var other]
            || other.Split('_') is not ["question", var id, "1"] || !Guid.TryParseExact(id, "N", out _))
        {
            return null;
        }
        string prefix = "question_" + id + "_";
        string end = prefix + "end";
        List<EditorAnswer> answers = [];
        int line = start + 1;
        for (int index = 0; index < total; index++)
        {
            bool last = index == total - 1;
            string target = last ? end : prefix + (index + 1).ToString(CultureInfo.InvariantCulture);
            if (line >= lines.Length || lines[line].TrimEnd('\r') != FormattableString.Invariant($"if-result eq {index} {target}"))
            {
                return null;
            }
            int label = Array.FindIndex(lines, line + 1, candidate => candidate.TrimEnd('\r') == "label " + target);
            if (label < 0 || !last && (label <= line + 1 || lines[label - 1].TrimEnd('\r') != "jump " + end))
            {
                return null;
            }
            int bodyLength = label - line - (last ? 1 : 2);
            answers.Add(new(text[index + 1], string.Join("\n", lines, line + 1, bodyLength).TrimEnd('\r')));
            line = label + 1;
        }
        int offset = lines.Take(start).Sum(item => item.Length + 1);
        int final = lines.Take(line - 1).Sum(item => item.Length + 1) + lines[line - 1].TrimEnd('\r').Length;
        return new(new(key, text[0], answers, initial - 1, cancel - 1), prefix, source[..offset], source[final..]);
    }
}
