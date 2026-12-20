using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record ErrorLocation(EditorDocument Document, int? Line, EditorHandler? Handler, EditorSite? Site, string? Actor);

    private readonly TextBox errorMessage = new() { Name = "EditorError", IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 120 };
    private readonly Button errorTarget = new() { Name = "ErrorTarget" };
    private readonly Border errorPanel = new() { IsVisible = false };
    private ErrorLocation? errorLocation;

    private Control BuildErrorPanel()
    {
        errorTarget.Click += (_, _) => WhenReady(GoToErrorAsync);
        Button copy = new() { Content = T("Copy", "Копировать") };
        copy.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard)
            {
                try
                {
                    await clipboard.SetTextAsync(errorMessage.Text ?? "");
                }
                catch (Exception exception)
                {
                    SetStatus(exception.Message);
                }
            }
        };
        Button dismiss = new() { Content = T("Dismiss", "Закрыть") };
        dismiss.Click += (_, _) => ClearError();
        WrapPanel commands = new() { ItemSpacing = 6, Children = { Heading(T("Error", "Ошибка")), errorTarget, copy, dismiss } };
        errorPanel.Background = PanelBackground;
        errorPanel.Padding = new Thickness(10, 4);
        errorPanel.Child = new StackPanel { Spacing = 4, Children = { commands, errorMessage } };
        return errorPanel;
    }

    private void ClearError()
    {
        errorLocation = null;
        errorMessage.Text = "";
        errorPanel.IsVisible = false;
    }

    private void ReportError(string message)
    {
        int? line = pendingSource is not null ? SourceErrorLine(message) : null;
        errorLocation = document is { } selected ? new(selected, line, handler, site, SelectedNpc?.Name) : null;
        errorTarget.IsVisible = errorLocation is not null;
        errorTarget.IsEnabled = !playing && !operationRunning;
        errorTarget.Content = line.HasValue ? T($"Go to line {line}", $"К строке {line}") : T("Show context", "К месту ошибки");
        errorMessage.Text = message;
        errorPanel.IsVisible = true;
    }

    private async Task GoToErrorAsync()
    {
        if (errorLocation is not { } target || !documents.TryGetValue(target.Document.Field.Id, out EditorDocument? saved) || saved != target.Document)
        {
            SetStatus(T("The original document is no longer open.", "Исходный документ уже закрыт."));
            return;
        }
        if (document != saved)
        {
            refreshing = true;
            fields.ItemsSource = fieldCatalog;
            fields.SelectedItem = fieldCatalog.First(field => field.Id == saved.Field.Id);
            refreshing = false;
            await ChooseFieldAsync();
            if (document != saved)
            {
                return;
            }
        }
        if (target.Line is int line)
        {
            sourceMode.SelectedIndex = 0;
            await NavigateWorkspaceAsync(EditorWorkspaceMode.Code);
            SelectSourceLine(line);
            sourceEditor.Focus();
        }
        else if (target.Actor is { } actor && saved.Npcs.Any(item => item.Name == actor))
        {
            await SelectAuthoredActorAsync(saved.Mod?.Id ?? "editor-draft", actor);
        }
        else
        {
            inspectorVisible = true;
            ClearDecorationSelection();
            await NavigateWorkspaceAsync(EditorWorkspaceMode.Field, target.Handler, target.Site);
        }
    }

    internal static int? SourceErrorLine(string message)
    {
        Match number = Regex.Match(message, @"(?:\((?<line>\d+),\d+\)|\bline (?<line>\d+)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return number.Success && int.TryParse(number.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int line) && line > 0 ? line : null;
    }

    private void SelectSourceLine(int line)
    {
        string code = sourceEditor.Text ?? "";
        int start = 0;
        for (int current = 1; current < line; current++)
        {
            int newline = code.IndexOf('\n', start);
            if (newline < 0)
            {
                return;
            }
            start = newline + 1;
        }
        int end = code.IndexOf('\n', start);
        SelectSourceRange(start, end < 0 ? code.Length : end);
    }
}
