using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorDocument
{
    public IReadOnlyList<FieldScriptActor> Npcs => Patch.Actors;

    public bool HasCurrentVariant => Patch.Variants.Count != 0 ? ActiveVariant is not null : MatchesBase(Patch);

    public IEnumerable<FieldScriptActor> SceneNpcs(EditorScene scene, IReadOnlySet<EditorHandler> participantRoles, IReadOnlySet<int>? entryPath)
    {
        int lastEntryOperation = scene.Exits.Count > 0 ? scene.Exits.Max() : int.MaxValue;
        var scripts = participantRoles.Select(role => role.Pointer.Index).ToHashSet();
        var acts = ActiveEdits.Where(edit => scripts.Contains(edit.ScriptPointer) || edit.ScriptPointer == scene.Entry.Pointer.Index
            && edit.Operation >= scene.Start && edit.Operation <= lastEntryOperation && (entryPath is null || entryPath.Contains(edit.Operation))).SelectMany(edit => edit.Actions);
        Queue<FieldScriptCall> requests = new(ActorRequests(acts));
        HashSet<(string Actor, string Handler)> visited = [];
        Dictionary<string, FieldScriptActor> actors = Npcs.ToDictionary(actor => actor.Name, StringComparer.Ordinal);
        HashSet<string> participating = new(StringComparer.Ordinal);
        while (requests.TryDequeue(out FieldScriptCall? request))
        {
            if (request.Actor is not { } name || request.Handler is not { } handler || !visited.Add((name, handler)) || !actors.TryGetValue(name, out FieldScriptActor? actor))
            {
                continue;
            }
            participating.Add(name);
            if (actor.Handlers.FirstOrDefault(body => body.Name == handler) is { } called)
            {
                foreach (FieldScriptCall next in ActorRequests(called.Actions))
                {
                    requests.Enqueue(next);
                }
            }
        }
        return Npcs.Where(actor => participating.Contains(actor.Name));

        static IEnumerable<FieldScriptCall> ActorRequests(IEnumerable<FieldScriptAction> actions) => actions.Select(action => action.Call).OfType<FieldScriptCall>().Where(call => call.Actor is not null);
    }

    public IReadOnlyList<FieldScriptEdit> PrepareVariant(EditorDocument previous)
    {
        if (HasCurrentVariant)
        {
            return [];
        }
        return previous.ActiveEdits.Select(edit => Field.Reanchor(previous.Field, edit)).ToArray();
    }

    public void SetVariant(IReadOnlyList<FieldScriptEdit> edits)
    {
        FieldScriptPatch candidate = WithEdits(edits);
        _ = Compile(candidate);
        Change(candidate);
    }

    public void SetEpisode(EditorHandler owner, int operation, int replacedWords, string title, IReadOnlyList<FieldScriptAction> actions, FieldScriptEdit? previous = null, string? authoringSource = null)
    {
        if (actions.Count == 0 || string.IsNullOrWhiteSpace(title))
        {
            throw new InvalidDataException("Supply a scene name and at least one action.");
        }
        if (!Field.IsAuthoringSpan(owner, operation, replacedWords))
        {
            throw new InvalidDataException("The edit must stay inside the selected script and preserve its entry label.");
        }
        FieldScriptEdit edit = replacedWords == 0 ? Field.Insert(owner.Pointer.Index, operation, actions) : Field.Replace(owner.Pointer.Index, operation, replacedWords, actions);
        FieldScriptPatch candidate = WithEdits(ActiveEdits.Where(item => item != previous).Append(edit with { Title = title.Trim(), AuthoringSource = authoringSource }).OrderBy(item => item.Operation).ToArray());
        _ = Compile(candidate);
        Change(candidate);
    }

    public void SetDialogueBank(string key, IReadOnlyDictionary<string, string> translations, string? copyForNpc = null)
    {
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        FieldScriptActor? actor = null;
        if (copyForNpc is not null)
        {
            actor = Npcs.Single(item => item.Name == copyForNpc);
            if (QuickTalk(actor)?.Key != key)
            {
                throw new InvalidDataException("The selected NPC no longer uses this reply.");
            }
            key = NewTalkKey(actor);
            actor = ReplaceTalkKey(actor, key);
        }
        dialogue[key] = translations.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => End(pair.Value), StringComparer.OrdinalIgnoreCase);
        if (dialogue[key].Count == 0)
        {
            throw new InvalidDataException("Enter at least one translation for the text key.");
        }
        FieldScriptPatch candidate = Patch with { Dialogue = dialogue };
        if (actor is not null)
        {
            CommitNpc(actor, candidate);
            return;
        }
        _ = Compile(HasCurrentVariant ? candidate : candidate with { BaseProgramSha256 = Field.Hash, Languages = [], Edits = [], Variants = [], Actors = [] });
        Change(candidate);
    }

    public void SetNpc(FieldScriptActor actor)
    {
        CommitNpc(actor, Patch);
    }

    private void CommitNpc(FieldScriptActor actor, FieldScriptPatch patch)
    {
        FieldScriptActor[] actors = patch.Actors.Where(item => item.Name != actor.Name).Append(actor).OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
        FieldScriptPatch candidate = patch with { Actors = actors };
        _ = Compile(candidate);
        Change(candidate);
    }

    public (string? Key, string Text)? QuickTalk(FieldScriptActor actor)
    {
        FieldScriptActorHandler? talk = actor.Handlers.SingleOrDefault(item => item.Event == FieldScriptActorEvent.Talk);
        if (talk is null)
        {
            return (null, "");
        }
        if (talk.Actions is not [{ Opcode: "PSHN_L", Parameter: int window }, { Text: string key }, { Opcode: "PSHN_L", Parameter: int x }, { Opcode: "PSHN_L", Parameter: int y }, { Opcode: "AMESW" }]
            || !talk.Actions.SequenceEqual(EditorSceneActions.Parse(FormattableString.Invariant($"say {key} {window} {x} {y}")))
            || !Patch.Dialogue.TryGetValue(key, out Dictionary<string, string>? translations))
        {
            return null;
        }
        return (key, WithoutEnd(translations.GetValueOrDefault(TalkLanguage(translations)) ?? "").Replace("{Line}", "\n", StringComparison.Ordinal));
    }

    private string TalkLanguage(Dictionary<string, string>? translations)
    {
        return Field.Language == "jp" && translations?.ContainsKey("jp") != true ? "ja" : Field.Language;
    }

    private string NewTalkKey(FieldScriptActor actor)
    {
        string stem = actor.Name[..Math.Min(actor.Name.Length, 68)] + "-talk";
        string key = stem;
        for (int suffix = 2; Patch.Dialogue.ContainsKey(key); suffix++)
        {
            key = FormattableString.Invariant($"{stem}-{suffix}");
        }
        return key;
    }

    private static FieldScriptActor ReplaceTalkKey(FieldScriptActor actor, string key)
    {
        FieldScriptActorHandler talk = actor.Handlers.Single(item => item.Event == FieldScriptActorEvent.Talk);
        IReadOnlyList<FieldScriptAction> actions = talk.Actions;
        string source = FormattableString.Invariant($"say {key} {actions[0].Parameter} {actions[2].Parameter} {actions[3].Parameter}");
        FieldScriptActorHandler updated = talk with { Actions = EditorSceneActions.Parse(source), AuthoringSource = source };
        return actor with { Handlers = actor.Handlers.Select(item => item == talk ? updated : item).ToArray() };
    }

    public void SetQuickTalk(string actorName, string line, bool? copyForNpc = null)
    {
        FieldScriptActor actor = Npcs.Single(item => item.Name == actorName);
        if (QuickTalk(actor) is not { } current || string.IsNullOrWhiteSpace(line))
        {
            throw new InvalidDataException("A quick reply needs text and a single dialogue action.");
        }
        string? key = current.Key;
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        if (key is null)
        {
            key = NewTalkKey(actor);
            string name = "talk";
            for (int suffix = 2; actor.Handlers.Any(handler => handler.Name == name); suffix++)
            {
                name = FormattableString.Invariant($"talk_{suffix}");
            }
            string source = $"say {key}";
            FieldScriptActorHandler talk = new() { Name = name, Event = FieldScriptActorEvent.Talk, Actions = EditorSceneActions.Parse(source), AuthoringSource = source };
            actor = actor with { Handlers = [.. actor.Handlers, talk] };
        }
        else if (copyForNpc == true)
        {
            string original = key;
            key = NewTalkKey(actor);
            actor = ReplaceTalkKey(actor, key);
            dialogue.Add(key, new(dialogue[original], StringComparer.OrdinalIgnoreCase));
        }
        else if (copyForNpc is null && DialogueUses(Patch)[key].Skip(1).Any())
        {
            throw new InvalidDataException("Choose whether to change the shared reply or copy it for this NPC.");
        }
        SetText(dialogue, key, TalkLanguage(dialogue.GetValueOrDefault(key)), End(line.ReplaceLineEndings("{Line}")));
        CommitNpc(actor, Patch with { Dialogue = dialogue });
    }

    public void SetNpcHandler(string actorName, FieldScriptActorHandler body)
    {
        FieldScriptActor actor = Patch.Actors.Single(item => item.Name == actorName);
        SetNpc(actor with { Handlers = actor.Handlers.Where(item => item.Name != body.Name && (body.Event is null || item.Event != body.Event)).Append(body).ToArray() });
    }

    public void SetNpcPlacement(string name, FieldEditorPick pick)
    {
        FieldScriptActor actor = Patch.Actors.Single(item => item.Name == name);
        FieldScriptActorPlacement placement = actor.Placement ?? throw new InvalidOperationException("The selected actor has no walkmesh placement.");
        SetNpc(actor with { Placement = ActorPlacement(pick, placement.Direction) });
    }

    public void SetNpcDirection(string name, int direction)
    {
        FieldScriptActor actor = Patch.Actors.Single(item => item.Name == name);
        FieldScriptActorPlacement placement = actor.Placement ?? throw new InvalidOperationException("The selected actor has no walkmesh placement.");
        SetNpc(actor with { Placement = placement with { Direction = direction } });
    }

    public static FieldScriptActorPlacement ActorPlacement(FieldEditorPick pick, int direction)
    {
        if (pick is not { TriangleId: int triangle, Position: FieldEditorPoint point } || !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
        {
            throw new InvalidDataException("Choose a point on the field walkmesh.");
        }
        return new() { Triangle = triangle, X = checked((int)MathF.Round(point.X)), Y = checked((int)MathF.Round(point.Y)), Z = checked((int)MathF.Round(point.Z)), Direction = direction };
    }

    public void RemoveNpc(string name, bool removeUnusedDialogue = false)
    {
        FieldScriptPatch candidate = WithoutNpc(name);
        if (candidate.Actors.Count == Patch.Actors.Count)
        {
            return;
        }
        string[] callers = Patch.Edits.Concat(Patch.Variants.SelectMany(variant => variant.Edits)).Where(edit => edit.Actions.Any(action => action.Call?.Actor == name)).Select(edit => edit.Title ?? $"{edit.ScriptPointer}:{edit.Operation}")
            .Concat(candidate.Actors.SelectMany(actor => actor.Handlers.Where(handler => handler.Actions.Any(action => action.Call?.Actor == name)).Select(handler => $"{actor.Name}/{handler.Name}"))).Distinct(StringComparer.Ordinal).ToArray();
        if (callers.Length > 0)
        {
            throw new InvalidDataException($"Remove references to '{name}' before removing the NPC: {string.Join(", ", callers)}.");
        }
        if (removeUnusedDialogue)
        {
            candidate = RemoveOrphans(candidate, NpcActions(name));
        }
        candidate = AfterRemoval(candidate);
        if (HasContent(candidate))
        {
            _ = Compile(candidate);
        }
        Change(candidate);
    }
}
