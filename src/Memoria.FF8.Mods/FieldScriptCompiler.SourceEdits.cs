using System.Globalization;
using System.Security.Cryptography;
using Memoria.FF8.Runtime;
using EvilForest.FF8;

namespace Memoria.FF8.Mods;

public static partial class FieldScriptCompiler
{
    private sealed record SourceMatch(int Before, int After);
    private sealed record SourceHunk(int Script, int Before, int BeforeEnd, int After, int AfterEnd);
    private sealed record SourceCall(int Count, FieldScriptAction Action);

    /// <summary>Compiles edited EvilForest source and returns guarded deltas which reproduce its linked JSM.</summary>
    public static IReadOnlyList<FieldScriptEdit> CompileSourceEdit(byte[] baseline, string editedSource, FieldScriptCompilation? current = null, string? packageId = null, IReadOnlyList<FieldScriptActor>? authoredActors = null)
    {
        string ownerId = packageId ?? "Memoria/source";
        if (!FieldScriptVariableState.TryGetPackage(ownerId, out string package))
        {
            throw new InvalidDataException("A source edit requires a stable native package identity.");
        }
        FieldScriptBindingTable? bindings = current?.Bindings;
        if (bindings is not null)
        {
            bindings.Validate();
            if (bindings.ProgramSha256 != Convert.ToHexString(SHA256.HashData(current!.Program)))
            {
                throw new InvalidDataException("Authored source bindings do not match the current compiled draft.");
            }
        }
        byte[] binary = CompileSource(editedSource);
        if (baseline.AsSpan().SequenceEqual(binary))
        {
            return [];
        }
        JsmFile before = ReadClassic(baseline);
        JsmFile after = ReadClassic(binary);
        var sourceOwner = new OwnedFieldScriptPatch(ownerId, "field-scripts/source.json", new FieldScriptPatch { SchemaVersion = 1, FieldId = 0, FieldName = "source" });
        ActorPlan actors = PlanActors(before, (authoredActors ?? []).OrderBy(actor => actor.Name, StringComparer.Ordinal).Select(actor => (sourceOwner, package, actor)).ToArray(), null);
        if (actors.Additions.Length != 0)
        {
            after = DetachSourceActors(before, after, current, actors);
        }
        if (!before.Groups.SequenceEqual(after.Groups) || before.Scripts.Length != after.Scripts.Length
            || !before.Scripts.Select(script => script.Callable).SequenceEqual(after.Scripts.Select(script => script.Callable)) || before.End.Callable != after.End.Callable
            || !before.Code.AsSpan(before.End.Position).SequenceEqual(after.Code.AsSpan(after.End.Position))
            || !before.Code.AsSpan(0, before.Scripts[0].Position).SequenceEqual(after.Code.AsSpan(0, after.Scripts[0].Position)))
        {
            throw new InvalidDataException("A source edit must preserve native script identities, callable flags and code outside the scripts.");
        }
        Dictionary<int, SourceCall> calls = ReadSourceCalls(after, actors, package);
        HashSet<int> callWords = calls.SelectMany(call => Enumerable.Range(call.Key, call.Value.Count)).ToHashSet();
        List<SourceMatch>[] matches = new List<SourceMatch>[before.Scripts.Length];
        for (int script = 0; script < matches.Length; script++)
        {
            int oldStart = before.Scripts[script].Position;
            int newStart = after.Scripts[script].Position;
            if (before.Code[oldStart] != after.Code[newStart])
            {
                throw new InvalidDataException($"Source edit changed the entry of native script {script}.");
            }
            matches[script] = FindSourceMatches(before.Code, after.Code, oldStart, ScriptEnd(before, script), newStart, ScriptEnd(after, script));
            matches[script].RemoveAll(match => callWords.Contains(match.After));
        }
        List<SourceHunk> hunks;
        Dictionary<int, int> oldTargets;
        while (true)
        {
            hunks = BuildSourceHunks(before, after, matches);
            oldTargets = BuildSourceTargets(before, after, matches, hunks);
            int removed = 0;
            foreach (List<SourceMatch> script in matches)
            {
                removed += script.RemoveAll(match => before.Code[match.Before] is { Opcode: Opcode.JMP or Opcode.JPF, Parameter: int displacement }
                    && (!oldTargets.TryGetValue(Word.BranchTarget(match.Before, displacement), out int target) || target != Word.BranchTarget(match.After, after.Code[match.After].Parameter!.Value)));
            }
            if (removed == 0)
            {
                break;
            }
        }
        var originalDestinations = oldTargets.GroupBy(item => item.Value).ToDictionary(group => group.Key, group => group.Min(item => item.Key));
        var authoredDestinations = hunks.SelectMany(hunk => Enumerable.Range(hunk.After, hunk.AfterEnd - hunk.After)).ToHashSet();
        var editEnds = hunks.Select(hunk => hunk.AfterEnd).ToHashSet();
        var requiredLabels = authoredDestinations.Where(operation => after.Code[operation] is { Opcode: Opcode.JMP or Opcode.JPF, Parameter: not null })
            .Select(operation => Word.BranchTarget(operation, after.Code[operation].Parameter!.Value))
            .Where(target => authoredDestinations.Contains(target) || !originalDestinations.ContainsKey(target) && editEnds.Contains(target)).ToHashSet();
        var messages = current?.MessageIds ?? new Dictionary<(string, string), int>();
        var ownedMessages = messages.Where(item => item.Key.Package == package).ToDictionary(item => item.Value, item => item.Key.Text);
        IReadOnlySet<int> messageArguments = ownedMessages.Count == 0 ? new HashSet<int>() : FindSourceMessageArguments(after);
        List<FieldScriptEdit> edits = [];
        foreach (SourceHunk hunk in hunks)
        {
            List<FieldScriptAction> actions = [];
            for (int operation = hunk.After; operation < hunk.AfterEnd; operation++)
            {
                if (calls.TryGetValue(operation, out SourceCall? call))
                {
                    if (operation + call.Count > hunk.AfterEnd || Enumerable.Range(operation + 1, call.Count - 1).Any(requiredLabels.Contains))
                    {
                        throw new InvalidDataException("A relative branch cannot enter the middle of a package actor request.");
                    }
                    actions.Add(call.Action with { Label = requiredLabels.Contains(operation) ? SourceLabel(operation) : null });
                    operation += call.Count - 1;
                }
                else
                {
                    actions.Add(SourceAction(after.Code[operation], operation, originalDestinations, requiredLabels, bindings, package, ownedMessages, messageArguments));
                }
            }
            if (requiredLabels.Contains(hunk.AfterEnd) && !authoredDestinations.Contains(hunk.AfterEnd))
            {
                actions.Add(new FieldScriptAction { Label = SourceLabel(hunk.AfterEnd) });
            }
            FieldScriptEdit edit = new()
            {
                ScriptPointer = hunk.Script,
                Operation = hunk.Before,
                Anchor = hunk.Before == hunk.BeforeEnd ? before.Code[hunk.Before].Encode() : null,
                Expect = before.Code[hunk.Before..hunk.BeforeEnd].Select(word => word.Encode()).ToArray(),
                Actions = actions.AsReadOnly()
            };
            edits.Add(edit);
        }
        var owner = sourceOwner with { Patch = sourceOwner.Patch with { Edits = edits } };
        if (edits.Count > 0)
        {
            FieldScriptMods.Validate(owner);
        }
        foreach (FieldScriptEdit edit in edits)
        {
            ValidateAnchor(before, owner, edit);
        }
        var plan = new PreparedPlan(edits.Select(edit => new ResolvedEdit(owner, edit, package)).ToArray(), messages, [], new Dictionary<int, string>(), bindings?.Bindings ?? [], actors);
        if (!Link(before, plan).AsSpan().SequenceEqual(binary))
        {
            throw new InvalidDataException("Source edit cannot be represented without changing an original script or branch boundary. Use explicit guarded actions for the affected span.");
        }
        return edits.AsReadOnly();
    }

