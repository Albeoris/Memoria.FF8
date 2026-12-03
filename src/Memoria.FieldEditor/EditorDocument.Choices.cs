using System.Globalization;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed record EditorChoiceExtension(string Label, string Reply, int Index);

internal sealed partial class EditorDocument
{
    private sealed record ChoiceShape(int Start, int RestoreControl, int First, int Last, string OriginalText, int[] Operands, string Opcode);

    public bool CanExtendChoice(EditorSceneStep step)
    {
        return HasCurrentVariant && ChoiceAt(step) is { } shape && ConflictingChoiceEdit(step, shape) is null;
    }

    public EditorChoiceExtension? ExtendedChoice(EditorSceneStep step)
    {
        if (ChoiceAt(step) is not { } shape || ChoiceEdit(step, shape) is null)
        {
            return null;
        }
        string key = ChoiceKey(step);
        if (Patch.Dialogue.GetValueOrDefault(key)?.GetValueOrDefault(Field.Language) is not { } options
            || Patch.Dialogue.GetValueOrDefault(key + "_reply")?.GetValueOrDefault(Field.Language) is not { } reply)
        {
            return null;
        }
        string label = options.Replace("{End}", "", StringComparison.Ordinal).Split("{Line}", StringSplitOptions.None)[^1];
        return new(label, reply.Replace("{End}", "", StringComparison.Ordinal).Replace("{Line}", "\n", StringComparison.Ordinal), shape.Last + 1);
    }

    public void ExtendChoice(EditorSceneStep step, string label, string reply)
    {
        label = label.Trim();
        reply = reply.Trim();
        if (label.Length == 0 || reply.Length == 0 || label.IndexOfAny(['\r', '\n', '{', '}']) >= 0)
        {
            throw new InvalidDataException("A new answer requires a one-line label and a reply.");
        }
        if (!HasCurrentVariant || ChoiceAt(step) is not { } shape || ConflictingChoiceEdit(step, shape) is not null)
        {
            throw new InvalidDataException("This question has a different or already edited control flow. Open its code to change the branches.");
        }
        string key = ChoiceKey(step);
        FieldScriptEdit? previous = ChoiceEdit(step, shape);
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        if (previous is null && (dialogue.ContainsKey(key) || dialogue.ContainsKey(key + "_reply")))
        {
            throw new InvalidDataException("This question's generated dialogue keys are already used.");
        }
        SetText(dialogue, key, Field.Language, shape.OriginalText + "{Line}" + label + "{End}");
        SetText(dialogue, key + "_reply", Field.Language, End(reply));
        FieldScriptEdit extension = Field.Replace(step.Owner.Pointer.Index, shape.Start, step.Operation - shape.Start + 1, ChoiceActions(shape, key)) with { Title = "Add response" };
        FieldScriptPatch candidate = WithEdits(ActiveEdits.Where(edit => edit != previous).Append(extension).OrderBy(edit => edit.Operation).ToArray()) with { Dialogue = dialogue };
        _ = Compile(candidate);
        Change(candidate);
    }

    private static IReadOnlyList<FieldScriptAction> ChoiceActions(ChoiceShape shape, string key)
    {
        int[] operands = shape.Operands;
        string original = key + "_original";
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
            new() { Opcode = "JPF", Target = original },
            Push(operands[0]), new() { Text = key + "_reply" }
        ]);
        if (shape.Opcode == "AASK")
        {
            actions.Add(Push(operands[6]));
            actions.Add(Push(operands[7]));
        }
        actions.Add(new() { Opcode = shape.Opcode == "AASK" ? "AMESW" : "MESW" });
        actions.Add(new() { Opcode = "JMP", Target = "@" + shape.RestoreControl.ToString(CultureInfo.InvariantCulture) });
        actions.Add(new() { Label = original });
        return actions;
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
        FieldScriptEdit? previous = ChoiceEdit(step, shape);
        return ActiveEdits.FirstOrDefault(edit => edit != previous && (Covers(edit, step.Start, step.Operation + 4) || Covers(edit, shape.RestoreControl, shape.RestoreControl)));

        static bool Covers(FieldScriptEdit edit, int first, int last) => edit.Operation <= last && edit.Operation + Math.Max(1, edit.Expect.Count) > first;
    }

    private FieldScriptEdit? ChoiceEdit(EditorSceneStep step, ChoiceShape shape)
    {
        return ActiveEdits.FirstOrDefault(edit => edit.Operation == shape.Start && edit.ScriptPointer == step.Owner.Pointer.Index && edit.Actions.SequenceEqual(ChoiceActions(shape, ChoiceKey(step))));
    }

    private static string ChoiceKey(EditorSceneStep step) => FormattableString.Invariant($"choice_{step.Owner.Pointer.Index}_{step.Operation}");
}
