using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using EvilForest.FieldScripts;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed record EditorQuestion(string Prompt, string First, string Second, string FirstReply, string SecondReply);

internal sealed record EditorChange(EditorSite? Site, int ScriptPointer, int Operation, IReadOnlyList<FieldScriptEdit> Edits);

internal sealed partial class EditorDocument
{
    private readonly Stack<Draft> undo = new();
    private readonly Stack<Draft> redo = new();
    private byte[] saved;
    private string? loadedRevision;

    public EditorDocument(EditorField field, EditorMod? mod)
    {
        Field = field;
        Mod = mod;
        Presentation = new(field.Id, field.Name, mod);
        string? path = mod?.DocumentPath(field.Name);
        if (path is not null && File.Exists(path))
        {
            EditorFile.RequireRegularFile(path);
            byte[] content = File.ReadAllBytes(path);
            loadedRevision = Convert.ToHexString(SHA256.HashData(content));
            Patch = JsonSerializer.Deserialize<FieldScriptPatch>(content, FieldScriptMods.JsonOptions) ?? throw new InvalidDataException("The selected package's field script is empty.");
            if (Patch.FieldId != field.Id || !Patch.FieldName.Equals(field.Name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The selected package's document names a different installed field.");
            }
        }
        else
        {
            Patch = new() { SchemaVersion = 1, FieldId = field.Id, FieldName = field.Name, BaseProgramSha256 = field.Hash, Languages = [field.Language] };
        }
        saved = Serialize(Patch);
    }

    public EditorField Field { get; }
    public EditorMod? Mod { get; private set; }
    public FieldScriptPatch Patch { get; private set; }
    public EditorPresentationDocument Presentation { get; }
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;
    public bool IsDirty => Presentation.IsDirty || !saved.AsSpan().SequenceEqual(Serialize(Patch));
    public bool HasPayload => HasContent(Patch);
    public IReadOnlyList<FieldScriptEdit> ActiveEdits => ActiveVariant is { } variant ? Patch.Variants[variant].Edits : Patch.Variants.Count == 0 && MatchesBase(Patch) ? Patch.Edits : [];

    private int? ActiveVariant
    {
        get
        {
            for (int index = 0; index < Patch.Variants.Count; index++)
            {
                FieldScriptVariant variant = Patch.Variants[index];
                if (FieldScriptMods.MatchesVariant(variant, Field.Hash, Field.Language))
                {
                    return index;
                }
            }
            return null;
        }
    }

    public IReadOnlyList<EditorChange> ReadChanges(int? pointer = null)
    {
        return ActiveEdits.Where(edit => pointer is null || edit.ScriptPointer == pointer).GroupBy(edit => (edit.ScriptPointer, Operation: Field.FindSite(edit)?.Operation ?? edit.Operation, Class: OperationClass(edit))).Select(group => new EditorChange(Field.FindSite(group.First()), group.Key.ScriptPointer, group.Key.Operation, group.ToArray())).ToArray();

        static int OperationClass(FieldScriptEdit edit) => edit.Actions.Any(action => action.Opcode == "AASK") ? 3 : edit.Actions.Any(action => action.Write is not null) ? 1 : edit.Actions.Any(action => action.Read is not null) ? 2 : 0;
    }

    public int Value(EditorSite site, int index)
    {
        EditorLiteral literal = site.Arguments[index];
        FieldScriptEdit? edit = ActiveEdits.FirstOrDefault(candidate => candidate.ScriptPointer == site.ScriptPointer && candidate.Operation == literal.Operation && candidate.Expect.Count == 1);
        if (edit?.Actions is [FieldScriptAction { Opcode: "PSHN_L", Parameter: int authored }])
        {
            return literal.Negate ? -authored : authored;
        }
        return literal.Value;
    }

    public int Parameter(EditorSite site)
    {
        FieldScriptEdit? edit = ActiveEdits.FirstOrDefault(candidate => candidate.ScriptPointer == site.ScriptPointer && candidate.Operation == site.Operation && candidate.Expect.Count == 1);
        return edit?.Actions is [FieldScriptAction { Parameter: int authored }] ? authored : site.Parameter ?? 0;
    }

    public bool IsTurnToPlayer(EditorSite site)
    {
        return ActiveEdits.Any(edit => edit.ScriptPointer == site.ScriptPointer && edit.Operation == site.Start && edit.Actions.Any(action => action.Opcode == "PCTURN"));
    }

    public int TurnFrames(EditorSite site)
    {
        FieldScriptEdit? edit = ActiveEdits.FirstOrDefault(candidate => candidate.ScriptPointer == site.ScriptPointer && candidate.Operation == site.Start && candidate.Actions.Any(action => action.Opcode == "PCTURN"));
        return edit?.Actions.ElementAtOrDefault(1)?.Parameter ?? Value(site, 1);
    }

    public void SetValues(EditorSite site, IReadOnlyList<int> values)
    {
        Change(WithEdits(ValueEdits(site, values)));
    }

    public void SetPlacement(EditorSite site, IReadOnlyList<int> values, int triangle)
    {
        List<FieldScriptEdit> edits = ValueEdits(site, values);
        SetInlineParameter(site, triangle, edits);
        Change(WithEdits(edits));
    }

    public void ResetSiteProperty(EditorSite site, int index)
    {
        EditorLiteral literal = site.Arguments[index];
        FieldScriptEdit[] remaining = ActiveEdits.Where(edit => edit.ScriptPointer != site.ScriptPointer || edit.Operation != literal.Operation || edit.Expect.Count != 1 || edit.Actions is not [FieldScriptAction { Opcode: "PSHN_L" }]).ToArray();
        Change(WithEdits(remaining));
    }

    public void ResetSiteParameter(EditorSite site)
    {
        if (site.Parameter is int parameter)
        {
            SetParameter(site, parameter);
        }
    }

    private List<FieldScriptEdit> ValueEdits(EditorSite site, IReadOnlyList<int> values)
    {
        if (values.Count != site.Arguments.Count)
        {
            throw new ArgumentException("Supply all editable command values.", nameof(values));
        }
        List<FieldScriptEdit> edits = ActiveEdits.ToList();
        for (int index = 0; index < values.Count; index++)
        {
            EditorLiteral literal = site.Arguments[index];
            if (values[index] == Value(site, index))
            {
                continue;
            }
            edits.RemoveAll(edit => edit.ScriptPointer == site.ScriptPointer && edit.Operation == literal.Operation && edit.Expect.Count == 1);
            if (values[index] != literal.Value)
            {
                edits.Add(Field.Replace(site.ScriptPointer, literal.Operation, 1, [Push(literal.Negate ? checked(-values[index]) : values[index])]));
            }
        }
        return edits;
    }

    public void SetParameter(EditorSite site, int parameter)
    {
        List<FieldScriptEdit> edits = ActiveEdits.ToList();
        SetInlineParameter(site, parameter, edits);
        Change(WithEdits(edits));
    }

    private void SetInlineParameter(EditorSite site, int parameter, List<FieldScriptEdit> edits)
    {
        edits.RemoveAll(edit => edit.ScriptPointer == site.ScriptPointer && edit.Operation == site.Operation && edit.Expect.Count == 1);
        if (parameter != site.Parameter)
        {
            string opcode = FieldScriptCompiler.ReadInstructions(Field.Program)[site.Operation].Opcode;
            edits.Add(Field.Replace(site.ScriptPointer, site.Operation, 1, [new() { Opcode = opcode, Parameter = parameter }]));
        }
    }

    public void TurnToPlayer(EditorSite site, int frames)
    {
        FieldScriptEdit replacement = Field.Replace(site.ScriptPointer, site.Start, site.Operation - site.Start + 1, [Push(0), Push(frames), new() { Opcode = "PCTURN" }]);
        SetSite(site, replacement, Patch.Dialogue);
    }

    public void SetLine(EditorSite site, string language, string value)
    {
        string key = SiteTextKey(site);
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        if (!Field.Language.Equals(language, StringComparison.OrdinalIgnoreCase) && (!dialogue.TryGetValue(key, out Dictionary<string, string>? translations) || !translations.ContainsKey(Field.Language)))
        {
            SetText(dialogue, key, Field.Language, End(Line(site, Field.Language)));
        }
        SetText(dialogue, key, language, End(value));
        List<FieldScriptAction> actions = site.Arguments.Select(argument => Push(argument.Value)).ToList();
        actions[1] = new() { Text = key };
        actions.Add(new() { Opcode = FieldScriptCompiler.ReadInstructions(Field.Program)[site.Operation].Opcode });
        SetSite(site, Field.Replace(site.ScriptPointer, site.Start, site.Operation - site.Start + 1, actions), dialogue);
    }

    public string Line(EditorSite site, string language)
    {
        if (Patch.Dialogue.TryGetValue(SiteTextKey(site), out Dictionary<string, string>? translations) && translations.TryGetValue(language, out string? text))
        {
            return WithoutEnd(text);
        }
        int message = site.Arguments[1].Value;
        return (uint)message < Field.BankText.Count ? WithoutEnd(Field.BankText[message]) : "";
    }

    public void SetAuthoredText(string key, string language, string value)
    {
        if (!Patch.Dialogue.ContainsKey(key))
        {
            throw new InvalidDataException($"The mod has no dialogue key '{key}'.");
        }
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        SetText(dialogue, key, language, End(value));
        Change(Patch with { Dialogue = dialogue });
    }

    public EditorQuestion? Question(EditorSite site, string language, bool after = false)
    {
        string key = SiteTextKey(site, after);
        if (!Patch.Dialogue.TryGetValue(key + "-ask", out Dictionary<string, string>? prompts))
        {
            return null;
        }
        string prompt = prompts.GetValueOrDefault(language) ?? prompts.GetValueOrDefault(Field.Language) ?? "";
        string[] lines = WithoutEnd(prompt).Split("{Line}", StringSplitOptions.None);
        if (lines.Length != 3)
        {
            return null;
        }
        return new(lines[0], lines[1], lines[2], Reply("-first"), Reply("-second"));

        string Reply(string suffix)
        {
            Dictionary<string, string>? translations = Patch.Dialogue.GetValueOrDefault(key + suffix);
            return translations is null ? "" : WithoutEnd(translations.GetValueOrDefault(language) ?? translations.GetValueOrDefault(Field.Language) ?? "");
        }
    }

    public void SetQuestion(EditorSite site, string language, EditorQuestion question, bool after = false)
    {
        if (new[] { question.Prompt, question.First, question.Second, question.FirstReply, question.SecondReply }.Any(string.IsNullOrWhiteSpace) || new[] { question.Prompt, question.First, question.Second }.Any(line => line.Contains('\n') || line.Contains("{Line}", StringComparison.Ordinal)))
        {
            throw new ArgumentException("A question needs a prompt, two single-line options and two replies.", nameof(question));
        }
        if (after && !Field.CanInsertAfter(site))
        {
            throw new InvalidDataException("The next operation is entered from multiple paths. Choose an unshared action or edit its source explicitly.");
        }
        string key = SiteTextKey(site, after);
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        if (!Field.Language.Equals(language, StringComparison.OrdinalIgnoreCase) && (!dialogue.TryGetValue(key + "-ask", out Dictionary<string, string>? defaultTexts) || !defaultTexts.ContainsKey(Field.Language)))
        {
            throw new InvalidDataException($"Author this question in the field's base language ({Field.Language}) before adding translations.");
        }
        dialogue.Remove(key);
        SetText(dialogue, key + "-ask", language, End(string.Join("{Line}", question.Prompt, question.First, question.Second)));
        SetText(dialogue, key + "-first", language, End(question.FirstReply));
        SetText(dialogue, key + "-second", language, End(question.SecondReply));
        int window = after ? 0 : site.Arguments[0].Value;
        int x = after ? 8 : site.Arguments[2].Value;
        int y = after ? 8 : site.Arguments[3].Value;
        string second = key.Replace('-', '_') + "_second";
        string complete = key.Replace('-', '_') + "_done";
        FieldScriptAction[] actions =
        [
            Push(window), new() { Text = key + "-ask" }, Push(1), Push(2), Push(1), Push(2), Push(x), Push(y), new() { Opcode = "AASK" },
            new() { Opcode = "PSHI_L", Parameter = 0 }, Push(0), new() { Opcode = "CAL", Parameter = 6 }, new() { Opcode = "JPF", Target = second },
            Push(window), new() { Text = key + "-first" }, Push(x), Push(y), new() { Opcode = "AMESW" }, new() { Opcode = "JMP", Target = complete },
            Push(window) with { Label = second }, new() { Text = key + "-second" }, Push(x), Push(y), new() { Opcode = "AMESW" }, new() { Label = complete }
        ];
        if (!after)
        {
            SetSite(site, Field.Replace(site.ScriptPointer, site.Start, site.Operation - site.Start + 1, actions), dialogue);
            return;
        }
        int operation = site.Operation + 1;
        FieldScriptEdit[] existing = ActiveEdits.Where(edit => edit.ScriptPointer == site.ScriptPointer && edit.Operation == operation).ToArray();
        if (existing.Any(edit => edit.Expect.Count > 0 || !edit.Actions.Any(action => action.Text == key + "-ask")))
        {
            throw new InvalidDataException("Another authored edit already owns the following operation.");
        }
        FieldScriptEdit insertion = Field.Insert(site.ScriptPointer, operation, actions);
        Change(WithEdits(ActiveEdits.Where(edit => !existing.Contains(edit)).Append(insertion).OrderBy(edit => edit.Operation).ToArray()) with { Dialogue = dialogue });
    }

    public void Declare(FieldScriptVariableDeclaration declaration)
    {
        Change(Patch with { Variables = Patch.Variables.Where(item => item.Scope != declaration.Scope || item.Name != declaration.Name).Append(declaration).ToArray() });
    }

    public void RemoveVariable(FieldScriptVariableDeclaration declaration)
    {
        FieldScriptVariableRef reference = new(declaration.Scope, declaration.Name);
        bool usedByAction = Patch.Edits.Concat(Patch.Variants.SelectMany(variant => variant.Edits)).SelectMany(edit => edit.Actions)
            .Concat(Patch.Actors.SelectMany(actor => actor.Handlers).SelectMany(handler => handler.Actions))
            .Any(action => action.Read == reference || action.Write == reference);
        bool usedByVisibility = declaration.Scope == FieldScriptVariableScope.Global && (Patch.Actors.Any(actor => actor.Visibility?.Variable == declaration.Name)
            || Presentation.Actors.Any(actor => actor.WhenVariable?.Name == declaration.Name));
        if (usedByAction || usedByVisibility)
        {
            throw new InvalidDataException("Remove this variable from authored actions and conditions before removing its declaration.");
        }
        Change(Patch with { Variables = Patch.Variables.Where(item => item.Scope != declaration.Scope || item.Name != declaration.Name).ToArray() });
    }

    public void Assign(EditorHandler handler, FieldScriptVariableRef variable, int value)
    {
        int anchor = handler.Script.Start + 1;
        if (!handler.Script.ContainsOperation(anchor))
        {
            throw new InvalidDataException("There is no authorable entry operation in this handler.");
        }
        FieldScriptEdit assignment = Field.Insert(handler.Pointer.Index, anchor, [Push(value), new() { Write = variable }]);
        Change(WithEdits(ActiveEdits.Where(edit => edit.Operation != anchor || !edit.Actions.Any(action => action.Write == variable)).Append(assignment).ToArray()));
    }

    public void Guard(EditorSite site, FieldScriptVariableRef variable, int value)
    {
        FieldScriptEdit condition = Field.Insert(site.ScriptPointer, site.Start, [new() { Read = variable }, Push(value), new() { Opcode = "CAL", Parameter = 6 }, new() { Opcode = "JPF", Target = $"@{site.Operation + 1}" }]);
        Change(WithEdits(ActiveEdits.Where(edit => edit.ScriptPointer != site.ScriptPointer || edit.Operation != site.Start || edit.Expect.Count != 0 || !edit.Actions.Any(action => action.Read == variable)).Append(condition).ToArray()));
    }

    public void ReplaceCode(string source)
    {
        FieldScriptCompilation? current = HasPayload && HasCurrentVariant ? Compile() : null;
        if (FieldScriptCompiler.CompileSource(source).AsSpan().SequenceEqual(current?.Program ?? Field.Program))
        {
            return;
        }
        IReadOnlyList<FieldScriptEdit> edits = FieldScriptCompiler.CompileSourceEdit(Field.Program, source, current, $"Memoria/{Mod?.Id ?? "editor-draft"}", Patch.Actors);
        edits = edits.Select(edit =>
        {
            FieldScriptEdit? previous = ActiveEdits.FirstOrDefault(prior => prior.ScriptPointer == edit.ScriptPointer && prior.Operation == edit.Operation && prior.Expect.SequenceEqual(edit.Expect));
            return previous is null ? edit : edit with { Title = previous.Title, AuthoringSource = previous.Actions.SequenceEqual(edit.Actions) ? previous.AuthoringSource : null };
        }).ToArray();
        FieldScriptPatch candidate = WithEdits(edits);
        if (candidate.Edits.Count != 0 || candidate.Variants.Count != 0)
        {
            _ = Compile(candidate);
        }
        Change(candidate);
    }

    public string Source(bool original)
    {
        FieldScriptCompilation? current = original || !HasPayload || !HasCurrentVariant ? null : Compile();
        if (current is not { Actors.Count: > 0 })
        {
            return FieldScriptCompiler.ExportSource(current?.Program ?? Field.Program, Field.Name, Field.Hints);
        }
        JsmProgram expanded = JsmProgram.Read(current.Program, current.Actors.Count);
        var actors = current.Actors.ToDictionary(actor => actor.ObjectId);
        Dictionary<int, string> names = current.Actors.SelectMany(actor => actor.Handlers).ToDictionary(body => body.ScriptPointer, body => body.Name);
        FieldHints hints = Field.Hints with
        {
            Entities = expanded.NativeObjects.Select((id, raw) => actors.TryGetValue(id, out var actor) ? new FieldEntity(actor.Name) { NativeGroupId = raw, ScriptLabel = expanded.Objects[id].Label } : Field.Hints.Entities.FirstOrDefault(entity => entity.ScriptLabel == expanded.Objects[id].Label) is { } originalHint ? originalHint with { NativeGroupId = raw } : new FieldEntity(null) { NativeGroupId = raw, ScriptLabel = expanded.Objects[id].Label }).ToArray(),
            ScriptNames = expanded.NativeScriptPointers.Select(pointer => names.GetValueOrDefault(pointer.Index) ?? Field.Hints.ScriptNames.ElementAtOrDefault(pointer.Index)).ToArray()
        };
        return FieldScriptCompiler.ExportSource(current.Program, Field.Name, hints);
    }

    public FieldScriptCompilation Compile() => Compile(Patch);

    private FieldScriptCompilation Compile(FieldScriptPatch patch)
    {
        IReadOnlyList<OwnedFieldScriptPatch> patches = HasContent(patch) ? [new($"Memoria/{Mod?.Id ?? "editor-draft"}", $"field-scripts/{Field.Name}.json", patch)] : [];
        return FieldScriptCompiler.Compile(Field.Program, Field.Messages, Field.Id, Field.Name, Field.Language, patches);
    }

    private static bool HasContent(FieldScriptPatch patch) => patch.Edits.Count != 0 || patch.Variants.Count != 0 || patch.Variables.Count != 0 || patch.Dialogue.Count != 0 || patch.Actors.Count != 0;

    public void Remove(EditorChange change)
    {
        HashSet<FieldScriptEdit> removed = change.Edits.ToHashSet();
        FieldScriptEdit[] remaining = ActiveEdits.Where(edit => !removed.Contains(edit)).ToArray();
        Dictionary<string, Dictionary<string, string>> dialogue = CopyDialogue();
        foreach (string key in change.Edits.SelectMany(edit => edit.Actions).Select(action => action.Text).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            if (!remaining.SelectMany(edit => edit.Actions).Any(action => action.Text == key) && !Patch.Variants.Where((_, index) => index != ActiveVariant).SelectMany(variant => variant.Edits).SelectMany(edit => edit.Actions).Any(action => action.Text == key)
                && !Patch.Actors.SelectMany(actor => actor.Handlers).SelectMany(handler => handler.Actions).Any(action => action.Text == key))
            {
                dialogue.Remove(key);
            }
        }
        Change(WithEdits(remaining) with { Dialogue = dialogue });
    }

    public void Undo()
    {
        if (undo.TryPop(out Draft? previous))
        {
            redo.Push(Snapshot());
            Restore(previous);
        }
    }

    public void Redo()
    {
        if (redo.TryPop(out Draft? next))
        {
            undo.Push(Snapshot());
            Restore(next);
        }
    }

    public void SetPresentation(int objectId, FieldActorPatch? patch)
    {
        Draft previous = Snapshot();
        if (Presentation.SetActor(objectId, patch))
        {
            PushUndo(previous);
        }
    }

    public void Attach(EditorMod mod)
    {
        if (Mod is not null || File.Exists(mod.DocumentPath(Field.Name)))
        {
            throw new IOException("Save the draft to a package without a document for this field.");
        }
        Presentation.CheckAttach(mod);
        Mod = mod;
    }

    public void RedirectCopy(EditorMod target)
    {
        if (Mod is null)
        {
            return;
        }
        if (target.Id != Mod.Id || !StringComparer.Ordinal.Equals(loadedRevision, EditorFile.ReadRevision(target.DocumentPath(Field.Name))))
        {
            throw new IOException("Reopen the original package before redirecting the field to its copy.");
        }
        Presentation.CheckSource(target);
        Mod = target;
    }

    public EditorDocument MergeInto(EditorMod target)
    {
        if (Mod is not null)
        {
            throw new InvalidOperationException("The field already belongs to a mod package.");
        }
        EditorDocument existing = new(Field, target);
        List<FieldScriptEdit> edits = existing.ActiveEdits.ToList();
        foreach (FieldScriptEdit edit in ActiveEdits)
        {
            FieldScriptEdit[] overlap = edits.Where(selected => edit.Operation < selected.Operation + Math.Max(1, selected.Expect.Count) && selected.Operation < edit.Operation + Math.Max(1, edit.Expect.Count)).ToArray();
            if (overlap.Length == 0)
            {
                edits.Add(edit);
            }
            else if (overlap.Length != 1 || !JsonSerializer.SerializeToUtf8Bytes(overlap[0], FieldScriptMods.JsonOptions).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(edit, FieldScriptMods.JsonOptions)))
            {
                throw new InvalidDataException($"Package '{target.Name}' already changes the same operation in field {Field.Name}, script {edit.ScriptPointer}, operation {edit.Operation}.");
            }
        }
        List<FieldScriptVariableDeclaration> variables = existing.Patch.Variables.ToList();
        foreach (FieldScriptVariableDeclaration variable in Patch.Variables)
        {
            FieldScriptVariableDeclaration? previous = variables.FirstOrDefault(item => item.Scope == variable.Scope && item.Name == variable.Name);
            if (previous is null)
            {
                variables.Add(variable);
            }
            else if (previous.Initial != variable.Initial)
            {
                throw new InvalidDataException($"Package '{target.Name}' declares a different initial value for '{variable.Name}'.");
            }
            else if (variable.States is { Count: > 0 } labels)
            {
                Dictionary<int, string> merged = new(previous.States ?? new Dictionary<int, string>());
                foreach ((int value, string label) in labels)
                {
                    if (merged.TryGetValue(value, out string? other) && other != label)
                    {
                        throw new InvalidDataException($"Package '{target.Name}' has a different name for '{variable.Name}' state {value}.");
                    }
                    merged[value] = label;
                }
                FieldScriptVariableDeclaration combined = previous with { States = merged };
                combined.ValidateStates();
                variables[variables.IndexOf(previous)] = combined;
            }
        }
        Dictionary<string, FieldScriptActor> actors = existing.Patch.Actors.ToDictionary(actor => actor.Name, StringComparer.Ordinal);
        foreach (FieldScriptActor actor in Patch.Actors)
        {
            if (actors.TryGetValue(actor.Name, out FieldScriptActor? previous))
            {
                if (!JsonSerializer.SerializeToUtf8Bytes(previous, FieldScriptMods.JsonOptions).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(actor, FieldScriptMods.JsonOptions)))
                {
                    throw new InvalidDataException($"Package '{target.Name}' already defines a different actor '{actor.Name}' in field {Field.Name}.");
                }
            }
            else
            {
                actors.Add(actor.Name, actor);
            }
        }
        Dictionary<string, Dictionary<string, string>> dialogue = existing.CopyDialogue();
        foreach ((string key, Dictionary<string, string> translations) in Patch.Dialogue)
        {
            foreach ((string language, string value) in translations)
            {
                if (dialogue.TryGetValue(key, out Dictionary<string, string>? known) && known.TryGetValue(language, out string? previous) && previous != value)
                {
                    throw new InvalidDataException($"Package '{target.Name}' has a different translation for '{key}' ({language}).");
                }
                SetText(dialogue, key, language, value);
            }
        }
        FieldScriptPatch candidate = existing.WithEdits(edits) with { Actors = actors.Values.ToArray(), Dialogue = dialogue, Variables = variables };
        if (HasContent(candidate))
        {
            _ = existing.Compile(candidate);
        }
        Draft beforeMerge = existing.Snapshot();
        if (existing.Presentation.MergeFrom(Presentation) || !Serialize(candidate).AsSpan().SequenceEqual(Serialize(existing.Patch)))
        {
            existing.PushUndo(beforeMerge);
            existing.Patch = candidate;
        }
        return existing;
    }

    public void Save() => SaveAll([this]);

    public static void SaveAll(IReadOnlyList<EditorDocument> fields)
    {
        if (fields.Count == 0)
        {
            return;
        }
        EditorMod target = fields[0].Mod ?? throw new InvalidOperationException("Select a mod package before saving the field.");
        if (fields.Any(field => field.Mod != target) || fields.Select(field => field.Field.Id).Distinct().Count() != fields.Count)
        {
            throw new InvalidOperationException("Save distinct fields of one package together.");
        }

        List<EditorFileUpdate> updates = [];
        List<Action> accept = [];
        foreach (EditorDocument field in fields)
        {
            byte[] content = field.Payload();
            if (!field.saved.AsSpan().SequenceEqual(content))
            {
                if (field.HasPayload)
                {
                    _ = field.Compile();
                }
                EditorFileUpdate script = new(target.DocumentPath(field.Field.Name), field.loadedRevision, field.HasPayload ? content : null);
                updates.Add(script);
                accept.Add(() =>
                {
                    field.loadedRevision = EditorFile.Revision(script.Content);
                    field.saved = content;
                });
            }
            if (field.Presentation.PrepareSave(target) is { } presentation)
            {
                updates.Add(presentation);
                accept.Add(() => field.Presentation.AcceptSave(presentation));
            }
        }
        if (updates.Count == 0)
        {
            return;
        }
        EditorFile.Commit(target, updates, () =>
        {
            foreach (EditorDocument field in fields)
            {
                if (!StringComparer.Ordinal.Equals(field.loadedRevision, EditorFile.ReadRevision(target.DocumentPath(field.Field.Name))))
                {
                    throw new IOException($"The field script {field.Field.Name} changed on disk. Reopen the package before saving.");
                }
                field.Presentation.CheckSource(target);
            }
        });
        foreach (Action acknowledge in accept)
        {
            acknowledge();
        }
    }

    public byte[] Payload() => Serialize(Patch);

    private void SetSite(EditorSite site, FieldScriptEdit replacement, Dictionary<string, Dictionary<string, string>> dialogue)
    {
        FieldScriptEdit[] edits = ActiveEdits.Where(edit => edit.ScriptPointer != site.ScriptPointer || edit.Operation < site.Start || edit.Operation > site.Operation).Append(replacement).OrderBy(edit => edit.Operation).ToArray();
        Change(WithEdits(edits) with { Dialogue = dialogue });
    }

    private FieldScriptPatch WithEdits(IReadOnlyList<FieldScriptEdit> edits)
    {
        if (JsonSerializer.SerializeToUtf8Bytes(edits, FieldScriptMods.JsonOptions).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(ActiveEdits, FieldScriptMods.JsonOptions)))
        {
            return Patch;
        }
        if (Patch.Variants.Count == 0)
        {
            if (MatchesBase(Patch))
            {
                return Patch with { Edits = edits };
            }
            if (Patch.Edits.Count != 0 && Patch.BaseProgramSha256 is null)
            {
                throw new InvalidDataException("This package's original-language edits lack a baseline fingerprint. Open their resource language before adding another variant.");
            }
            List<FieldScriptVariant> profiles = [];
            if (Patch.Edits.Count != 0)
            {
                profiles.Add(new() { ProgramSha256 = Patch.BaseProgramSha256, Languages = Patch.Languages, Edits = Patch.Edits });
            }
            profiles.Add(new() { ProgramSha256 = Field.Hash, Languages = [Field.Language], Edits = edits });
            return Patch with { BaseProgramSha256 = null, Languages = [], Edits = [], Variants = profiles };
        }
        List<FieldScriptVariant> variants = Patch.Variants.ToList();
        if (ActiveVariant is { } variant)
        {
            FieldScriptVariant previous = variants[variant];
            variants.RemoveAt(variant);
            string[] hashes = previous.ProgramSha256s.Where(hash => !hash.Equals(Field.Hash, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (hashes.Length > 0)
            {
                variants.Insert(variant++, previous with { ProgramSha256 = null, ProgramSha256s = hashes });
            }
            string[] languages = previous.Languages.Where(language => !FieldScriptMods.MatchesVariant(previous with { Languages = [language] }, Field.Hash, Field.Language)).ToArray();
            if (languages.Length > 0)
            {
                variants.Insert(variant++, previous with { ProgramSha256 = Field.Hash, ProgramSha256s = [], Languages = languages });
            }
            if (edits.Count != 0 || variants.Count > 0)
            {
                variants.Insert(variant, previous with { ProgramSha256 = Field.Hash, ProgramSha256s = [], Languages = previous.Languages.Count == 0 ? [] : [Field.Language], Edits = edits });
            }
        }
        else if (edits.Count != 0)
        {
            variants.Add(new() { ProgramSha256 = Field.Hash, Languages = [Field.Language], Edits = edits });
        }
        return Patch with { Variants = variants };
    }

    private bool MatchesBase(FieldScriptPatch patch)
    {
        return FieldScriptMods.MatchesVariant(new() { ProgramSha256 = patch.BaseProgramSha256 ?? Field.Hash, Languages = patch.Languages, Edits = [] }, Field.Hash, Field.Language);
    }

    private void Change(FieldScriptPatch next)
    {
        if (Serialize(Patch).AsSpan().SequenceEqual(Serialize(next)))
        {
            return;
        }
        PushUndo(Snapshot());
        Patch = next;
    }

    private Draft Snapshot() => new(Patch, Presentation.Snapshot());

    private void Restore(Draft draft)
    {
        Patch = draft.Script;
        Presentation.Restore(draft.Presentation);
    }

    private int editDepth;

    public async Task<bool> EditFormAsync(Func<Task<bool>> show)
    {
        Draft before = Snapshot();
        bool accepted = false;
        editDepth++;
        try
        {
            accepted = await show();
            return accepted;
        }
        finally
        {
            editDepth--;
            if (!accepted)
            {
                Restore(before);
            }
            else if (!ReferenceEquals(before.Script, Patch) || !JsonNode.DeepEquals(before.Presentation, Presentation.Snapshot()))
            {
                PushUndo(before);
            }
        }
    }

    private void PushUndo(Draft previous)
    {
        if (editDepth > 0)
        {
            return;
        }
        undo.Push(previous);
        redo.Clear();
    }

    private sealed record Draft(FieldScriptPatch Script, JsonObject? Presentation);

    private Dictionary<string, Dictionary<string, string>> CopyDialogue() => Patch.Dialogue.ToDictionary(entry => entry.Key, entry => new Dictionary<string, string>(entry.Value, StringComparer.OrdinalIgnoreCase), StringComparer.Ordinal);

    private static void SetText(Dictionary<string, Dictionary<string, string>> dialogue, string key, string language, string value)
    {
        if (!dialogue.TryGetValue(key, out Dictionary<string, string>? translations))
        {
            translations = new(StringComparer.OrdinalIgnoreCase);
            dialogue.Add(key, translations);
        }
        translations[language] = value;
    }

    private static byte[] Serialize(FieldScriptPatch patch) => JsonSerializer.SerializeToUtf8Bytes(patch, FieldScriptMods.JsonOptions);
    private static FieldScriptAction Push(int value) => new() { Opcode = "PSHN_L", Parameter = value };
    private static string SiteTextKey(EditorSite site, bool after = false) => $"script{site.ScriptPointer}-{(after ? "after" : "op")}{site.Operation}";
    private static string End(string value) => value.EndsWith("{End}", StringComparison.Ordinal) ? value : value + "{End}";
    private static string WithoutEnd(string value) => value.EndsWith("{End}", StringComparison.Ordinal) ? value[..^5] : value;
}
