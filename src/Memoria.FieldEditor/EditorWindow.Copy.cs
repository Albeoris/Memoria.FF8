using Avalonia.Controls;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private async Task CopyModToAsync(EditorMod current, string root)
    {
        int dirty = UnsavedDocuments().Length;
        bool includeDrafts = false;
        if (dirty > 0)
        {
            CheckBox include = new() { Name = "IncludeDrafts", Content = T($"Save drafts in the copy (fields: {dirty})", $"Сохранить черновики в копии (полей: {dirty})"), IsChecked = true };
            StackPanel form = EditorDialogs.FormColumn(Copy(current.CopyDestination(root)), include, Copy(T("The editor will switch to the copy. If you clear this option, drafts will stay open and unsaved.", "Редактор переключится на копию. Если снять флажок, черновики останутся открытыми и несохранёнными.")));
            form.MaxWidth = 540;
            if (!await EditorDialogs.FormAsync(this, text, T("Copy mod", "Копировать мод"), form, () => true))
            {
                return;
            }
            includeDrafts = include.IsChecked == true;
            if (includeDrafts)
            {
                await ApplySourceAsync();
            }
        }
        EditorDocument[] open = documents.Values.ToArray();
        (EditorMod copy, int saved) = await Task.Run(() => EditorDocument.CopyPackage(current, root, open, includeDrafts), lifetime.Token);
        await ChangePackageAsync(copy, keepDrafts: true);
        RefreshDocument();
        SetStatus(T($"Mod copied to {copy.Directory}. Fields saved from drafts: {saved}.", $"Мод скопирован в {copy.Directory}. Сохранено полей из черновиков: {saved}."));
    }
}
