using System.Text.Json;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed record EditorVariableReference(string Field, string Location, bool Write);

internal sealed record EditorQuest(FieldScriptPatch Patch, IReadOnlyList<FieldActorPatch> Presentation)
{
    public static IEnumerable<EditorQuest> ReadPackage(EditorMod? package, IEnumerable<EditorDocument> drafts)
    {
        HashSet<string> opened = new(StringComparer.OrdinalIgnoreCase);
        foreach (EditorDocument draft in drafts)
        {
            if (opened.Add(draft.Field.Name))
            {
                yield return new(draft.Patch, draft.Presentation.Actors);
            }
        }
        if (package is null)
        {
            yield break;
        }
        foreach (string file in UnopenedFiles("field-scripts"))
        {
            using FileStream stream = File.OpenRead(file);
            FieldScriptPatch patch = JsonSerializer.Deserialize<FieldScriptPatch>(stream, FieldScriptMods.JsonOptions) ?? throw new InvalidDataException($"Empty field script: {file}");
            yield return new(patch, new EditorPresentationDocument(patch.FieldId, patch.FieldName, package).Actors);
        }
        // A world variable can also drive an appearance on a field without a script contribution.
        foreach (string file in UnopenedFiles("fields"))
        {
            using FileStream stream = File.OpenRead(file);
            FieldScenePatch scene = JsonSerializer.Deserialize<FieldScenePatch>(stream, FieldScriptMods.JsonOptions) ?? throw new InvalidDataException($"Empty field presentation: {file}");
            yield return new(new() { SchemaVersion = 1, FieldId = scene.FieldId, FieldName = scene.FieldName }, scene.Actors);
        }

        IEnumerable<string> UnopenedFiles(string directory)
        {
            string root = Path.Combine(package.Directory, directory);
            if (!Directory.Exists(root))
            {
                yield break;
            }
            EditorFile.RequireRegularDirectory(root);
            foreach (string file in Directory.EnumerateFiles(root, "*.json").Order(StringComparer.Ordinal))
            {
                if (opened.Add(Path.GetFileNameWithoutExtension(file)))
                {
                    EditorFile.RequireRegularFile(file);
                    yield return file;
                }
            }
        }
    }

    public static (string Field, FieldScriptVariableDeclaration Variable)[] WorldDeclarations(IEnumerable<EditorQuest> package, string name)
    {
        return (from field in package
                from variable in field.Patch.Variables
                where variable.Scope == FieldScriptVariableScope.Global && variable.Name == name
                select (field.Patch.FieldName, variable)).ToArray();
    }

    public IEnumerable<EditorVariableReference> References(FieldScriptVariableDeclaration declaration)
    {
        FieldScriptVariableRef variable = new(declaration.Scope, declaration.Name);
        foreach (FieldScriptEdit edit in Patch.Edits)
        {
            foreach (EditorVariableReference item in EditReferences(edit, ""))
            {
                yield return item;
            }
        }
        for (int i = 0; i < Patch.Variants.Count; i++)
        {
            FieldScriptVariant variant = Patch.Variants[i];
            foreach (FieldScriptEdit edit in variant.Edits)
            {
                foreach (EditorVariableReference item in EditReferences(edit, $"v{i + 1} {string.Join("/", variant.Languages)} · "))
                {
                    yield return item;
                }
            }
        }
        foreach (FieldScriptActor actor in Patch.Actors)
        {
            if (declaration.Scope == FieldScriptVariableScope.Global && actor.Visibility?.Variable == variable.Name)
            {
                yield return new(Patch.FieldName, $"{actor.Name} · visibility", false);
            }
            foreach (var handler in actor.Handlers)
            {
                foreach (EditorVariableReference item in Actions(handler.Actions, $"{actor.Name}.{handler.Name}"))
                {
                    yield return item;
                }
            }
        }
        if (declaration.Scope == FieldScriptVariableScope.Global)
        {
            foreach (FieldActorPatch actor in Presentation.Where(item => item.WhenVariable?.Name == variable.Name))
            {
                yield return new(Patch.FieldName, $"#{actor.ObjectId} · presentation", false);
            }
        }

        IEnumerable<EditorVariableReference> EditReferences(FieldScriptEdit edit, string version)
        {
            return Actions(edit.Actions, $"{version}{edit.Title} #{edit.ScriptPointer} @{edit.Operation}");
        }

        IEnumerable<EditorVariableReference> Actions(IReadOnlyList<FieldScriptAction> actions, string owner)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i].Read == variable || actions[i].Write == variable)
                {
                    yield return new(Patch.FieldName, $"{owner} · {i + 1}", actions[i].Write == variable);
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
