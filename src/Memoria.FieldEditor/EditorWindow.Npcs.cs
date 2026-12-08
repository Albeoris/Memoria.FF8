using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private Task CreateNpcAsync(FieldEditorPick hit)
    {
        EnsureVisualEdit();
        return document is { } selected ? EditNpcAsync(selected, null, EditorDocument.ActorPlacement(hit, 0)) : Task.CompletedTask;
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
        result.Children.Add(Heading(npc.DisplayName ?? npc.Name));
        if (npc.Placement is { } placement)
        {
            result.Children.Add(Copy($"{npc.Name} · {T("Triangle", "Треугольник")} {placement.Triangle} ({placement.X}, {placement.Y}, {placement.Z})"));
            string package = selected.Mod?.Id ?? "editor-draft";
            if (inspected?.Actors.FirstOrDefault(actor => actor.Package == package && actor.Name == npc.Name) is { } actor)
            {
                result.Children.Add(BuildActorPreview(actor));
            }
            result.Children.Add(Action(T("Name, model and visibility…", "Имя, модель и видимость…"), () => EditNpcAsync(selected, npc, placement)));
        }
        else
        {
            result.Children.Add(Copy($"{npc.Name} · {T("Script-only actor", "Скриптовый актёр")}"));
        }
        result.Children.Add(Action(T("Talk…", "При разговоре…"), () => EditNpcHandlerAsync(selected, npc, npc.Handlers.FirstOrDefault(body => body.Event == FieldScriptActorEvent.Talk), FieldScriptActorEvent.Talk)));
        foreach (FieldScriptActorHandler body in npc.Handlers.Where(body => body.Event != FieldScriptActorEvent.Talk))
        {
            result.Children.Add(Action(body.Name, () => EditNpcHandlerAsync(selected, npc, body, body.Event)));
        }
        result.Children.Add(Action(T("New handler…", "Новый обработчик…"), () => EditNpcHandlerAsync(selected, npc, null, null)));
        result.Children.Add(Action(T("Remove NPC…", "Удалить NPC…"), async () =>
        {
            EnsureVisualEdit();
            if (await EditorDialogs.ConfirmAsync(this, text, T("Remove NPC", "Удалить NPC"), npc.DisplayName ?? npc.Name, T("Remove", "Удалить")))
            {
                selected.RemoveNpc(npc.Name);
                await DraftChangedAsync();
            }
        }));
        return result;
    }

    private async Task EditNpcAsync(EditorDocument selected, FieldScriptActor? original, FieldScriptActorPlacement placement)
    {
        EnsureVisualEdit();
        string nextName = Enumerable.Range(1, ushort.MaxValue).Select(value => $"npc_{value}").First(name => selected.Npcs.All(item => item.Name != name));
        TextBox key = new() { Name = "NpcKey", Text = original?.Name ?? nextName, IsReadOnly = original is not null };
        TextBox display = new() { Name = "NpcDisplayName", Text = original?.DisplayName ?? "" };
        FieldScriptActorModel? originalModel = original?.Model;
        int fieldId = originalModel?.FieldId ?? selected.Field.Id;
        TextBox donor = IntegerBox(fieldId);
        ComboBox models = new() { Name = "NpcModel" };
        FieldEditorModel[] available = [];
        TextBox idle = IntegerBox(originalModel?.IdleAnimation ?? 0), walk = IntegerBox(originalModel?.WalkAnimation ?? 1), run = IntegerBox(originalModel?.RunAnimation ?? 2);
        TextBox direction = IntegerBox(placement.Direction);
        TextBox storyMinimum = new() { Text = original?.Visibility?.StoryMinimum?.ToString(CultureInfo.InvariantCulture) };
        TextBox storyMaximum = new() { Text = original?.Visibility?.StoryMaximum?.ToString(CultureInfo.InvariantCulture) };
        TextBox party = new() { Text = original?.Visibility?.PartyMember?.ToString(CultureInfo.InvariantCulture) };
        string[] globals = selected.Patch.Variables.Where(item => item.Scope == FieldScriptVariableScope.Global).Select(item => item.Name).Prepend("").ToArray();
        ComboBox variable = new() { ItemsSource = globals.Select(item => item.Length > 0 ? item : T("Always", "Без условия")).ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(globals, original?.Visibility?.Variable ?? "")) };
        TextBox equals = IntegerBox(original?.Visibility?.EqualsValue ?? 1);
        TextBlock failure = Copy("");
        LoadModels(fieldId, originalModel?.ModelId);
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Stable ID", "Постоянный ID"), key), Labeled(T("Displayed name", "Имя на экране"), display),
            Row(Labeled(T("Model donor field", "Поле-источник модели"), donor), Action(T("Load models", "Загрузить модели"), () =>
            {
                try
                {
                    int sourceField = RequiredInt(donor.Text, 0, ushort.MaxValue);
                    LoadModels(sourceField, null);
                    fieldId = sourceField;
                    failure.Text = "";
                }
                catch (Exception exception) when (exception is FileNotFoundException or InvalidDataException or ArgumentException or NotSupportedException)
                {
                    failure.Text = exception.Message;
                }
                return Task.CompletedTask;
            })), Labeled(T("Installed model", "Модель игры"), models), Row(Labeled(T("Idle clip", "Покой"), idle), Labeled(T("Walk clip", "Шаг"), walk), Labeled(T("Run clip", "Бег"), run), Labeled(T("Direction", "Направление"), direction)),
            Row(Labeled(T("Story from", "Сюжет от"), storyMinimum), Labeled(T("to", "до"), storyMaximum), Labeled(T("Party member", "Участник отряда"), party)), Row(Labeled(T("Global visibility condition", "Глобальное условие видимости"), variable), Labeled(T("Equals", "Равно"), equals)), failure);
        models.SelectionChanged += (_, _) =>
        {
            if (models.SelectedIndex >= 0 && available[models.SelectedIndex].AnimationFrames.Length is int count)
            {
                idle.Text = "0";
                walk.Text = count > 1 ? "1" : "0";
                run.Text = count > 2 ? "2" : "0";
            }
        };
        FieldScriptActor? saved = null;
        if (await EditorDialogs.FormAsync(this, text, original is null ? T("Add NPC here", "Добавить NPC здесь") : T("NPC properties", "Свойства NPC"), form, Commit))
        {
            await DraftChangedAsync();
            if (saved is not null && selected.Mod is { } mod)
            {
                await SelectAuthoredActorAsync(mod.Id, saved.Name);
            }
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
                if (models.SelectedIndex < 0 || RequiredInt(donor.Text, 0, ushort.MaxValue) != fieldId)
                {
                    throw new InvalidDataException("Load the installed donor field and choose a model.");
                }
                FieldEditorModel model = available[models.SelectedIndex];
                int lastClip = Math.Min(byte.MaxValue, model.AnimationFrames.Length - 1);
                string? condition = variable.SelectedIndex > 0 ? globals[variable.SelectedIndex] : null;
                int? from = OptionalInt(storyMinimum.Text, 0, ushort.MaxValue), to = OptionalInt(storyMaximum.Text, 0, ushort.MaxValue), member = OptionalInt(party.Text, 0, byte.MaxValue - 1);
                saved = new()
                {
                    Name = actorName,
                    DisplayName = string.IsNullOrWhiteSpace(display.Text) ? null : display.Text.Trim(),
                    Model = new() { FieldId = fieldId == selected.Field.Id ? null : fieldId, ModelId = model.Id, IdleAnimation = RequiredInt(idle.Text, 0, lastClip), WalkAnimation = RequiredInt(walk.Text, 0, lastClip), RunAnimation = RequiredInt(run.Text, 0, lastClip) },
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

        void LoadModels(int donorId, int? modelId)
        {
            available = assets?.LoadField(donorId).Models.Select((model, index) => new FieldEditorModel(index, model.Name, model.Animations.Select(animation => animation.Frames.Count).ToArray())).Where(model => model.AnimationFrames.Length > 0).ToArray() ?? [];
            models.ItemsSource = available.Select(model => $"{model.Id} · {model.Name}").ToArray();
            models.SelectedIndex = modelId is int id ? Math.Max(0, Array.FindIndex(available, item => item.Id == id)) : 0;
        }
    }

    private async Task EditNpcHandlerAsync(EditorDocument selected, FieldScriptActor npc, FieldScriptActorHandler? original, FieldScriptActorEvent? trigger)
    {
        EnsureVisualEdit();
        FieldScriptActorEvent[] kinds = Enum.GetValues<FieldScriptActorEvent>();
        ComboBox entry = new() { ItemsSource = kinds.Select(kind => kind switch { FieldScriptActorEvent.Initialize => T("On entry", "При входе"), FieldScriptActorEvent.Update => T("Update", "Во время посещения"), FieldScriptActorEvent.Talk => T("Talk", "При разговоре"), _ => T("Contact", "При контакте") }).Prepend(T("Named request", "Именованный запрос")).ToArray(), SelectedIndex = trigger is { } target ? Array.IndexOf(kinds, target) + 1 : 0, IsEnabled = original is null && trigger is null };
        TextBox name = new() { Text = original?.Name ?? trigger?.ToString().ToLowerInvariant() ?? "", IsReadOnly = original is not null };
        CheckBox subroutine = new() { Content = T("Shared subroutine (runs for caller)", "Общий обработчик в контексте вызывающего актёра"), IsChecked = original?.Subroutine ?? false };
        TextBox body = ActionTextEditor(original is null ? "" : EditorSceneActions.Format(original.Actions));
        body.Name = "NpcHandlerActions";
        TextBlock failure = Copy("");
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Trigger", "Вход"), entry), Labeled(T("Handler name", "Имя обработчика"), name), subroutine, BuildActionPalette(selected, body), body, failure);
        form.Children.Add(new Expander { Header = T("Scene command reference", "Справочник команд сцены"), Content = Copy(EditorSceneActions.Reference) });
        if (await EditorDialogs.FormAsync(this, text, T("NPC scene", "Сцена NPC"), form, Commit))
        {
            await DraftChangedAsync();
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
                selected.SetNpcHandler(npc.Name, new() { Name = stable, Event = eventKind, Subroutine = eventKind is null && subroutine.IsChecked == true, Actions = EditorSceneActions.Parse(body.Text ?? "") });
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
