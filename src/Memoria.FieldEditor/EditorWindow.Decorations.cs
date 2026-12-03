using Albeoris.Games.FF8.Jsm;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record DecorationChoice(FieldEditorDecoration TileGroup, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly ListBox decorationPicker = new() { MaxHeight = 350 };
    private readonly TextBlock decorationUnavailable = new();
    private TextBox? decorationSearch;
    private FieldEditorDecoration? selectedDecoration;
    private bool isolateDecoration;

    private Control BuildDecorationsPicker(TextBox sharedSearch)
    {
        decorationSearch = sharedSearch;
        sharedSearch.TextChanged += (_, _) => RefreshDecorations();
        decorationPicker.AddHandler(KeyDownEvent, (_, arguments) =>
        {
            if (arguments.Key == Key.Enter && decorationPicker.SelectedItem is DecorationChoice selected)
            {
                WhenReady(() => ChooseDecorationAsync(selected));
                arguments.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        decorationPicker.AddHandler(PointerReleasedEvent, (_, arguments) =>
        {
            if (decorationPicker.SelectedItem is DecorationChoice selected && arguments.InitialPressMouseButton == MouseButton.Left)
            {
                WhenReady(() => ChooseDecorationAsync(selected));
            }
        }, RoutingStrategies.Bubble);
        return new StackPanel { Spacing = 6, Children = { decorationUnavailable, decorationPicker } };
    }

    private void RefreshDecorations()
    {
        if (decorationSearch is null)
        {
            return;
        }
        string filter = decorationSearch.Text?.Trim() ?? "";
        DecorationChoice[] choices = document is { } selected && inspected?.FieldId == selected.Field.Id
            ? inspected.Decorations.Select(group => new DecorationChoice(group, DecorationLabel(selected, group.Layer, group.ModuleId, group.State, group.Depth)))
                .Where(choice => choice.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray()
            : [];
        decorationPicker.ItemsSource = choices;
        decorationUnavailable.Text = inspected is null
            ? T("Open the field preview to inspect its decorations.", "Откройте предпросмотр поля, чтобы увидеть декорации.")
            : T("No matching decoration.", "Подходящих декораций нет.");
        decorationUnavailable.IsVisible = choices.Length == 0;
    }

    private async Task ChooseDecorationAsync(DecorationChoice selected)
    {
        objectChooser.Hide();
        selectedDecoration = selected.TileGroup;
        await NavigateWorkspaceAsync(EditorWorkspaceMode.Field);
        viewport.Target = null;
        viewport.CanDragTarget = false;
        viewport.CanRotateTarget = false;
        viewport.Facing = null;
        await PreviewDecorationAsync();
    }

    private Control? CreateDecorationInspector()
    {
        if (selectedDecoration is not { } group || document is not { } selected || inspected?.FieldId != selected.Field.Id)
        {
            return null;
        }
        StackPanel controls = new() { Spacing = 6 };
        controls.Children.Add(Heading(selected.Field.DecorationName(group.ModuleId, text)));
        controls.Children.Add(Copy(DecorationLabel(selected, group.Layer, group.ModuleId, group.State, group.Depth)));
        controls.Children.Add(Copy($"{group.TileCount} · {T("Tiles", "Тайлы")}"));

        ComboBox states = new() { ItemsSource = inspected.Decorations.Where(entry => entry.ModuleId == group.ModuleId).Select(entry => entry.State).Distinct().Order().ToArray(), SelectedItem = group.State };
        states.SelectionChanged += (_, _) =>
        {
            if (states.SelectedItem is int state && state != group.State)
            {
                FieldEditorDecoration next = inspected.Decorations.Where(item => item.ModuleId == group.ModuleId && item.State == state)
                    .OrderBy(item => item.Layer != group.Layer).ThenBy(item => item.Depth != group.Depth).First();
                WhenReady(async () =>
                {
                    selectedDecoration = next;
                    RefreshInspector();
                    await PreviewDecorationAsync();
                });
            }
        };
        controls.Children.Add(Labeled(T("Preview frame", "Кадр предпросмотра"), states));
        CheckBox isolate = new() { Content = T("Isolate module", "Изолировать модуль"), IsChecked = isolateDecoration };
        isolate.IsCheckedChanged += (_, _) => WhenReady(async () =>
        {
            isolateDecoration = isolate.IsChecked == true;
            await PreviewDecorationAsync();
        });
        controls.Children.Add(isolate);

        FieldBackgroundPatch address = new() { Layer = group.Layer, ModuleId = group.ModuleId, State = group.State, Depth = group.Depth, Visible = true };
        FieldBackgroundPatch? change = selected.Presentation.Background(address);
        controls.Children.Add(Row(
            Action(T("Show", "Показать"), () => SetDecorationVisibilityAsync(selected, address, true)),
            Action(T("Hide", "Скрыть"), () => SetDecorationVisibilityAsync(selected, address, false))));
        if (change is not null)
        {
            controls.Children.Add(Copy(change.Visible ? T("Shown by this package", "Видимость задана пакетом") : T("Hidden by this package", "Скрыто пакетом")));
            controls.Children.Add(Action(T("Restore original visibility", "Вернуть исходную видимость"), () => SetDecorationVisibilityAsync(selected, address, null)));
        }
        controls.Children.Add(Action(T("Preview whole draft", "Предпросмотр всего черновика"), PreviewDecorationDraftAsync));

        IReadOnlyList<EditorDecorationAction> actions = selected.Field.DecorationActions(group.ModuleId);
        if (actions.Count > 0)
        {
            controls.Children.Add(Heading(T("Module handlers", "Обработчики модуля")));
            foreach (EditorDecorationAction action in actions)
            {
                controls.Children.Add(DecorationAction(selected, group, action));
            }
        }
        return controls;
    }

    private Control DecorationAction(EditorDocument selected, FieldEditorDecoration group, EditorDecorationAction action)
    {
        string name = action.Opcode switch
        {
            Jsm.Opcode.BGANIMESPEED => T("Playback speed", "Скорость воспроизведения"),
            Jsm.Opcode.BGANIME or Jsm.Opcode.RBGANIME or Jsm.Opcode.RBGANIMELOOP => T("Playback range", "Диапазон кадров"),
            _ => action.Opcode.ToString()
        };
        string handlerLabel = action.Handler.Symbol ?? $"{T("Handler", "Обработчик")} {action.Handler.Slot}";
        StackPanel panel = new() { Spacing = 3 };
        panel.Children.Add(Copy($"{handlerLabel} · {name}"));
        if (action.LiteralSite is { } values && action.Opcode is Jsm.Opcode.BGANIMESPEED or Jsm.Opcode.BGANIME or Jsm.Opcode.RBGANIME or Jsm.Opcode.RBGANIMELOOP)
        {
            TextBox[] inputs = Enumerable.Range(0, values.Arguments.Count).Select(index => IntegerBox(selected.Value(values, index))).ToArray();
            panel.Children.Add(Row(inputs));
            panel.Children.Add(Action(T("Apply", "Применить"), async () =>
            {
                EnsureVisualEdit();
                int[] next = inputs.Select(input => int.TryParse(input.Text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value) ? value : -1).ToArray();
                int[] states = inspected!.Decorations.Where(item => item.ModuleId == group.ModuleId).Select(item => item.State).Distinct().ToArray();
                if (action.Opcode == Jsm.Opcode.BGANIMESPEED ? next[0] is < 1 or > short.MaxValue : next.Any(value => !states.Contains(value)))
                {
                    throw new InvalidDataException(T("Choose a positive playback speed or two installed endpoint frames.", "Выберите положительную скорость или два существующих крайних кадра."));
                }
                selected.SetValues(values, next);
                await DraftChangedAsync();
            }));
        }
        panel.Children.Add(Action(T("Open in code", "Открыть в коде"), () => NavigateWorkspaceAsync(EditorWorkspaceMode.Code, action.Handler, operation: action.Operation)));
        return panel;
    }

    private void AppendDecorationChanges(EditorDocument selected)
    {
        foreach (FieldBackgroundPatch patch in selected.Presentation.Backgrounds)
        {
            var group = inspected?.Decorations.FirstOrDefault(item => item.Layer == patch.Layer && item.ModuleId == patch.ModuleId && item.State == patch.State && (patch.Depth is null || item.Depth == patch.Depth));
            string label = DecorationLabel(selected, patch.Layer, patch.ModuleId, patch.State, patch.Depth);
            changesBody.Children.Add(Copy(label));
            if (group is not null)
            {
                changesBody.Children.Add(Row(Action(T("Select", "Выбрать"), () => ChooseDecorationAsync(new(group, label))), Action(T("Restore original", "Вернуть исходное"), () => SetDecorationVisibilityAsync(selected, patch, null))));
            }
        }
    }

    private string DecorationLabel(EditorDocument selected, int layer, int module, int state, int? depth)
    {
        string name = selected.Field.DecorationName(module, text);
        return $"{name} · {T("Layer", "Слой")} {layer} · {T("Frame", "Кадр")} {state}" + (depth is int position ? $" · {T("Depth", "Глубина")} {position}" : "");
    }

    private async Task SetDecorationVisibilityAsync(EditorDocument selected, FieldBackgroundPatch address, bool? visible)
    {
        EnsureVisualEdit();
        selected.SetDecoration(address, visible);
        await DraftChangedAsync();
    }

    private async Task PreviewDecorationDraftAsync()
    {
        EnsureVisualEdit();
        isolateDecoration = false;
        previewMode.SelectedIndex = 0;
        await StartPreviewAsync();
    }

    private Task PreviewDecorationAsync()
    {
        return host is { } current && !playing && selectedDecoration is { } group
            ? current.PreviewDecorationAsync(new(group.ModuleId, group.State, isolateDecoration), lifetime.Token)
            : Task.CompletedTask;
    }

    private void ClearDecorationSelection()
    {
        bool clearPreview = selectedDecoration is not null;
        selectedDecoration = null;
        isolateDecoration = false;
        if (clearPreview && host is { } current && !playing)
        {
            _ = ClearDecorationPreviewAsync(current);
        }
    }

    private async Task ClearDecorationPreviewAsync(FieldEditorPlayHost current)
    {
        try
        {
            await current.PreviewDecorationAsync(null, lifetime.Token);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException || current != host)
        {
        }
    }
}
