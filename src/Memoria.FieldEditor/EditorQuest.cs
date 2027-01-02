using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed record EditorVariableReference(string Field, string Location, bool Write);

internal sealed class EditorQuest(FieldScriptPatch patch, IReadOnlyList<FieldActorPatch> presentation)
{
    public FieldScriptPatch Patch { get; } = patch;
    private readonly Dictionary<FieldScriptVariableRef, List<EditorVariableReference>> references = IndexReferences(patch, presentation);

    public static (string Field, FieldScriptVariableDeclaration Variable)[] WorldDeclarations(IEnumerable<EditorQuest> package, string name)
    {
        return (from field in package
                from variable in field.Patch.Variables
                where variable.Scope == FieldScriptVariableScope.Global && variable.Name == name
                select (field.Patch.FieldName, variable)).ToArray();
    }

    public IReadOnlyList<EditorVariableReference> References(FieldScriptVariableDeclaration declaration)
    {
        return references.TryGetValue(new(declaration.Scope, declaration.Name), out var sites) ? sites : [];
    }

    private static Dictionary<FieldScriptVariableRef, List<EditorVariableReference>> IndexReferences(FieldScriptPatch patch, IReadOnlyList<FieldActorPatch> presentation)
    {
        Dictionary<FieldScriptVariableRef, List<EditorVariableReference>> result = [];
        foreach (FieldScriptEdit edit in patch.Edits)
        {
            EditReferences(edit, "");
        }
        for (int i = 0; i < patch.Variants.Count; i++)
        {
            FieldScriptVariant variant = patch.Variants[i];
            foreach (FieldScriptEdit edit in variant.Edits)
            {
                EditReferences(edit, $"v{i + 1} {string.Join("/", variant.Languages)} · ");
            }
        }
        foreach (FieldScriptActor actor in patch.Actors)
        {
            if (actor.Visibility?.Variable is { } name)
            {
                Add(new(FieldScriptVariableScope.Global, name), $"{actor.Name} · visibility", false);
            }
            foreach (var handler in actor.Handlers)
            {
                Actions(handler.Actions, handler.AuthoringSource, $"{actor.Name}.{handler.Name}");
            }
        }
        foreach (FieldActorPatch actor in presentation)
        {
            if (actor.WhenVariable is { } condition)
            {
                Add(new(FieldScriptVariableScope.Global, condition.Name), $"#{actor.ObjectId} · presentation", false);
            }
        }
        return result;

        void Add(FieldScriptVariableRef variable, string location, bool write)
        {
            if (!result.TryGetValue(variable, out var sites))
            {
                result.Add(variable, sites = []);
            }
            sites.Add(new(patch.FieldName, location, write));
        }

        void EditReferences(FieldScriptEdit edit, string version)
        {
            Actions(edit.Actions, edit.AuthoringSource, $"{version}{edit.Title} #{edit.ScriptPointer} @{edit.Operation}");
        }

        void Actions(IReadOnlyList<FieldScriptAction> actions, string? authoringSource, string owner)
        {
            if (!actions.Any(action => action.Read is not null || action.Write is not null))
            {
                return;
            }
            EditorSceneSyntax syntax = EditorSceneSyntax.ForActions(actions, authoringSource);
            foreach (var (command, action) in syntax.LocatedActions())
            {
                if (action.Read is { } read)
                {
                    Add(read, $"{owner} · {command.Line + 1}", false);
                }
                if (action.Write is { } write)
                {
                    Add(write, $"{owner} · {command.Line + 1}", true);
                }
            }
        }
    }

    public static string Assignment(FieldScriptVariableDeclaration variable, int value) => $"set {Operand(variable)} {value}";

    public static string Condition(FieldScriptVariableDeclaration variable, string comparison, int value, string whenTrue, string otherwise)
    {
        string prefix = Prefix("state");
        return Lines($"if-variable {Operand(variable)} {comparison} {value} {prefix}_else", whenTrue, $"jump {prefix}_done", $"label {prefix}_else", otherwise, $"label {prefix}_done");
    }

    public static string Battle(int formation, int flags, string victory, string defeat, string escape)
    {
        if (formation is < 0 or >= 1024 || flags is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException("Invalid formation or battle flags.");
        }
        string start = $"battle {formation} {flags}";
        if (string.IsNullOrWhiteSpace(victory) && string.IsNullOrWhiteSpace(defeat) && string.IsNullOrWhiteSpace(escape))
        {
            return start;
        }
        string prefix = Prefix("battle");
        // A suppressed BATTLE leaves the previous result intact. Never pay out for an earlier victory.
        return Lines($"if-memory byte 104 bit-clear 32 {prefix}_done", start, "native BATTLERESULT",
            $"if-result eq 4 {prefix}_defeat", victory, $"jump {prefix}_done",
            $"label {prefix}_defeat", $"if-result eq 1 {prefix}_escape", defeat, $"jump {prefix}_done",
            $"label {prefix}_escape", $"if-result eq 2 {prefix}_done", escape, $"label {prefix}_done");
    }

    public static string Card(int card, FieldScriptVariableDeclaration? receipt, string success, string failure)
    {
        string give = $"give-card {card}";
        if (receipt is null && string.IsNullOrWhiteSpace(success) && string.IsNullOrWhiteSpace(failure))
        {
            return give;
        }
        if (receipt is not null && (receipt.Scope != FieldScriptVariableScope.Global || receipt.Initial != 0))
        {
            throw new InvalidDataException("A one-time reward requires a world flag initially set to zero.");
        }
        string prefix = Prefix("card");
        return Lines(receipt is null ? "" : $"if-variable {Operand(receipt)} eq 0 {prefix}_done",
            give, $"if-result eq 0 {prefix}_failed", receipt is null ? "" : Assignment(receipt, 1),
            success, $"jump {prefix}_done", $"label {prefix}_failed", failure, $"label {prefix}_done");
    }

    private static string Operand(FieldScriptVariableDeclaration variable) => $"{(variable.Scope == FieldScriptVariableScope.Global ? "global" : "field")} {variable.Name}";

    private static string Prefix(string stem) => $"{stem}_{Guid.NewGuid():N}";

    private static string Lines(params string[] lines) => string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.TrimEnd()));
}
