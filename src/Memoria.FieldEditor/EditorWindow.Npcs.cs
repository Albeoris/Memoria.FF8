using System.Globalization;
using Avalonia.Controls;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record PendingNpcReply(EditorDocument Document, string Actor, TextBox Input, Action Committed);

    private PendingNpcReply? pendingNpcReply;
    private bool HasPendingNpcReply => pendingNpcReply is not null;

    private async Task<bool> FlushNpcReplyAsync()
    {
        if (pendingNpcReply is not { } pending)
        {
            return true;
        }
        EnsureVisualEdit();
        EditorDocument selected = pending.Document;
        FieldScriptActor actor = selected.Npcs.Single(item => item.Name == pending.Actor);
        bool? copy = null;
        if (selected.QuickTalk(actor)?.Key is { } key && EditorDocument.DialogueTargets(selected.Patch).Where(use => use.Key == key).ToArray() is { Length: > 1 } uses)
        {
            ComboBox choice = ReplyScope(actor.Name);
            StackPanel form = EditorDialogs.FormColumn(DialogueReferences(key, uses, PreviewDialogueUseAsync), choice);
            if (!await EditorDialogs.FormAsync(this, text, T("Shared reply", "Общая реплика"), form, () => choice.SelectedIndex >= 0))
            {
                return false;
            }
            copy = choice.SelectedIndex == 0;
        }
        selected.SetQuickTalk(actor.Name, pending.Input.Text ?? "", copy);
        pendingNpcReply = null;
        pending.Committed();
        return true;
    }

    private ComboBox ReplyScope(string actor)
    {
        return new()
        {
            Name = "NpcReplyScope",
            ItemsSource = new[] { T($"Copy all translations for {actor}", $"Создать копию со всеми переводами для {actor}"), T("Change the shared reply", "Изменить общую реплику") },
            SelectedIndex = 0
        };
    }

    private Task CreateNpcAsync(FieldEditorPick hit)
    {
        EnsureVisualEdit();
        return document is { } selected ? EditNpcAsync(selected, null, EditorDocument.ActorPlacement(hit, 0)) : Task.CompletedTask;
    }

    private async Task DraftPackageChangedAsync()
    {
        if (document?.Mod is not { } target)
        {
            return;
        }
        if (authoredSelection is { Package: "editor-draft" } selection)
        {
            authoredSelection = (target.Id, selection.Name);
        }
        RefreshDocument();
        await RefreshNpcPreviewAsync(packageChanged: true);
    }

    private async Task RefreshNpcPreviewAsync(bool packageChanged = false)
    {
        if (document is not { } selected || host is null || playing || inspected?.FieldId != selected.Field.Id)
        {
            return;
        }
        IReadOnlyList<FieldScriptActor> next = selected.Npcs;
        bool structureChanged = !ReferenceEquals(previewNpcs, next) && (next.Count != previewNpcs.Count || next.Zip(previewNpcs).Any(pair => pair.First with { Placement = null } != pair.Second with { Placement = null }));
        if (structureChanged || packageChanged && next.Count > 0 && previewMode.SelectedIndex == 0)
        {
            RememberFieldCamera();
            refreshing = true;
            previewMode.SelectedIndex = 0;
            refreshing = false;
            await StartPreviewAsync();
            RestoreFieldCamera();
            return;
        }
        if (!ReferenceEquals(previewNpcs, next) && previewMode.SelectedIndex == 0)
        {
            foreach ((FieldScriptActor npc, FieldScriptActor previous) in next.Zip(previewNpcs))
            {
                if (npc.Placement is { } point && point != previous.Placement && npc != SelectedNpc && inspected.Actors.FirstOrDefault(actor => actor.Package == (selected.Mod?.Id ?? "editor-draft") && actor.Name == npc.Name) is { } live)
                {
                    await PreviewChangeAsync(new(live.ObjectId, point.X, point.Y, point.Z, Direction: point.Direction));
                }
            }
        }
        previewNpcs = next;
    }

    private Control BuildNpcRow(FieldScriptActor npc)
    {
        string kind = npc.ScriptOnly ? T("Script-only actor", "Скриптовый актёр") : T("Package NPC", "NPC пакета");
        return Row(Copy($"{npc.DisplayName ?? npc.Name} · {kind}"), Action(T("Properties", "Свойства"), () =>
        {
            sceneInspector.Children.Clear();
            sceneInspector.Children.Add(BuildNpcInspector(npc));
            return Task.CompletedTask;
        }));
    }

    private Control BuildNpcInspector(FieldScriptActor npc)
    {
        StackPanel result = new() { Spacing = 7 };
        if (document is not { } selected)
        {
            return result;
        }
        string actorName = npc.Name;
        FieldScriptActor Current() => selected.Npcs.Single(item => item.Name == actorName);
        npc = Current();
        result.Children.Add(Heading(npc.DisplayName ?? npc.Name));
        if (npc.Placement is { } placement)
        {
            result.Children.Add(Copy($"{npc.Name} · {T("Triangle", "Треугольник")} {placement.Triangle} ({placement.X}, {placement.Y}, {placement.Z})"));
            string package = selected.Mod?.Id ?? "editor-draft";
            FieldEditorActor? actor = inspected?.Actors.FirstOrDefault(actor => actor.Package == package && actor.Name == npc.Name);
            if (actor is not { Active: true, Visible: true })
            {
                result.Children.Add(Copy(NpcHiddenReason(npc, actor), Accent));
            }
            result.Children.Add(Action(T("Name, model and visibility…", "Имя, модель и видимость…"), () => EditNpcAsync(selected, Current(), placement)));
        }
        else
        {
            result.Children.Add(Copy($"{npc.Name} · {T("Script-only actor", "Скриптовый актёр")}"));
        }
        if (!npc.ScriptOnly && selected.QuickTalk(npc) is { } reply)
        {
            TextBox line = new() { Name = "NpcQuickTalk", AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MinHeight = 68, MaxHeight = 160, Text = reply.Text };
            result.Children.Add(Labeled($"{T("Talk", "При разговоре")} · {selected.Field.Language.ToUpperInvariant()}", line));
            Button apply = Action(T("Apply reply", "Применить реплику"), DraftChangedAsync);
            apply.Name = "ApplyNpcQuickTalk";
            apply.IsEnabled = false;
            Button reset = new() { Content = T("Reset", "Сбросить"), IsEnabled = false };
            reset.Click += (_, _) => line.Text = reply.Text;
            result.Children.Add(Row(apply, reset));
            Button translations = Action(T("Translations", "Переводы"), async () =>
            {
                if (selected.QuickTalk(Current())?.Key is { } key)
                {
                    await EditDialogueBankAsync(selected, key, this, npc.Name);
                    await DraftChangedAsync();
                }
            });
            result.Children.Add(translations);
            TextBlock usage = Copy("");
            result.Children.Add(usage);
            Committed();
            line.PropertyChanged += (_, change) =>
            {
                if (change.Property != TextBox.TextProperty)
                {
                    return;
                }
                bool changed = (line.Text ?? "") != reply.Text;
                apply.IsEnabled = changed && !string.IsNullOrWhiteSpace(line.Text);
                reset.IsEnabled = changed;
                bool wasPending = HasPendingNpcReply;
                if (changed && pendingNpcReply?.Input != line)
                {
                    pendingNpcReply = new(selected, npc.Name, line, Committed);
                }
                else if (!changed && pendingNpcReply?.Input == line)
                {
                    pendingNpcReply = null;
                }
                if (wasPending != HasPendingNpcReply)
                {
                    RefreshToolbar();
                }
            };
            if (pendingNpcReply is { } pending && pending.Document == selected && pending.Actor == npc.Name)
            {
                line.Text = pending.Input.Text;
            }

            void Committed()
            {
                reply = selected.QuickTalk(Current())!.Value;
                apply.IsEnabled = false;
                reset.IsEnabled = false;
                translations.IsVisible = usage.IsVisible = reply.Key is not null;
                if (reply.Key is { } key)
                {
                    usage.Text = $"{key} · {UsageCount(EditorDocument.DialogueUses(selected.Patch)[key].Count())}";
                }
            }
        }
        else if (!npc.ScriptOnly)
        {
            result.Children.Add(Copy(T("Talk runs a custom scene. Edit its actions below.", "При разговоре запускается сцена. Измените её действия ниже.")));
        }
        result.Children.Add(Action(T("Advanced Talk…", "Сценарий разговора…"), () => EditNpcHandlerAsync(selected, Current(), Current().Handlers.FirstOrDefault(body => body.Event == FieldScriptActorEvent.Talk), FieldScriptActorEvent.Talk)));
        foreach (FieldScriptActorHandler body in npc.Handlers.Where(body => body.Event != FieldScriptActorEvent.Talk))
        {
            result.Children.Add(Action(body.Name, () => EditNpcHandlerAsync(selected, Current(), body, body.Event)));
        }
        result.Children.Add(Action(T("New handler…", "Новый обработчик…"), () => EditNpcHandlerAsync(selected, Current(), null, null)));
        if (!npc.ScriptOnly && inspected?.Actors.FirstOrDefault(actor => actor.Package == (selected.Mod?.Id ?? "editor-draft") && actor.Name == npc.Name && actor.Active) is { } live)
        {
            result.Children.Add(new Expander { Header = T("Preview pose", "Предпросмотр позы"), Content = BuildActorPreview(live) });
        }
        result.Children.Add(Action(T("Remove NPC…", "Удалить NPC…"), () => RemoveNpcAsync(selected, Current())));
        return result;
    }

    private string NpcHiddenReason(FieldScriptActor npc, FieldEditorActor? actor)
    {
        if (previewMode.SelectedIndex == 1)
        {
            return T("Original scene hides mod actors. Switch to the modified scene.", "В исходной сцене нет NPC мода. Переключитесь на сцену с модом.");
        }
        if (actor is null)
        {
            return T("This NPC is absent from the current preview. Check the field entry and test profile.", "В текущем предпросмотре нет этого NPC. Проверьте вход на поле и профиль теста.");
        }
        List<string> conditions = [];
        if (npc.Visibility is { } visibility)
        {
            if (visibility.StoryMinimum is int from)
            {
                conditions.Add($"{T("Story", "Сюжет")} ≥ {from}");
            }
            if (visibility.StoryMaximum is int to)
            {
                conditions.Add($"{T("Story", "Сюжет")} ≤ {to}");
            }
            if (visibility.PartyMember is int member)
            {
                conditions.Add($"{T("Party member", "Участник отряда")} {member}");
            }
            if (visibility.Variable is string name)
            {
                int? value = inspected?.NamedVariables?.FirstOrDefault(item => item.Package == actor.Package && !item.FieldLocal && item.Name == name)?.Value;
                conditions.Add($"{name} = {visibility.EqualsValue}" + (value is null ? "" : $" ({T("now", "сейчас")} {value})"));
            }
        }
        return conditions.Count == 0 ? T("The field script has hidden or deactivated this NPC.", "Сценарий поля скрыл или отключил NPC.") : T("Hidden in this preview. Check the entry conditions", "Скрыт в предпросмотре. Проверьте условия входа") + " · " + string.Join(", ", conditions);
    }

    private async Task EditNpcAsync(EditorDocument selected, FieldScriptActor? original, FieldScriptActorPlacement placement)
    {
        EnsureVisualEdit();
        string nextName = Enumerable.Range(1, ushort.MaxValue).Select(value => $"npc_{value}").First(name => selected.Npcs.All(item => item.Name != name));
        TextBox key = new() { Name = "NpcKey", Text = original?.Name ?? nextName, IsReadOnly = original is not null };
        TextBox display = new() { Name = "NpcDisplayName", Text = original?.DisplayName ?? "" };
        TextBox direction = IntegerBox(placement.Direction);
        TextBox storyMinimum = new() { Text = original?.Visibility?.StoryMinimum?.ToString(CultureInfo.InvariantCulture) };
        TextBox storyMaximum = new() { Text = original?.Visibility?.StoryMaximum?.ToString(CultureInfo.InvariantCulture) };
        TextBox party = new() { Text = original?.Visibility?.PartyMember?.ToString(CultureInfo.InvariantCulture) };
        string[] globals = selected.Patch.Variables.Where(item => item.Scope == FieldScriptVariableScope.Global).Select(item => item.Name).Prepend("").ToArray();
        ComboBox variable = new() { ItemsSource = globals.Select(item => item.Length > 0 ? item : T("Always", "Без условия")).ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(globals, original?.Visibility?.Variable ?? "")) };
        TextBox equals = IntegerBox(original?.Visibility?.EqualsValue ?? 1);
        TextBlock failure = Copy("");
        Control state = StatePicker(variable, () => selected.Patch.Variables.FirstOrDefault(entry => entry.Scope == FieldScriptVariableScope.Global && entry.Name == variable.SelectedItem as string), equals);
        StackPanel conditions = EditorDialogs.FormColumn(Row(Labeled(T("Story from", "Сюжет от"), storyMinimum), Labeled(T("to", "до"), storyMaximum), Labeled(T("Party member", "Участник отряда"), party)), Row(Labeled(T("Global visibility condition", "Глобальное условие видимости"), variable), Labeled(T("Equals", "Равно"), state)));
        key.Width = 205;
        display.Width = 300;
        await using NpcAppearancePicker picker = new(this, selected, original?.Model);
        await picker.InitializeAsync();
        StackPanel form = EditorDialogs.FormColumn(Row(Labeled(T("Stable ID", "Постоянный ID"), key), Labeled(T("Displayed name", "Имя на экране"), display), Labeled(T("Direction", "Направление"), direction)), picker.View, new Expander { Header = T("Visibility conditions", "Условия видимости"), IsExpanded = original?.Visibility is not null, Content = conditions }, failure);
        FieldScriptActor? saved = null;
        if (await EditorDialogs.FormAsync(this, text, original is null ? T("Add NPC here", "Добавить NPC здесь") : T("NPC properties", "Свойства NPC"), form, Commit) && saved is not null)
        {
            await SelectAuthoredActorAsync(selected.Mod?.Id ?? "editor-draft", saved.Name);
            await DraftChangedAsync();
        }

        bool Commit()
        {
            try
            {
                string actorName = key.Text?.Trim() ?? "";
                if (!FieldScriptVariableState.ValidName(actorName) || original is null && selected.Npcs.Any(item => item.Name == actorName))
                {
                    throw new InvalidDataException("Choose a unique stable name using letters and digits.");
                }
                string? condition = variable.SelectedIndex > 0 ? globals[variable.SelectedIndex] : null;
                int? from = OptionalInt(storyMinimum.Text, 0, ushort.MaxValue), to = OptionalInt(storyMaximum.Text, 0, ushort.MaxValue), member = OptionalInt(party.Text, 0, byte.MaxValue - 1);
                saved = new()
                {
                    Name = actorName,
                    DisplayName = string.IsNullOrWhiteSpace(display.Text) ? null : display.Text.Trim(),
                    Model = picker.ReadModel(),
                    Placement = placement with { Direction = RequiredInt(direction.Text, 0, byte.MaxValue) },
                    Visibility = condition is null && from is null && to is null && member is null ? null : new() { Variable = condition, EqualsValue = RequiredInt(equals.Text, int.MinValue, int.MaxValue), StoryMinimum = from, StoryMaximum = to, PartyMember = member },
                    Handlers = original?.Handlers ?? []
                };
                selected.SetNpc(saved);
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or NotSupportedException)
            {
                failure.Text = exception.Message;
                return false;
            }
        }
    }

    private Task EditNpcHandlerAsync(EditorDocument selected, FieldScriptActor npc, FieldScriptActorHandler? original, FieldScriptActorEvent? trigger)
    {
        return ShowNpcHandlerAsync(selected, npc, original, trigger, null);
    }

    private async Task ShowNpcHandlerAsync(EditorDocument selected, FieldScriptActor npc, FieldScriptActorHandler? original, FieldScriptActorEvent? trigger, EditorDialogueUse? focus)
    {
        EnsureVisualEdit();
        FieldScriptActorEvent[] kinds = Enum.GetValues<FieldScriptActorEvent>();
        ComboBox entry = new() { Name = "NpcTrigger", ItemsSource = kinds.Select(kind => kind switch { FieldScriptActorEvent.Initialize => T("On entry", "При входе"), FieldScriptActorEvent.Update => T("Update", "Во время посещения"), FieldScriptActorEvent.Talk => T("Talk", "При разговоре"), _ => T("Contact", "При контакте") }).Prepend(T("Named request", "Именованный запрос")).ToArray(), SelectedIndex = trigger is { } target ? Array.IndexOf(kinds, target) + 1 : 0, IsEnabled = original is null && trigger is null };
        TextBox name = new() { Name = "NpcHandlerName", Text = original?.Name ?? trigger?.ToString().ToLowerInvariant() ?? "", IsReadOnly = original is not null };
        CheckBox subroutine = new() { Name = "NpcSubroutine", Content = T("Shared subroutine (runs for caller)", "Общий обработчик в контексте вызывающего актёра"), IsChecked = original?.Subroutine ?? false };
        TextBlock restriction = Copy(T("Only a named request can run for its caller. Events run for this NPC.", "Только именованный запрос может выполняться от лица вызывающего актёра. События выполняет сам NPC."));
        entry.SelectionChanged += (_, _) => RefreshSubroutine();
        RefreshSubroutine();
        TextBox body = ActionTextEditor(original is null ? "" : EditorSceneActions.Format(original.Actions, original.AuthoringSource));
        body.Name = "NpcHandlerActions";
        FocusDialogueUse(body, focus);
        TextBlock failure = Copy("");
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Trigger", "Вход"), entry), Labeled(T("Handler name", "Имя обработчика"), name), subroutine, restriction, BuildActionPalette(selected, body), body, failure);
        form.Children.Add(new Expander { Header = T("Scene command reference", "Справочник команд сцены"), Content = Copy(EditorSceneActions.Reference) });
        if (await selected.EditFormAsync(() => EditorDialogs.FormAsync(this, text, T("NPC scene", "Сцена NPC"), form, Commit)))
        {
            await DraftChangedAsync();
        }

        void RefreshSubroutine()
        {
            subroutine.IsEnabled = entry.SelectedIndex == 0;
            restriction.IsVisible = !subroutine.IsEnabled;
            if (!subroutine.IsEnabled)
            {
                subroutine.IsChecked = false;
            }
        }

        bool Commit()
        {
            try
            {
                FieldScriptActorEvent? eventKind = entry.SelectedIndex > 0 ? kinds[entry.SelectedIndex - 1] : null;
                string stable = name.Text?.Trim() ?? "";
                if (!FieldScriptVariableState.ValidName(stable) || original is null && npc.Handlers.Any(candidate => candidate.Name == stable || eventKind is not null && candidate.Event == eventKind))
                {
                    throw new InvalidDataException("Choose a distinct stable handler name and entry.");
                }
                string source = body.Text ?? "";
                selected.SetNpcHandler(npc.Name, new() { Name = stable, Event = eventKind, Subroutine = subroutine.IsChecked == true, Actions = EditorSceneActions.Parse(source), AuthoringSource = source });
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or NotSupportedException)
            {
                failure.Text = exception.Message;
                return false;
            }
        }
    }
}
