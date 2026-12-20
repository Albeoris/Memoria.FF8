using System.Globalization;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal enum EditorChoiceEnding
{
    FinishConversation, ContinueOriginal, Transfer
}

internal sealed record EditorChoiceExtension(string Label, string Reply, int Index, string Actions = "", EditorChoiceEnding Ending = EditorChoiceEnding.FinishConversation)
{
    // The exported low-level form has five pushes followed by MAPJUMP3. Keep the operands together.
    public static int[] TerminalTransferLines(string source)
    {
        var commands = EditorChoicePath.Commands(source);
        string[]? last = commands.LastOrDefault().Words;
        if (last is ["transfer", ..])
        {
            return [commands[^1].Line];
        }
        if (last is not ["native", var opcode, ..] || !opcode.Equals("MAPJUMP3", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }
        if (commands.Length < 6 || commands[^6..^1].Any(command => command.Words is not ["push", _]))
        {
            throw new InvalidDataException("This transfer computes its destination. Edit the commands to change it.");
        }
        return commands[^6..].Select(command => command.Line).ToArray();
    }

    public static string SetDestination(string source, string destination)
    {
        int[] transfer = TerminalTransferLines(source);
        if (transfer.Length > 0)
        {
            string newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            List<string> lines = source.ReplaceLineEndings("\n").Split('\n').ToList();
            int line = transfer[^1];
            string previous = lines[line];
            lines[line] = previous[..(previous.Length - previous.TrimStart().Length)] + destination;
            for (int index = transfer.Length - 2; index >= 0; index--)
            {
                lines.RemoveAt(transfer[index]);
            }
            return string.Join(newline, lines);
        }
        string separator = source.Length == 0 || source.EndsWith('\n') ? "" : Environment.NewLine;
        return source + separator + destination + Environment.NewLine;
    }

    public static void ValidateActions(string source)
    {
        var commands = EditorChoicePath.Commands(source);
        EditorChoicePath path = EditorChoicePath.Trace(commands.Select(command => command.Words).ToArray(), -1, null);
        for (int index = 0; index < commands.Length; index++)
        {
            // Generated answer blocks include a jump to the common end even when that branch transfers.
            if (!path.Visible.Contains(index) && commands[index].Words[0] is not ("label" or "jump"))
            {
                throw new InvalidDataException($"Line {commands[index].Line + 1} ({commands[index].Words[0]}) is unreachable. Move the action before the exit or remove it.");
            }
        }
    }
}

internal sealed partial class EditorDocument
{
    private sealed record ChoiceShape(int Start, int RestoreControl, int First, int Last, string OriginalText, int[] Operands, string Opcode);

    public bool CanExtendChoice(EditorSceneStep step)
    {
        return HasCurrentVariant && ChoiceAt(step) is { } shape && ConflictingChoiceEdit(step, shape) is null;
    }

    public EditorChoiceExtension? ExtendedChoice(EditorSceneStep step)
    {
        return ChoiceAt(step) is { } shape ? ReadExtension(step, shape).Extension : null;
    }

    public EditorSceneStep? OriginalQuestion(FieldScriptEdit edit)
    {
        if (edit.Expect.Count is not (6 or 8) || edit.Actions.FirstOrDefault()?.Text is not { } key || !key.StartsWith("choice_", StringComparison.Ordinal))
        {
            return null;
        }
        EditorHandler owner = Field.Handlers[edit.ScriptPointer];
        int operation = edit.Operation + edit.Expect.Count - 1;
        EditorSceneStep? step = Field.ReadSceneSteps(owner, edit.Operation - 1, operation).FirstOrDefault(candidate => candidate.Operation == operation && candidate.Kind == EditorSceneStepKind.Choice);
        return step is not null && ChoiceAt(step) is { } shape && ReadExtension(step, shape).Edit == edit ? step : null;
    }

