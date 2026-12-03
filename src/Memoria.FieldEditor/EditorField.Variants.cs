using System.Globalization;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed partial class EditorField
{
    public FieldScriptEdit Reanchor(EditorField source, FieldScriptEdit original)
    {
        if (source.Id != Id || !string.Equals(source.Name, Name, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Choose a language resource for the same field.");
        }
        IReadOnlyList<FieldScriptInstruction> before = FieldScriptCompiler.ReadInstructions(source.Program);
        IReadOnlyList<FieldScriptInstruction> after = FieldScriptCompiler.ReadInstructions(Program);
        EditorHandler sourceOwner = source.Handlers[original.ScriptPointer];
        EditorHandler targetOwner = ResolveOwner(sourceOwner);
        Dictionary<string, string> renamedTargets = new(StringComparer.Ordinal);
        int position = ResolveOperation(original.Operation, sourceOwner, targetOwner, Math.Max(1, original.Expect.Count));
        FieldScriptAction[] actions = original.Actions.Select(MapAction).ToArray();
        FieldScriptEdit moved = original.Expect.Count == 0 ? Insert(targetOwner.Pointer.Index, position, actions) : Replace(targetOwner.Pointer.Index, position, original.Expect.Count, actions);
        string? text = original.AuthoringSource;
        if (text is not null)
        {
            text = System.Text.RegularExpressions.Regex.Replace(text, "(?<!\\S)@[0-9]+(?!\\S)", match => renamedTargets.GetValueOrDefault(match.Value) ?? match.Value);
        }
        return moved with { Title = original.Title, AuthoringSource = text };

        EditorHandler ResolveOwner(EditorHandler owner)
        {
            EditorHandler[] named = Handlers.Where(handler => handler.ObjectName == owner.ObjectName && handler.Slot == owner.Slot && handler.Area == owner.Area && handler.Door == owner.Door).ToArray();
            if (named is [EditorHandler match])
            {
                return match;
            }
            throw new InvalidDataException($"No unique resource handler matches {owner.ObjectName}/{owner.Slot}.");
        }

        int ResolveOperation(int old, EditorHandler from, EditorHandler to, int span)
        {
            int minimum = from.Script.Start;
            int maximum = source.Handlers.ElementAtOrDefault(from.Pointer.Index + 1)?.Script.Start ?? source.program.Operations.Count;
            int targetMinimum = to.Script.Start;
            int targetMaximum = Handlers.ElementAtOrDefault(to.Pointer.Index + 1)?.Script.Start ?? program.Operations.Count;
            if (old < minimum || old >= maximum || old + span > maximum)
            {
                throw new InvalidDataException($"Original operation {old} is outside its handler.");
            }
            var matches = Enumerable.Range(targetMinimum, Math.Max(0, targetMaximum - targetMinimum - span + 1)).Where(candidate => Enumerable.Range(0, span).All(offset => Equivalent(before[old + offset], after[candidate + offset])))
                .Select(candidate => (Operation: candidate, Score: ContextScore(candidate))).OrderByDescending(candidate => candidate.Score).ToArray();
            if (matches.Length == 0 || matches[0].Score < 3 || matches.Length > 1 && matches[0].Score == matches[1].Score)
            {
                throw new InvalidDataException($"No unique verified original anchor matches {from.ObjectName}/{from.Slot} at {old}. Choose the operation in the target resource.");
            }
            return matches[0].Operation;

            int ContextScore(int candidate)
            {
                int score = 0;
                for (int delta = -5; delta < span + 5; delta++)
                {
                    int oldPosition = old + delta;
                    int newPosition = candidate + delta;
                    if (oldPosition >= minimum && oldPosition < maximum && newPosition >= targetMinimum && newPosition < targetMaximum && Equivalent(before[oldPosition], after[newPosition]))
                    {
                        score++;
                    }
                }
                return score;
            }
        }

        FieldScriptAction MapAction(FieldScriptAction action)
        {
            if (action.Target is { } anchor && anchor.StartsWith('@') && int.TryParse(anchor.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int value))
            {
                int resolved;
                if (action.Opcode == "GJMP")
                {
                    resolved = ResolveOwner(source.Handlers[value]).Pointer.Index;
                }
                else
                {
                    EditorHandler from = source.Handlers[before[value].ScriptPointer];
                    resolved = ResolveOperation(value, from, ResolveOwner(from), 1);
                }
                string target = "@" + resolved.ToString(CultureInfo.InvariantCulture);
                renamedTargets[anchor] = target;
                return action with { Target = target };
            }
            if (action.Call is { ObjectId: int obj, Slot: int slot } call)
            {
                EditorHandler from = source.Handlers.Single(candidate => candidate.ObjectId == obj && candidate.Slot == slot);
                EditorHandler to = ResolveOwner(from);
                return action with { Call = call with { ObjectId = to.ObjectId, Slot = to.Slot } };
            }
            if (action.Call is null && action.Target is null && action.Opcode is "REQ" or "REQSW" or "REQEW" or "GJMP" or "JMP" or "JPF")
            {
                throw new InvalidDataException("A direct native branch or request needs an explicit target in the new resource. Use a typed request or a named branch before transferring it.");
            }
            return action;
        }

        static bool Equivalent(FieldScriptInstruction left, FieldScriptInstruction right)
        {
            return left.Opcode == right.Opcode && (left.Parameter == right.Parameter || left.Opcode is "JMP" or "JPF");
        }
    }
}
