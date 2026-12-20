using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed record EditorDialogueImpact(string Key, IReadOnlyList<string> RemainingUses);

internal sealed partial class EditorDocument
{
    public static ILookup<string, string> DialogueUses(FieldScriptPatch patch)
    {
        List<(string Key, string Source)> references = [];
        AddScripts(patch.Edits, string.Join("/", patch.Languages));
        for (int index = 0; index < patch.Variants.Count; index++)
        {
            FieldScriptVariant variant = patch.Variants[index];
            AddScripts(variant.Edits, $"#{index + 1} {string.Join("/", variant.Languages)}");
        }
        foreach (FieldScriptActor actor in patch.Actors)
        {
            foreach (FieldScriptActorHandler handler in actor.Handlers)
            {
                AddActions(handler.Actions, $"NPC {actor.Name}/{handler.Name}");
            }
        }
        return references.ToLookup(item => item.Key, item => item.Source, StringComparer.Ordinal);

        void AddScripts(IEnumerable<FieldScriptEdit> edits, string profile)
        {
            foreach (FieldScriptEdit edit in edits)
            {
                AddActions(edit.Actions, $"{profile} {edit.ScriptPointer}:{edit.Operation} {edit.Title}".Trim());
            }
        }

        void AddActions(IReadOnlyList<FieldScriptAction> actions, string source)
        {
            for (int index = 0; index < actions.Count; index++)
            {
                if (actions[index].Text is { } key)
                {
                    references.Add((key, $"{source} [{index + 1}]"));
                }
            }
        }
    }

    public void RemoveDialogue(string key)
    {
        string[] uses = DialogueUses(Patch)[key].ToArray();
        if (uses.Length > 0)
        {
            throw new InvalidDataException($"'{key}' is still used by {string.Join(", ", uses)}.");
        }
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        if (dialogue.Remove(key))
        {
            Change(AfterRemoval(Patch with { Dialogue = dialogue }));
        }
    }

    private static FieldScriptPatch AfterRemoval(FieldScriptPatch candidate)
    {
        if (candidate.Variants.Count == 0 || candidate.Variants.Any(variant => variant.Edits.Count > 0) || HasContent(candidate with { Variants = [] }))
        {
            return candidate;
        }
        return candidate with { Variants = [] };
    }

    public IReadOnlyList<EditorDialogueImpact> PreviewRemoval(EditorChange change) => DialogueImpact(WithoutChange(change), change.Edits.SelectMany(edit => edit.Actions));

    public IReadOnlyList<EditorDialogueImpact> PreviewNpcRemoval(string name) => DialogueImpact(WithoutNpc(name), NpcActions(name));

    private FieldScriptPatch WithoutChange(EditorChange change)
    {
        HashSet<FieldScriptEdit> removed = change.Edits.ToHashSet();
        return WithEdits(ActiveEdits.Where(edit => !removed.Contains(edit)).ToArray());
    }

    private FieldScriptPatch WithoutNpc(string name) => Patch with { Actors = Npcs.Where(actor => actor.Name != name).ToArray() };

    private IEnumerable<FieldScriptAction> NpcActions(string name) => Npcs.Where(actor => actor.Name == name).SelectMany(actor => actor.Handlers).SelectMany(handler => handler.Actions);

    private static IReadOnlyList<EditorDialogueImpact> DialogueImpact(FieldScriptPatch candidate, IEnumerable<FieldScriptAction> actions)
    {
        ILookup<string, string> uses = DialogueUses(candidate);
        return actions.Select(action => action.Text).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(key => new EditorDialogueImpact(key, uses[key].ToArray())).ToArray();
    }

    private static FieldScriptPatch RemoveOrphans(FieldScriptPatch candidate, IEnumerable<FieldScriptAction> actions)
    {
        Dictionary<string, Dictionary<string, string>> dialogue = new(candidate.Dialogue, StringComparer.Ordinal);
        foreach (EditorDialogueImpact entry in DialogueImpact(candidate, actions))
        {
            if (entry.RemainingUses.Count == 0)
            {
                dialogue.Remove(entry.Key);
            }
        }
        return candidate with { Dialogue = dialogue };
    }
}
