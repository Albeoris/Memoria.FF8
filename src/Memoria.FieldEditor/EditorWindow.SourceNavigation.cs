using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private EditorSourceMap? sourceMap;
    private int? authoredCodeLine;

    private async Task OpenAuthoredCodeAsync(EditorHandler owner, FieldScriptEdit edit, int line)
    {
        sourceMode.SelectedIndex = 0;
        authoredCodeLine = Math.Max(0, line);
        try
        {
            await OpenCodeAsync(owner, edit.Operation);
        }
        finally
        {
            authoredCodeLine = null;
        }
    }

    private async Task NavigateFromSourceAsync(EditorWorkspaceMode mode, bool requireSelection = false)
    {
        if (!showingCode || document is not { } selected)
        {
            await NavigateWorkspaceAsync(mode);
            return;
        }
        int caret = Math.Min(sourceEditor.SelectionStart, sourceEditor.SelectionEnd);
        string? submitted = sourceMode.SelectedIndex == 0 ? pendingSource : null;
        if (submitted is not null)
        {
            if (!requireSelection)
            {
                await NavigateWorkspaceAsync(mode);
                SetStatus(T("Apply your source edits to navigate to the new commands.", "Примените правки кода, чтобы перейти к новым командам."));
                return;
            }
            await ApplySourceAsync();
        }
        EditorSourceTarget? hit = submitted is null ? sourceMap?.Target(caret) : await Task.Run(() => sourceMap?.Target(caret, submitted), lifetime.Token);
        if (hit is not null && sourceMap?.ActorName(hit.Script) is { } actor)
        {
            await SelectAuthoredActorAsync(selected.Mod?.Id ?? "editor-draft", actor);
            if (mode == EditorWorkspaceMode.Cutscene)
            {
                SetStatus(T("Package handlers are edited in NPC properties.", "Обработчики мода редактируются в свойствах NPC."));
            }
            return;
        }
        if (hit is null || (uint)hit.Script >= selected.Field.Handlers.Count)
        {
            if (!requireSelection)
            {
                await NavigateWorkspaceAsync(mode);
            }
            else
            {
                SetStatus(T("Select a command in a field handler.", "Выберите команду обработчика поля."));
            }
            return;
        }

        EditorHandler owner = selected.Field.Handlers[hit.Script];
        EditorSite? target = hit.Edit is null ? null : selected.Field.FindSite(hit.Edit);
        target ??= selected.Field.Sites.FirstOrDefault(item => item.ScriptPointer == hit.Script && item.Start <= hit.Operation && hit.Operation <= item.Operation);
        ClearDecorationSelection();
        navigationSearch.Text = "";
        selectedScene = null;
        browsingScenes = false;
        inspectorVisible = true;
        if (mode == EditorWorkspaceMode.Field)
        {
            await NavigateWorkspaceAsync(mode, owner, target);
            return;
        }
        sceneSearch.Text = "";
        await NavigateWorkspaceAsync(mode, owner, target);
        SceneChoice[] choices = sceneEntries.Items.OfType<SceneChoice>().ToArray();
        if (hit.Edit is { Title: not null } edit && choices.FirstOrDefault(choice => choice.Edit == edit) is { } authored)
        {
            FocusChoice(authored with { Line = hit.Line });
            return;
        }
        foreach (SceneChoice candidate in choices.Where(choice => choice.Edit is null && (choice.Scene.Entry == owner || choice.Scene.Participants.Contains(owner))))
        {
            EditorSceneStep? step = selected.Field.ReadSceneSteps(candidate.Scene, owner).FirstOrDefault(item => item.Start <= hit.Operation && hit.Operation <= item.Operation);
            if (step is not null)
            {
                FocusChoice(candidate with { Step = step });
                return;
            }
        }
        SetStatus(T("No scene action corresponds to this command.", "У этой команды нет соответствующего действия в катсцене."));

        void FocusChoice(SceneChoice choice)
        {
            lastScene[selected.Field.Id] = choice.Scene.Key;
            fillingSceneEntries = true;
            sceneEntries.SelectedItem = choices.First(entry => entry.Scene.Key == choice.Scene.Key);
            fillingSceneEntries = false;
            ShowSceneMatch(selected, choice);
        }
    }
}