    private static JsmFile DetachSourceActors(JsmFile baseline, JsmFile modified, FieldScriptCompilation? current, ActorPlan actors)
    {
        int existing = baseline.Scripts.Length;
        if (current is null || current.Actors.Count != actors.Additions.Length)
        {
            throw new InvalidDataException("The source's package actors require the matching compiled actor definitions.");
        }
        JsmFile previous = ReadClassic(current.Program);
        if (modified.Scripts.Length <= existing || previous.Scripts.Length != modified.Scripts.Length || !previous.Groups.SequenceEqual(modified.Groups)
            || !previous.Scripts.Skip(existing).Select(pointer => pointer.Callable).SequenceEqual(modified.Scripts.Skip(existing).Select(pointer => pointer.Callable)))
        {
            throw new InvalidDataException("Edit actor identities and named handlers through their package contribution.");
        }
        int start = modified.Scripts[existing].Position;
        int previousStart = previous.Scripts[existing].Position;
        if (!modified.Code.AsSpan(start, modified.End.Position - start).SequenceEqual(previous.Code.AsSpan(previousStart, previous.End.Position - previousStart))
            || !modified.Scripts.Skip(existing).Select(pointer => pointer.Position - start).SequenceEqual(previous.Scripts.Skip(existing).Select(pointer => pointer.Position - previousStart)))
        {
            throw new InvalidDataException("Edit a package actor's handler in the Cutscene or NPC inspector.");
        }
        return modified with
        {
            Groups = modified.Groups[..baseline.Groups.Length],
            Scripts = modified.Scripts[..existing],
            Code = [.. modified.Code[..start], .. modified.Code[modified.End.Position..]],
            End = modified.End with { Position = start }
        };
    }

