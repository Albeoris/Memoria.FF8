using EvilForest.FF8;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed record EditorSourceTarget(int Script, int Operation, FieldScriptEdit? Edit = null, int? Line = null);

internal sealed class EditorSourceMap
{
    private readonly string code;
    private readonly Dictionary<FieldScriptEdit, EditorSceneSyntax> authoredScenes = [];
    private readonly Dictionary<int, string> actorScripts = [];
    private readonly IReadOnlyList<FieldSourceLocation> locations;
    private readonly IReadOnlyList<FieldEditLocation> changes;
    private readonly IReadOnlyList<FieldScriptInstruction> instructions;

    private EditorSourceMap(string code, byte[] program, IReadOnlyList<FieldEditLocation> changes)
    {
        this.code = code;
        this.changes = changes;
        locations = FieldScriptSource.ReadLocations(code);
        instructions = FieldScriptCompiler.ReadInstructions(program);
    }

    public static EditorSourceMap Read(EditorDocument document, bool original, out string code)
    {
        code = document.Source(original, out FieldScriptCompilation? compilation);
        EditorSourceMap map = new(code, compilation?.Program ?? document.Field.Program, compilation?.EditLocations ?? []);
        if (compilation is not null)
        {
            foreach (var actor in compilation.Actors)
            {
                foreach (var body in actor.Handlers)
                {
                    map.actorScripts[body.ScriptPointer] = actor.Name;
                }
            }
        }
        return map;
    }

    public string? ActorName(int script) => actorScripts.GetValueOrDefault(script);

    public int? ActorOffset(string name)
    {
        foreach (FieldScriptInstruction instruction in instructions)
        {
            if (ActorName(instruction.ScriptPointer) == name)
            {
                return locations.Where(location => location.FirstOperation == instruction.Operation).Select(location => (int?)location.Start).FirstOrDefault();
            }
        }
        return null;
    }

    public int? Offset(int operation, bool authored = false, int? line = null)
    {
        int effective = operation;
        foreach (FieldEditLocation change in changes)
        {
            int relative = operation - change.Edit.Operation;
            if (relative < 0)
            {
                break;
            }
            if (relative == 0 && authored || relative < change.Edit.Expect.Count)
            {
                if (change.Start == change.End)
                {
                    return null;
                }
                effective = change.Start + Math.Min(relative, change.End - change.Start - 1);
                if (line is int selectedLine && Scene(change.Edit).Commands.FirstOrDefault(command => command.Line >= selectedLine) is { } selected && selected.FirstAction < change.ActionStarts.Count)
                {
                    effective = change.ActionStarts[selected.FirstAction];
                }
                break;
            }
            effective = change.End + relative - change.Edit.Expect.Count;
        }
        foreach (FieldSourceLocation location in locations)
        {
            if (effective >= location.FirstOperation && effective < location.EndOperation)
            {
                return location.Start;
            }
        }
        return null;
    }

    public EditorSourceTarget? Target(int caret, string? appliedSource = null)
    {
        // Re-exporting the applied program normalizes comments and layout. The caret still refers to the submitted source.
        string source = appliedSource ?? code;
        IReadOnlyList<FieldSourceLocation> spans = appliedSource is null ? locations : FieldScriptSource.ReadLocations(source);
        caret = Math.Clamp(caret, 0, source.Length);
        int start = source.AsSpan(0, caret).LastIndexOf('\n') + 1;
        int end = source.IndexOf('\n', caret);
        end = end < 0 ? source.Length : end;
        // A message hint belongs to the command immediately below it.
        if (source.AsSpan(start, end - start).TrimStart().StartsWith("//") && end < source.Length)
        {
            start = end + 1;
            end = source.IndexOf('\n', start);
            end = end < 0 ? source.Length : end;
        }
        FieldSourceLocation? hit = null;
        foreach (FieldSourceLocation location in spans)
        {
            if (location.Start <= end && location.End >= start && location.FirstOperation < instructions.Count)
            {
                hit ??= location;
                if (location.Start <= caret && caret < location.End && location.Start >= start)
                {
                    hit = location;
                    break;
                }
            }
        }
        if (hit is not { } found)
        {
            return null;
        }
        int first = found.FirstOperation;
        int script = instructions[first].ScriptPointer;
        int effective = source.AsSpan(found.Start, found.End - found.Start).Contains('\n') ? first : Math.Max(first, found.EndOperation - 1);
        int original = effective;
        foreach (FieldEditLocation change in changes)
        {
            if (change.Start > effective)
            {
                break;
            }
            if (effective < change.End)
            {
                int? line = change.Edit.Title is null ? null : AuthoredLine(change, effective);
                return new(script, change.Edit.Operation, change.Edit, line);
            }
            original = change.Edit.Operation + change.Edit.Expect.Count + effective - change.End;
        }
        return new(script, original);
    }

    private int? AuthoredLine(FieldEditLocation change, int operation)
    {
        foreach (EditorSceneCommand command in Scene(change.Edit).Commands)
        {
            int end = command.FirstAction + command.ActionCount;
            if (end >= change.ActionStarts.Count || change.ActionStarts[end] > operation)
            {
                return command.Line;
            }
        }
        return null;
    }

    private EditorSceneSyntax Scene(FieldScriptEdit edit)
    {
        if (!authoredScenes.TryGetValue(edit, out EditorSceneSyntax? syntax))
        {
            syntax = EditorSceneSyntax.ForActions(edit.Actions, edit.AuthoringSource);
            authoredScenes.Add(edit, syntax);
        }
        return syntax;
    }
}
