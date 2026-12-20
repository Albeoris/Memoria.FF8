using Avalonia.Controls;
using Avalonia.Layout;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private void RefreshChanges()
    {
        changesBody.Children.Clear();
        if (document is not { } selected)
        {
            return;
        }

        changesBody.Children.Add(Heading($"{selected.Field.Name} · {selected.Field.Id} · {selected.Field.Language.ToUpperInvariant()}"));
        if (pendingSource is not null)
        {
            changesBody.Children.Add(Copy(T("Apply pending source to include it here.", "Примените текст кода, чтобы увидеть его изменения."), Accent));
        }
        IReadOnlyList<EditorChange> changes = selected.ReadChanges();
        if (changes.Count > 0)
        {
            IReadOnlyList<FieldScriptInstruction> instructions = FieldScriptCompiler.ReadInstructions(selected.Field.Program);
            foreach (var group in changes.GroupBy(change => change.ScriptPointer))
            {
                EditorHandler owner = selected.Field.Handlers[group.Key];
                string title = $"{selected.Field.ObjectName(owner.ObjectId, text)} · {HandlerName(owner)} · {group.Key}";
                changesBody.Children.Add(new Expander
                {
                    Header = title,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    IsExpanded = handler == owner || changes.Count < 6,
                    Content = Rows(group.OrderBy(change => change.Operation).Select(change => ChangeDetails(selected, owner, change, instructions)))
                });
            }
        }
        foreach (FieldScriptActor actor in selected.Npcs)
        {
            string label = $"+ NPC · {actor.DisplayName ?? actor.Name} · {actor.Name}";
            StackPanel details = new() { Spacing = 4 };
            if (actor.Placement is { } position)
            {
                details.Children.Add(Copy($"X {position.X}   Y {position.Y}   Z {position.Z}"));
            }
            foreach (FieldScriptActorHandler body in actor.Handlers)
            {
                details.Children.Add(Copy($"{body.Event} · {body.Name}", Accent));
                details.Children.Add(Copy(EditorSceneActions.Format(body.Actions, body.AuthoringSource)));
            }
            details.Children.Add(Row(Action(T("On field", "На поле"), async () =>
            {
                changesMenu.Hide();
                inspectorVisible = true;
                await SelectAuthoredActorAsync(selected.Mod?.Id ?? "editor-draft", actor.Name);
            }), Action(T("Remove NPC", "Удалить NPC"), () => RemoveNpcAsync(selected, actor))));
            changesBody.Children.Add(new Expander { Header = label, Content = details });
        }
        foreach (FieldScriptVariableDeclaration variable in selected.Patch.Variables)
        {
            changesBody.Children.Add(Row(Action($"{VariableName(variable)} = {variable.Initial}", () => EditVariableAsync(variable)), Action(T("Remove", "Убрать"), async () =>
            {
                EnsureVisualEdit();
                selected.RemoveVariable(variable);
                await DraftChangedAsync();
            })));
        }
        if (selected.Patch.Dialogue.Count > 0)
        {
            StackPanel bank = new() { Spacing = 4 };
            ILookup<string, string> uses = EditorDocument.DialogueUses(selected.Patch);
            foreach (var (key, translations) in selected.Patch.Dialogue.OrderBy(pair => pair.Key))
            {
                string sample = ShortLine(AuthoredMessage(selected, key), 45);
                bank.Children.Add(Action($"{key} · {sample}", async () =>
                {
                    await ShowDialogueBankAsync(selected, key, this);
                    await DraftChangedAsync();
                }));
                bank.Children.Add(Copy($"{string.Join(" · ", translations.Keys)} · {UsageCount(uses[key].Count())}"));
            }
            changesBody.Children.Add(new Expander { Header = T("Mod dialogue", "Реплики мода") + $" ({selected.Patch.Dialogue.Count})", Content = bank });
        }
        AppendPresentationChanges(selected);
        AppendDecorationChanges(selected);
        if (changesBody.Children.Count == 1)
        {
            changesBody.Children.Add(Copy(T("No changes for this field and resource.", "Для этого поля и ресурса изменений нет.")));
        }
        AddOtherFields(selected);
    }

    private Control ChangeDetails(EditorDocument selected, EditorHandler owner, EditorChange change, IReadOnlyList<FieldScriptInstruction> instructions)
    {
        bool after = change.Edits.Any(edit => edit.Expect.Count == 0 && edit.Actions.Any(action => action.Opcode == "AASK"));
        StackPanel details = new() { Spacing = 6, MaxWidth = 390 };
        foreach (FieldScriptEdit edit in change.Edits)
        {
            string operation = edit.Expect.Count == 0 ? T("Insert", "Вставка") : edit.Actions.Count == 0 ? T("Delete", "Удаление") : T("Replace", "Замена");
            details.Children.Add(Copy($"{operation} · {edit.ScriptPointer}:{edit.Operation} · {edit.Title ?? ChangeName(change)}", Accent));
            string original = string.Join(Environment.NewLine, instructions.Skip(edit.Operation).Take(edit.Expect.Count).Select(item => $"− {item.Opcode} {item.Parameter}".TrimEnd()));
            if (original.Length > 0)
            {
                details.Children.Add(Copy(original));
            }
            if (edit.Actions.Count > 0)
            {
                string added = EditorSceneActions.Format(edit.Actions, edit.AuthoringSource);
                details.Children.Add(Copy(string.Join(Environment.NewLine, added.Split('\n').Select(line => "+ " + line.TrimEnd())), Accent));
                foreach (string key in edit.Actions.Select(action => action.Text).OfType<string>())
                {
                    details.Children.Add(Copy(AuthoredMessage(selected, key)));
                }
            }
        }
        Button open = Action(T("Go to change", "К изменению"), async () =>
        {
            changesMenu.Hide();
            FieldScriptEdit first = change.Edits[0];
            if (first.Title is not null)
            {
                sceneSearch.Text = "";
                await NavigateWorkspaceAsync(EditorWorkspaceMode.Cutscene, owner);
                lastScene[selected.Field.Id] = AuthoredSceneKey(first.ScriptPointer, first.Operation);
                FillSceneEntries();
            }
            else if (change.Site is { } target)
            {
                inspectorVisible = true;
                await SelectChangeAsync(owner, target, after);
                await NavigateWorkspaceAsync(EditorWorkspaceMode.Field);
            }
            else
            {
                sourceMode.SelectedIndex = 1;
                await OpenCodeAsync(owner, first.Operation);
            }
        });
        Button remove = Action(T("Revert change", "Вернуть исходное"), async () =>
        {
            EnsureVisualEdit();
            string description = string.Join(Environment.NewLine, change.Edits.Select(edit => $"{edit.ScriptPointer}:{edit.Operation} · {edit.Title ?? ChangeName(change)}"));
            if (await ConfirmRemovalAsync(selected, T("Revert change", "Вернуть исходное"), description, selected.PreviewRemoval(change)) is not bool removeUnused)
            {
                return;
            }
            selected.Remove(change, removeUnused);
            if (site == change.Site && after)
            {
                questionAfter = false;
            }
            await DraftChangedAsync();
        });
        details.Children.Add(Row(open, remove));
        string name = change.Edits[0].Title ?? ChangeName(change);
        if (change.Site is { } targetSite && targetSite.Arguments.Count > 0)
        {
            string oldValues = string.Join(", ", targetSite.Arguments.Select(argument => argument.Value));
            string newValues = string.Join(", ", targetSite.Arguments.Select((_, index) => selected.Value(targetSite, index)));
            if (oldValues != newValues)
            {
                name += $" · {oldValues} → {newValues}";
            }
        }
        return new Expander { Header = Copy($"{change.Operation} · {name}"), Content = details, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    }

    private async Task RemoveNpcAsync(EditorDocument selected, FieldScriptActor actor)
    {
        EnsureVisualEdit();
        if (await ConfirmRemovalAsync(selected, T("Remove NPC", "Удалить NPC"), actor.DisplayName ?? actor.Name, selected.PreviewNpcRemoval(actor.Name)) is bool removeUnused)
        {
            selected.RemoveNpc(actor.Name, removeUnused);
            await DraftChangedAsync();
        }
    }

    private async Task<bool?> ConfirmRemovalAsync(EditorDocument selected, string title, string description, IReadOnlyList<EditorDialogueImpact> impact)
    {
        if (impact.Count == 0)
        {
            return await EditorDialogs.ConfirmAsync(this, text, title, description, title) ? false : null;
        }
        StackPanel form = EditorDialogs.FormColumn(Copy(description), Heading(T("Linked dialogue after removal", "Связанные реплики после удаления")));
        form.MaxWidth = 580;
        foreach (EditorDialogueImpact entry in impact)
        {
            string languages = string.Join(", ", selected.Patch.Dialogue[entry.Key].Keys);
            form.Children.Add(Copy($"{entry.Key} · {languages} · {ShortLine(AuthoredMessage(selected, entry.Key), 100)}", Accent));
            form.Children.Add(Copy(entry.RemainingUses.Count == 0 ? T("Will be unused", "Больше не используется") : string.Join(Environment.NewLine, entry.RemainingUses)));
        }
        CheckBox keep = new() { Name = "KeepUnusedDialogue", Content = T("Keep unused replies and translations in the mod", "Оставить неиспользуемые реплики и переводы в словаре мода"), IsChecked = true, IsVisible = impact.Any(entry => entry.RemainingUses.Count == 0) };
        form.Children.Add(keep);
        return await EditorDialogs.FormAsync(this, text, title, form, () => true) ? keep.IsChecked == false : null;
    }

    private void AddOtherFields(EditorDocument current)
    {
        HashSet<string> changed = documents.Values.Where(item => item.HasPayload || item.IsDirty || item.Presentation.Actors.Count > 0 || item.Presentation.Backgrounds.Count > 0)
            .Select(item => item.Field.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (mod is { } package)
        {
            foreach (string folder in new[] { "fields", "field-scripts" })
            {
                string path = Path.Combine(package.Directory, folder);
                if (Directory.Exists(path))
                {
                    EditorFile.RequireRegularDirectory(path);
                    foreach (string file in Directory.EnumerateFiles(path, "*.json"))
                    {
                        changed.Add(Path.GetFileNameWithoutExtension(file));
                    }
                }
            }
        }
        FieldChoice[] others = fieldCatalog.Where(field => field.Id != current.Field.Id && changed.Contains(field.Name)).ToArray();
        if (others.Length == 0)
        {
            return;
        }
        changesBody.Children.Add(Heading(T("Other fields in this mod", "Другие поля мода")));
        foreach (FieldChoice field in others)
        {
            string label = field.Label;
            if (documents.TryGetValue(field.Id, out EditorDocument? opened))
            {
                label += $" · {opened.ReadChanges().Count} {T("script changes", "правок скрипта")} · {opened.Npcs.Count} NPC" + (opened.IsDirty ? " *" : "");
            }
            changesBody.Children.Add(Action(label, async () =>
            {
                changesMenu.Hide();
                refreshing = true;
                fields.ItemsSource = fieldCatalog;
                fields.SelectedItem = field;
                refreshing = false;
                await ChooseFieldAsync();
                await ShowChangesAsync();
            }));
        }
    }
}