    private static Dictionary<int, SourceCall> ReadSourceCalls(JsmFile file, ActorPlan actors, string package)
    {
        Dictionary<int, SourceCall> result = [];
        foreach (var (key, destination) in actors.Calls.Where(entry => entry.Key.Package == package))
        {
            for (int pc = 0; pc < file.End.Position; pc++)
            {
                Word word = file.Code[pc];
                if (word is { Opcode: Opcode.GJMP, Parameter: int pointer } && destination.Subroutine && pointer == destination.Pointer)
                {
                    result.Add(pc, new(1, new() { Opcode = "GJMP", Call = new() { Actor = key.Actor, Handler = key.Handler } }));
                }
                else if (pc >= 2 && !destination.Subroutine && word.Opcode is Opcode.REQ or Opcode.REQSW or Opcode.REQEW && word.Parameter == destination.RawObject
                    && file.Code[pc - 1] == new Word(Opcode.PSHN_L, destination.Label) && file.Code[pc - 2] is { Opcode: Opcode.PSHN_L, Parameter: int priority } && priority is >= 0 and <= 7)
                {
                    result.Add(pc - 2, new(3, new() { Opcode = word.Opcode.ToString(), Call = new() { Actor = key.Actor, Handler = key.Handler, Priority = priority } }));
                }
            }
        }
        return result;
    }

    private static List<SourceMatch> FindSourceMatches(Word[] before, Word[] after, int oldStart, int oldEnd, int newStart, int newEnd)
    {
        List<SourceMatch> result = [];
        while (oldStart < oldEnd && newStart < newEnd && EquivalentSourceWord(before[oldStart], after[newStart]))
        {
            result.Add(new(oldStart++, newStart++));
        }
        int suffix = 0;
        while (oldStart + suffix < oldEnd && newStart + suffix < newEnd && EquivalentSourceWord(before[oldEnd - 1 - suffix], after[newEnd - 1 - suffix]))
        {
            suffix++;
        }
        int oldCount = oldEnd - oldStart - suffix;
        int newCount = newEnd - newStart - suffix;
        if (oldCount > 0 && newCount > 0 && (long)oldCount * newCount <= 2_000_000)
        {
            int[,] lengths = new int[oldCount + 1, newCount + 1];
            for (int oldIndex = oldCount - 1; oldIndex >= 0; oldIndex--)
            {
                for (int newIndex = newCount - 1; newIndex >= 0; newIndex--)
                {
                    lengths[oldIndex, newIndex] = EquivalentSourceWord(before[oldStart + oldIndex], after[newStart + newIndex])
                        ? lengths[oldIndex + 1, newIndex + 1] + 1
                        : Math.Max(lengths[oldIndex + 1, newIndex], lengths[oldIndex, newIndex + 1]);
                }
            }
            int oldCursor = 0;
            int newCursor = 0;
            while (oldCursor < oldCount && newCursor < newCount)
            {
                if (EquivalentSourceWord(before[oldStart + oldCursor], after[newStart + newCursor]))
                {
                    result.Add(new(oldStart + oldCursor++, newStart + newCursor++));
                }
                else if (lengths[oldCursor + 1, newCursor] >= lengths[oldCursor, newCursor + 1])
                {
                    oldCursor++;
                }
                else
                {
                    newCursor++;
                }
            }
        }
        for (int index = suffix; index > 0; index--)
        {
            result.Add(new(oldEnd - index, newEnd - index));
        }
        return result;
    }

    private static List<SourceHunk> BuildSourceHunks(JsmFile before, JsmFile after, IReadOnlyList<List<SourceMatch>> matches)
    {
        List<SourceHunk> hunks = [];
        for (int script = 0; script < matches.Count; script++)
        {
            int oldPosition = before.Scripts[script].Position;
            int newPosition = after.Scripts[script].Position;
            foreach (SourceMatch match in matches[script].Append(new SourceMatch(ScriptEnd(before, script), ScriptEnd(after, script))))
            {
                if (oldPosition != match.Before || newPosition != match.After)
                {
                    hunks.Add(new(script, oldPosition, match.Before, newPosition, match.After));
                }
                oldPosition = match.Before + 1;
                newPosition = match.After + 1;
            }
        }
        return hunks;
    }

