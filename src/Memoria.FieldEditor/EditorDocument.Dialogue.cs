using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed record EditorDialogueImpact(string Key, IReadOnlyList<string> RemainingUses);

internal sealed record EditorDialogueUse(string Key, string Source, string SceneSource, EditorSceneCommand Command, FieldScriptEdit? Edit, int? Variant, FieldScriptActor? Actor, FieldScriptActorHandler? Handler)
{
    public (int Start, int End) CommandRange(string source)
    {
        if (source == SceneSource)
        {
            return (Command.Start, Command.End);
        }
        // Text boxes may normalize line endings. Resolve the same physical line in the displayed buffer.
        EditorSceneCommand? command = EditorSceneSyntax.Read(source).Commands.FirstOrDefault(item => item.Line == Command.Line);
        if (command is not null && command.Words.SequenceEqual(Command.Words))
        {
            return (command.Start, command.End);
        }
        throw new InvalidDataException($"Cannot locate {Source} in the command list.");
    }
}

internal sealed partial class EditorDocument
{
    public static ILookup<string, string> DialogueUses(FieldScriptPatch patch)
    {
        return DialogueTargets(patch).ToLookup(item => item.Key, item => item.Source, StringComparer.Ordinal);
    }

    public bool CanEditUse(EditorDialogueUse use) => HasCurrentVariant && (use.Actor is not null || use.Variant == ActiveVariant);

    public static IReadOnlyList<EditorDialogueUse> DialogueTargets(FieldScriptPatch patch)
    {
        List<EditorDialogueUse> references = [];
        AddScripts(patch.Edits, string.Join("/", patch.Languages), null);
        for (int index = 0; index < patch.Variants.Count; index++)
        {
            FieldScriptVariant variant = patch.Variants[index];
            AddScripts(variant.Edits, $"#{index + 1} {string.Join("/", variant.Languages)}", index);
        }
        foreach (FieldScriptActor actor in patch.Actors)
        {
            foreach (FieldScriptActorHandler handler in actor.Handlers)
            {
                AddActions(handler.Actions, $"NPC {actor.Name}/{handler.Name}", null, null, actor, handler);
            }
        }
        return references;

        void AddScripts(IEnumerable<FieldScriptEdit> edits, string profile, int? variant)
        {
            foreach (FieldScriptEdit edit in edits)
            {
                AddActions(edit.Actions, $"{profile} {edit.ScriptPointer}:{edit.Operation} {edit.Title}".Trim(), edit, variant, null, null);
            }
        }

        void AddActions(IReadOnlyList<FieldScriptAction> actions, string source, FieldScriptEdit? edit, int? variant, FieldScriptActor? actor, FieldScriptActorHandler? handler)
        {
            if (!actions.Any(action => action.Text is not null))
            {
                return;
            }
            EditorSceneSyntax syntax = EditorSceneSyntax.ForActions(actions, edit?.AuthoringSource ?? handler?.AuthoringSource);
            foreach (var (command, action) in syntax.LocatedActions())
            {
                if (action.Text is { } key)
                {
                    references.Add(new(key, $"{source} [{command.Line + 1}]", syntax.Source, command, edit, variant, actor, handler));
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