    public void ExtendChoice(EditorSceneStep step, string label, string reply, string actions = "", EditorChoiceEnding ending = EditorChoiceEnding.FinishConversation)
    {
        label = label.Trim();
        reply = reply.Trim();
        actions = actions.Trim();
        if (label.Length == 0 || label.IndexOfAny(['\r', '\n', '{', '}']) >= 0)
        {
            throw new InvalidDataException("A new answer requires a one-line label.");
        }
        if (!HasCurrentVariant || ChoiceAt(step) is not { } shape || ConflictingChoiceEdit(step, shape) is not null)
        {
            throw new InvalidDataException("This question has a different or already edited control flow. Open its code to change the branches.");
        }
        FieldScriptEdit? previous = ReadExtension(step, shape).Edit;
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        string stem = ChoiceKey(step);
        string key = previous?.Actions[0].Text ?? stem;
        for (int suffix = 2; previous is null && (dialogue.ContainsKey(key) || dialogue.ContainsKey(key + "_reply")); suffix++)
        {
            key = FormattableString.Invariant($"{stem}_{suffix}");
        }
        IReadOnlyList<FieldScriptAction> body = EditorSceneActions.Parse(actions);
        EditorChoiceExtension.ValidateActions(actions);
        bool transfers = body.LastOrDefault()?.Opcode == "MAPJUMP3";
        if (ending == EditorChoiceEnding.Transfer && !transfers)
        {
            throw new InvalidDataException("Add a field transfer as the last action or choose another ending.");
        }
        if (transfers && ending != EditorChoiceEnding.Transfer)
        {
            throw new InvalidDataException("The last action transfers to another field. Choose the transfer ending or remove that action.");
        }
        SetText(dialogue, key, Field.Language, shape.OriginalText + "{Line}" + label + "{End}");
        if (reply.Length != 0)
        {
            SetText(dialogue, key + "_reply", Field.Language, End(reply.ReplaceLineEndings("{Line}")));
        }
        string source = ChoiceHeader(shape, key, reply.Length > 0) + actions + "\n" + ChoiceFooter(shape, key, ending);
        FieldScriptEdit extension = Field.Replace(step.Owner.Pointer.Index, shape.Start, step.Operation - shape.Start + 1, EditorSceneActions.Parse(source)) with { Title = "Add response", AuthoringSource = source };
        FieldScriptPatch candidate = WithEdits(ActiveEdits.Where(edit => edit != previous).Append(extension).OrderBy(edit => edit.Operation).ToArray()) with { Dialogue = dialogue };
        _ = Compile(candidate);
        Change(candidate);
    }

    private static string ChoiceHeader(ChoiceShape shape, string key, bool reply)
    {
        int[] operands = shape.Operands;
        List<FieldScriptAction> actions = [new() { Text = key }, Push(shape.First), Push(shape.Last + 1), Push(operands[4]), Push(operands[5])];
        if (shape.Opcode == "AASK")
        {
            actions.Add(Push(operands[6]));
            actions.Add(Push(operands[7]));
        }
        actions.AddRange([
            new() { Opcode = shape.Opcode },
            new() { Opcode = "PSHI_L", Parameter = 0 },
            Push(shape.Last - shape.First + 1), new() { Opcode = "CAL", Parameter = 6 },
            new() { Opcode = "JPF", Target = key + "_original" }
        ]);
        if (reply)
        {
            actions.Add(Push(operands[0]));
            actions.Add(new() { Text = key + "_reply" });
            if (shape.Opcode == "AASK")
            {
                actions.Add(Push(operands[6]));
                actions.Add(Push(operands[7]));
            }
            actions.Add(new() { Opcode = shape.Opcode == "AASK" ? "AMESW" : "MESW" });
        }
        return EditorSceneActions.Format(actions).ReplaceLineEndings("\n") + "\n";
    }

    private static string ChoiceFooter(ChoiceShape shape, string key, EditorChoiceEnding ending)
    {
        // The original comparison reads result zero. Re-enter it with the first answer even if an action changed the result.
        string continuation = ending switch
        {
            EditorChoiceEnding.ContinueOriginal => "push 0\nnative POPI_L 0\n",
            EditorChoiceEnding.FinishConversation => "jump @" + shape.RestoreControl.ToString(CultureInfo.InvariantCulture) + "\n",
            EditorChoiceEnding.Transfer => "",
            _ => throw new ArgumentOutOfRangeException(nameof(ending))
        };
        return continuation + "label " + key + "_original";
    }

