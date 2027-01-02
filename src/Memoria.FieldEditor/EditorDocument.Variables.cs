using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorDocument
{
    private FieldScriptPatch WithDeclaration(FieldScriptVariableDeclaration declaration)
    {
        List<FieldScriptVariableDeclaration> variables = Patch.Variables.ToList();
        int index = variables.FindIndex(item => item.Scope == declaration.Scope && item.Name == declaration.Name);
        if (index < 0)
        {
            variables.Add(declaration);
        }
        else
        {
            variables[index] = declaration;
        }
        return Patch with { Variables = variables };
    }

    public void DeclareShared(FieldScriptVariableDeclaration declaration, IEnumerable<EditorDocument> others)
    {
        if (declaration.Scope != FieldScriptVariableScope.Global)
        {
            throw new ArgumentException("Only a world variable can be shared across fields.", nameof(declaration));
        }
        declaration.ValidateStates();
        Dictionary<EditorDocument, FieldScriptPatch> updates = new() { [this] = WithDeclaration(declaration) };
        foreach (EditorDocument document in others)
        {
            FieldScriptVariableDeclaration? previous = document.Patch.Variables.FirstOrDefault(item => item.Scope == declaration.Scope && item.Name == declaration.Name);
            if (document.Mod != Mod || previous is null || document == this)
            {
                throw new InvalidDataException("The selected fields must declare the same world variable in one package.");
            }
            updates.Add(document, document.WithDeclaration(previous with { Initial = declaration.Initial }));
        }
        HistoryStep step = new();
        foreach (EditorDocument document in updates.Keys)
        {
            step.Before.Add(document, document.Snapshot());
        }
        PushUndo(step);
        foreach ((EditorDocument document, FieldScriptPatch patch) in updates)
        {
            document.Patch = patch;
        }
    }

    private HashSet<string> ChangedWorldVariables()
    {
        HashSet<(string Name, int Initial)> changes = Values(savedVariables).ToHashSet();
        changes.SymmetricExceptWith(Values(Patch.Variables));
        return changes.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);

        static IEnumerable<(string Name, int Initial)> Values(IEnumerable<FieldScriptVariableDeclaration> variables)
        {
            return variables.Where(item => item.Scope == FieldScriptVariableScope.Global).Select(item => (item.Name, item.Initial));
        }
    }

    // Follow pending declarations transitively, including fields added or removed after the shared edit.
    public static EditorDocument[] FieldsToSave(EditorDocument selected, IEnumerable<EditorDocument> drafts)
    {
        HashSet<EditorDocument> fields = [selected];
        HashSet<string> names = selected.ChangedWorldVariables();
        if (names.Count == 0)
        {
            return [selected];
        }
        Dictionary<EditorDocument, HashSet<string>> changes = drafts.Where(document => document != selected).ToDictionary(document => document, document => document.ChangedWorldVariables());
        while (changes.FirstOrDefault(item => names.Overlaps(item.Value)) is { Key: { } participant, Value: var pending })
        {
            fields.Add(participant);
            names.UnionWith(pending);
            changes.Remove(participant);
            foreach (EditorDocument peer in participant.linkedDocuments)
            {
                if (!fields.Contains(peer) && !changes.ContainsKey(peer))
                {
                    changes.Add(peer, peer.ChangedWorldVariables());
                }
            }
        }
        return fields.ToArray();
    }
}