    private static Dictionary<int, int> BuildSourceTargets(JsmFile before, JsmFile after, IReadOnlyList<List<SourceMatch>> matches, IReadOnlyList<SourceHunk> hunks)
    {
        Dictionary<int, int> targets = matches.SelectMany(match => match).ToDictionary(match => match.Before, match => match.After);
        for (int operation = before.End.Position; operation < before.Code.Length; operation++)
        {
            targets.Add(operation, after.End.Position + operation - before.End.Position);
        }
        foreach (SourceHunk hunk in hunks)
        {
            targets[hunk.Before] = hunk.After;
        }
        return targets;
    }

    private static FieldScriptAction SourceAction(Word word, int operation, IReadOnlyDictionary<int, int> originalDestinations, IReadOnlySet<int> labels, FieldScriptBindingTable? bindings, string package, IReadOnlyDictionary<int, string> ownedMessages, IReadOnlySet<int> messageArguments)
    {
        var action = new FieldScriptAction { Opcode = word.Opcode.ToString(), Parameter = word.Parameter, Label = labels.Contains(operation) ? SourceLabel(operation) : null };
        if (IsPrivateOperand(word))
        {
            FieldScriptBinding binding = (bindings ?? throw new InvalidDataException("Private operands require verified bindings from the current compiled draft.")).At(word.Parameter!.Value);
            if (binding.Package != package)
            {
                throw new InvalidDataException("A source edit cannot address another package's private variable.");
            }
            var reference = new FieldScriptVariableRef(binding.Scope, binding.Name);
            return word.Opcode == Opcode.PSHM_L ? new() { Label = action.Label, Read = reference } : new() { Label = action.Label, Write = reference };
        }
        if (word is { Opcode: Opcode.PSHN_L, Parameter: int message } && messageArguments.Contains(operation) && ownedMessages.TryGetValue(message, out string? key))
        {
            return new() { Label = action.Label, Text = key };
        }
        if (word is { Opcode: Opcode.JMP or Opcode.JPF, Parameter: int displacement })
        {
            int target = Word.BranchTarget(operation, displacement);
            string label = labels.Contains(target) ? SourceLabel(target) : originalDestinations.TryGetValue(target, out int original)
                ? "@" + original.ToString(CultureInfo.InvariantCulture)
                : throw new InvalidDataException($"Edited branch at {operation} has no addressable target.");
            return action with { Parameter = null, Target = label, BranchHighByte = NoncanonicalHighByte(displacement) };
        }
        if (word.Opcode == Opcode.GJMP)
        {
            return action with { Parameter = null, Target = "@" + word.Parameter?.ToString(CultureInfo.InvariantCulture) };
        }
        return action;
    }

    private static IReadOnlySet<int> FindSourceMessageArguments(JsmFile file)
    {
        HashSet<int> result = [];
        for (int script = 0; script < file.Scripts.Length; script++)
        {
            int start = file.Scripts[script].Position;
            for (int operation = start + 1; operation < ScriptEnd(file, script); operation++)
            {
                int afterMessage = file.Code[operation].Opcode switch
                {
                    Opcode.MES or Opcode.MESW => 0,
                    Opcode.AMES or Opcode.AMESW or Opcode.RAMESW => 2,
                    Opcode.ASK => 4,
                    Opcode.AASK => 6,
                    _ => -1
                };
                if (afterMessage < 0)
                {
                    continue;
                }
                int position = operation - 1;
                int needed = afterMessage;
                while (needed > 0 && position > start)
                {
                    Word expression = file.Code[position--];
                    if (expression is { Opcode: Opcode.CAL, Parameter: int calculation } && Operations.CalculationArity(calculation) > 0)
                    {
                        needed += Operations.CalculationArity(calculation) - 1;
                    }
                    else if (expression.Opcode is Opcode.PSHN_L or Opcode.PSHAC || Operations.Read(expression.Opcode) is not null)
                    {
                        needed--;
                    }
                    else
                    {
                        break;
                    }
                }
                if (needed == 0 && position > start && file.Code[position].Opcode == Opcode.PSHN_L)
                {
                    result.Add(position);
                }
            }
        }
        return result;
    }

    private static int ScriptEnd(JsmFile program, int index) => index + 1 < program.Scripts.Length ? program.Scripts[index + 1].Position : program.End.Position;

    private static bool EquivalentSourceWord(Word left, Word right) => left == right || left.Opcode == right.Opcode && left.Opcode is Opcode.JMP or Opcode.JPF
        && left.Parameter is int leftValue && right.Parameter is int rightValue && NoncanonicalHighByte(leftValue) == NoncanonicalHighByte(rightValue);

    private static string SourceLabel(int operation) => "source_" + operation.ToString(CultureInfo.InvariantCulture);
}