    private (FieldScriptEdit? Edit, EditorChoiceExtension? Extension) ReadExtension(EditorSceneStep step, ChoiceShape shape)
    {
        string stem = ChoiceKey(step);
        FieldScriptEdit? edit = ActiveEdits.FirstOrDefault(edit => edit.Operation == shape.Start && edit.ScriptPointer == step.Owner.Pointer.Index && edit.Expect.Count == step.Operation - shape.Start + 1);
        if (edit?.Actions.FirstOrDefault()?.Text is not { } key || key != stem && !key.StartsWith(stem + "_", StringComparison.Ordinal)
            || Patch.Dialogue.GetValueOrDefault(key)?.GetValueOrDefault(Field.Language) is not { } options)
        {
            return default;
        }
        string source = EditorSceneActions.Format(edit.Actions, edit.AuthoringSource).ReplaceLineEndings("\n");
        string header = ChoiceHeader(shape, key, true);
        string reply = "";
        if (source.StartsWith(header, StringComparison.Ordinal))
        {
            if (Patch.Dialogue.GetValueOrDefault(key + "_reply")?.GetValueOrDefault(Field.Language) is not { } text)
            {
                return default;
            }
            reply = WithoutEnd(text).Replace("{Line}", "\n", StringComparison.Ordinal);
        }
        else
        {
            header = ChoiceHeader(shape, key, false);
            if (!source.StartsWith(header, StringComparison.Ordinal))
            {
                return default;
            }
        }
        string label = WithoutEnd(options).Split("{Line}", StringSplitOptions.None)[^1];
        string tail = source[header.Length..];
        foreach (EditorChoiceEnding ending in Enum.GetValues<EditorChoiceEnding>())
        {
            string footer = ChoiceFooter(shape, key, ending);
            if (tail == footer || tail.EndsWith("\n" + footer, StringComparison.Ordinal))
            {
                string actions = tail[..^footer.Length].Trim();
                if (ending == EditorChoiceEnding.Transfer && EditorSceneActions.Parse(actions).LastOrDefault()?.Opcode != "MAPJUMP3")
                {
                    return default;
                }
                return (edit, new(label, reply, shape.Last + 1, actions, ending));
            }
        }
        return default;
    }

    private ChoiceShape? ChoiceAt(EditorSceneStep step)
    {
        if (step.Kind != EditorSceneStepKind.Choice || step.Message is not int message || step.Choice is not { Count: 4 } choices || !Field.IsAuthoringSpan(step.Owner, step.Start, step.Operation - step.Start + 1)
            || (uint)message >= Field.BankText.Count || choices[0] < 0 || choices[1] != choices[0] + 1 || choices[1] >= byte.MaxValue
            || choices[2] < choices[0] || choices[2] > choices[1] || choices[3] < choices[0] || choices[3] > choices[1])
        {
            return null;
        }
        IReadOnlyList<FieldScriptInstruction> operations = FieldScriptCompiler.ReadInstructions(Field.Program);
        string opcode = operations[step.Operation].Opcode;
        int arity = opcode == "AASK" ? 8 : opcode == "ASK" ? 6 : 0;
        if (arity == 0 || step.Start + arity != step.Operation || step.Operation + 4 >= operations.Count)
        {
            return null;
        }
        FieldScriptInstruction[] operands = operations.Skip(step.Start).Take(arity).ToArray();
        int branch = step.Operation + 4;
        if (operands.Any(operand => operand is not { Opcode: "PSHN_L", Parameter: not null })
            || operations[branch - 3] is not { Opcode: "PSHI_L", Parameter: 0 }
            || operations[branch - 2] is not { Opcode: "PSHN_L", Parameter: 0 }
            || operations[branch - 1] is not { Opcode: "CAL", Parameter: 6 }
            || operations[branch] is not { Opcode: "JPF", BranchTarget: int restore }
            || restore <= branch || restore >= operations.Count || operations[restore].Opcode != "UCON"
            || !step.Owner.Script.ContainsOperation(restore) || operations[restore].ScriptPointer != step.Owner.Pointer.Index)
        {
            return null;
        }
        string originalText = Field.BankText[message].Replace("{End}", "", StringComparison.Ordinal);
        if (originalText.Contains("{Next}", StringComparison.Ordinal) || originalText.Split("{Line}", StringSplitOptions.None).Length != choices[1] + 1)
        {
            return null;
        }
        return new(step.Start + 1, restore, choices[0], choices[1], originalText, operands.Select(operand => operand.Parameter!.Value).ToArray(), opcode);
    }

    private FieldScriptEdit? ConflictingChoiceEdit(EditorSceneStep step, ChoiceShape shape)
    {
        FieldScriptEdit? previous = ReadExtension(step, shape).Edit;
        return ActiveEdits.FirstOrDefault(edit => edit != previous && (Covers(edit, step.Start, step.Operation + 4) || Covers(edit, shape.RestoreControl, shape.RestoreControl)));

        static bool Covers(FieldScriptEdit edit, int first, int last) => edit.Operation <= last && edit.Operation + Math.Max(1, edit.Expect.Count) > first;
    }

    private static string ChoiceKey(EditorSceneStep step) => FormattableString.Invariant($"choice_{step.Owner.Pointer.Index}_{step.Operation}");
}
