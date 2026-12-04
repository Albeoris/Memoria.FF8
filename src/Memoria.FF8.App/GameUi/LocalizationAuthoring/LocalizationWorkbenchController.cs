using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Collections.Concurrent;
using Memoria.FF8.Localization.Authoring;
using Memoria.FF8.Ui;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.GameUi;

public sealed record LocalizationWorkbenchLanguage(string Id, string Label, string? Text, bool IsTarget = false, bool IsSourceReference = false, bool IsScriptBase = false);
public sealed record LocalizationWorkbenchControlHit(string Id, string Text, UiRect Bounds);
public sealed record LocalizationWorkbenchWorkspace(float Width, float Height, bool Expanded, float OffsetX = 0, float OffsetY = 0, int Language = 0);
public enum LocalizationJournalTab { Dialogues, Changes }
public enum LocalizationSearchMode { Substring, Wildcard, Regex }

/// <summary>Presentation and input ownership for the authoring overlay; commits are delegated to its editing session.</summary>
public sealed class LocalizationWorkbenchController : IDisposable
{
    private readonly List<(string Id, UiRect Bounds, Action Click)> buttons = [];
    private string? controllerButtonId;
    private IReadOnlyList<LocalizationWorkbenchLanguage> languages = [];
    private IReadOnlyList<LocalizationWorkbenchLanguage> journalLanguages = [];
    private bool disposed;
    private readonly List<LocalizationObservation> observations = [];
    private readonly List<LocalizationChange> changes = [];
    private readonly ConcurrentQueue<(LocalizationEditingSession Session, LocalizationCommitResult? Result, Exception? Error)> completedSaves = new();
    private Func<string, IReadOnlyList<string>>? validate;
    private int language;
    private int targetCaret;
    private int targetSelection;
    private UiEditorState? targetState;
    private bool confirmArmed = true;
    private bool journalFocus;
    private string projectLabel = "";
    private string status = "";
    private UiRect editorBounds;
    private UiRect journalBounds;
    private float layoutScale = 1;
    private float layoutX;
    private float layoutY;
    private int editorButtonCount;
    private LocalizationConflictPane? conflictPane;
    private bool draggingJournal;
    private bool resizingJournal;
    private bool selectingText;
    private float dragX;
    private float dragY;
    private float journalOffsetX;
    private float journalOffsetY;
    public bool DisableRequested { get; private set; }
    public Action? Disabled { get; set; }
    public Action? DisableCancelled { get; set; }
    public Action? SelectProjectRequested { get; set; }
    public Action? BeginOriginAdjustmentRequested { get; set; }
    public Action<int, int>? AdjustOriginRequested { get; set; }
    public Action? ResetOriginRequested { get; set; }
    public string SourceRoleBadge { get; set; } = "";
    public bool PositionSupported { get; set; }
    public bool SystemTemplate { get; set; }
    public string NativeDictionaryLanguage { get; set; } = "en";
    public bool RequestDisable()
    {
        if (Session?.Mode == LocalizationSessionMode.Saving)
        {
            status = T("saving", "Saving Target — wait for the transaction to finish.");
            return false;
        }
        if (IsEditing && (Session!.IsDirty || Session.Conflict is not null))
        {
            DisableRequested = true;
            status = T("disable.dirty", "Unsaved Target: Preview/Save, Discard, or Cancel closing.");
            return false;
        }
        FinishDisable();
        return true;
    }
    private void FinishDisable()
    {
        if (IsEditing)
        {
            Session!.Cancel();
        }
        PreviewChanged?.Invoke(null);
        DisableRequested = false;
        Enabled = false;
        Disabled?.Invoke();
    }
    public void DiscardAndDisable()
    {
        if (Session?.Mode != LocalizationSessionMode.Saving)
        {
            FinishDisable();
        }
    }
    public void CancelDisable()
    {
        DisableRequested = false;
        DisableCancelled?.Invoke();
    }
    private readonly UiMultilineEditor searchEditor = new();
    public LocalizationWorkbenchController()
    {
        Editor.BeforeEdit = EnsureTarget;
        Editor.Changed = DraftChanged;
        searchEditor.Changed = () => Search = searchEditor.Text;
    }
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        searchCancellation?.Cancel();
        searchCancellation?.Dispose();
        searchCancellation = null;
        searchTask = null;
        searchAfter = 0;
    }
    public void SetJournalLanguages(IReadOnlyList<LocalizationWorkbenchLanguage> tabs)
    {
        journalLanguages = tabs.ToArray();
        JournalLanguage = Math.Clamp(JournalLanguage, 0, Math.Max(0, journalLanguages.Count - 1));
        journalRevision++;
    }
    public IReadOnlyList<LocalizationWorkbenchLanguage> JournalLanguages => journalLanguages;
    public int PreviewPage { get; private set; }
    public int PreviewPageCount { get; private set; } = 1;
    public int PreviewChoice { get; private set; }
    public IReadOnlyList<string> PreviewChoices { get; private set; } = [];
    public Action<int>? PreviewPageRequested { get; set; }
    public Action<int>? PreviewChoiceRequested { get; set; }
    public void SetPreviewPages(int count, IReadOnlyList<string>? choices = null)
    {
        PreviewPageCount = Math.Max(1, count);
        PreviewPage = Math.Clamp(PreviewPage, 0, PreviewPageCount - 1);
        PreviewChoices = choices?.ToArray() ?? [];
        PreviewChoice = Math.Clamp(PreviewChoice, 0, Math.Max(0, PreviewChoices.Count - 1));
    }
    public void BrowsePreviewPage(int delta)
    {
        if (Session?.Mode != LocalizationSessionMode.Preview)
        {
            return;
        }
        PreviewPage = Math.Clamp(PreviewPage + delta, 0, PreviewPageCount - 1);
        PreviewPageRequested?.Invoke(PreviewPage);
    }
    public void BrowsePreviewChoice(int delta)
    {
        if (Session?.Mode != LocalizationSessionMode.Preview || PreviewChoices.Count == 0)
        {
            return;
        }
        PreviewChoice = Math.Clamp(PreviewChoice + delta, 0, PreviewChoices.Count - 1);
        PreviewChoiceRequested?.Invoke(PreviewChoice);
    }
    public bool Enabled { get; set; }
    public bool PickText { get; set; } = true;
    public bool PreviewSelectedMod { get; set; } = true;
    public string? SelectedProjectId { get; set; }
    public void InvalidateJournal() => journalRevision++;
    public bool JournalExpanded { get; set; }
    public float JournalWidth { get; set; } = 600;
    public float JournalHeight { get; set; } = 320;
    public LocalizationJournalTab JournalTab { get; set; }
    public LocalizationSearchMode SearchMode { get; set; }
    public string Search { get; set; } = "";
    public bool SearchCaseSensitive { get; set; }
    private CancellationTokenSource? searchCancellation;
    private Task<JournalSearchResult>? searchTask;
    private string searchSignature = "";
    private long searchAfter;
    private long journalRevision;
    private LocalizationObservation[] matchingObservations = [];
    private LocalizationChange[] matchingChanges = [];
    public int JournalResultCount => matchingObservations.Length;
    public double LastSearchMilliseconds { get; private set; }
    public bool SearchPending => searchTask is not null || searchAfter != 0;
    private sealed record JournalSearchResult(LocalizationObservation[] Observations, LocalizationChange[] Changes, string? Error, double Milliseconds);
    public void LoadHistory(IEnumerable<LocalizationChange> history)
    {
        changes.Clear();
        changes.AddRange(history);
        journalRevision++;
    }
    public IReadOnlyList<LocalizationChange> ReadHistory() => changes.ToArray();
    public LocalizationWorkbenchWorkspace ReadWorkspace() => new(JournalWidth, JournalHeight, JournalExpanded, journalOffsetX, journalOffsetY, JournalLanguage);
    public void LoadWorkspace(LocalizationWorkbenchWorkspace workspace)
    {
        ResizeJournal(workspace.Width, workspace.Height);
        JournalExpanded = workspace.Expanded;
        journalOffsetX = float.IsFinite(workspace.OffsetX) ? workspace.OffsetX : 0;
        journalOffsetY = float.IsFinite(workspace.OffsetY) ? workspace.OffsetY : 0;
        JournalLanguage = Math.Max(0, workspace.Language);
    }
    public string? SearchError { get; private set; }
    public int JournalLanguage { get; private set; }
    public int JournalScroll { get; set; }
    public LocalizationEditingSession? Session { get; private set; }
    public bool IsEditing => Session is not null && Session!.Mode != LocalizationSessionMode.Closed;
    public bool CapturesSimulation => IsEditing;
    public bool OwnsKeyboard => IsEditing || journalFocus && JournalExpanded;
    public void BlurJournal() => journalFocus = false;
    public UiRect EditorBounds => ToOutput(editorBounds);
    public UiRect JournalBounds => ToOutput(journalBounds);
    public float TextScale { get; set; } = 1;
    public int EditorLanguage => language;
    public IReadOnlyList<LocalizationWorkbenchLanguage> EditorLanguages => languages;
    public string Status => status;
    public Func<string, string, string?, AuthoringCompatibilityReport>? CompatibilityReporter { get; set; }
    public Func<string>? CompatibilityRevision { get; set; }
    private (Func<string, string, string?, AuthoringCompatibilityReport>? Reporter, string Text, int Language, string Revision)? compatibilityCacheKey;
    private AuthoringCompatibilityReport? cachedCompatibilityReport;
    public AuthoringCompatibilityReport? CompatibilityReport
    {
        get
        {
            if (!IsEditing)
            {
                return null;
            }
            if (CompatibilityReporter is null)
            {
                _ = validate?.Invoke(Session!.Draft.Present ? Session.Draft.Text ?? "" : "");
            }
            var key = (CompatibilityReporter, Editor.Text, language, CompatibilityRevision?.Invoke() ?? "");
            if (compatibilityCacheKey != key)
            {
                cachedCompatibilityReport = CompatibilityReporter?.Invoke(Editor.Text, language == 0 ? "Target" : "Reference", language == 0 ? null : languages[language].Id);
                compatibilityCacheKey = key;
            }
            return cachedCompatibilityReport;
        }
    }
    public IReadOnlyList<LocalizationWorkbenchControlHit> ControlHits => controlHits;
    private readonly List<LocalizationWorkbenchControlHit> controlHits = [];
    public UiMultilineEditor Editor { get; } = new();
    public Task? PendingSave { get; private set; }
    public Func<string, string, string>? Localize { get; set; }
    public Action<string?>? PreviewChanged { get; set; }
    public Action<LocalizationCommitResult>? Saved { get; set; }
    public Action? Cancelled { get; set; }
    public Action<LocalizationObservation>? OpenObservation { get; set; }
    public Func<LocalizationObservation, int, string>? ObservationText { get; set; }
    public Action<LocalizationChange, bool>? ReplayRequested { get; set; }
    public Func<string, IReadOnlyList<string>>? Completions { get; set; }
    public IReadOnlyList<string> CompletionItems { get; private set; } = [];
    public int CompletionIndex { get; private set; }
    private Action<string>? copyText;
    private Func<string>? pasteText;
    public string? ClipboardProblem { get; private set; }
    public Action<string>? CopyText
    {
        get => copyText is null ? null : CopyClipboard;
        set
        {
            copyText = value;
            Editor.WriteClipboard = CopyClipboard;
            searchEditor.WriteClipboard = CopyClipboard;
        }
    }
    public Func<string>? PasteText
    {
        get => pasteText is null ? null : PasteClipboard;
        set
        {
            pasteText = value;
            Editor.ReadClipboard = PasteClipboard;
            searchEditor.ReadClipboard = PasteClipboard;
        }
    }
    private void CopyClipboard(string text)
    {
        try
        {
            copyText?.Invoke(text);
            ClipboardProblem = null;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            ClipboardProblem = exception.Message;
            status = T("clipboard.failed", "Clipboard unavailable: ") + exception.Message;
        }
    }
    private string PasteClipboard()
    {
        try
        {
            string text = pasteText?.Invoke() ?? "";
            ClipboardProblem = null;
            return text;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            ClipboardProblem = exception.Message;
            status = T("clipboard.failed", "Clipboard unavailable: ") + exception.Message;
            return "";
        }
    }
    public void Open(LocalizationEditingSession session, IReadOnlyList<LocalizationWorkbenchLanguage> tabs, string selectedProject, Func<string, IReadOnlyList<string>>? validator = null)
    {
        if (IsEditing && (Session!.IsDirty || Session.Conflict is not null))
        {
            status = T("dirty", "Preview/Save, Discard or Cancel the current draft before switching rows.");
            return;
        }
        ObjectDisposedException.ThrowIf(disposed, this);
        Session = session;
        languages = tabs.ToArray();
        PreviewPage = PreviewChoice = 0;
        SetPreviewPages(1);
        projectLabel = selectedProject;
        SelectedProjectId = session.Base.ProjectId;
        journalRevision++;
        validate = validator;
        CompatibilityReporter = null;
        language = 0;
        conflictPane = null;
        status = "";
        targetCaret = session.Caret;
        targetSelection = session.SelectionLength;
        targetState = null;
        Editor.SetText(TargetView());
        Editor.Select(targetCaret, targetSelection);
        Editor.Syntax = LocalizationWorkbenchSyntax.Highlight(Editor.Text, SystemTemplate);
        Editor.ReadOnly = false;
        journalFocus = false;
        CompletionItems = [];
        confirmArmed = false;
        editorButtonCount = 0;
        controllerButtonId = null;
    }
    private string TargetView()
    {
        if (Session?.Draft is { Present: true, Text: { Length: > 0 } target })
        {
            return target;
        }
        return languages.FirstOrDefault(tab => tab.IsSourceReference && !string.IsNullOrEmpty(tab.Text))?.Text
            ?? languages.FirstOrDefault(tab => tab.IsScriptBase && !string.IsNullOrEmpty(tab.Text))?.Text
            ?? "";
    }
    private string T(string id, string fallback) => SystemTextCatalog.Translate(Localize, "localization.workbench." + id, fallback);
    public void RefreshDraft()
    {
        if (!IsEditing)
        {
            return;
        }
        language = 0;
        conflictPane = null;
        targetState = null;
        Editor.ReadOnly = false;
        Editor.SetText(TargetView());
        Editor.Syntax = LocalizationWorkbenchSyntax.Highlight(Editor.Text, SystemTemplate);
    }
    public void SelectLanguage(int index)
    {
        if (index < 0 || index >= languages.Count || !IsEditing)
        {
            return;
        }
        if (language == 0)
        {
            targetState = Editor.CaptureState();
            targetCaret = Editor.SelectionStart;
            targetSelection = Editor.SelectionLength;
        }
        language = index;
        conflictPane = null;
        Editor.SetText(index == 0 ? TargetView() : languages[index].Text ?? "");
        Editor.ReadOnly = index != 0;
        if (index == 0)
        {
            if (targetState is not null)
            {
                Editor.RestoreState(targetState);
            }
            else
            {
                Editor.Select(targetCaret, targetSelection);
            }
        }
    }
    public void SelectLanguageShortcut(int slot)
    {
        if (journalFocus || !IsEditing)
        {
            if (slot >= 0 && slot < journalLanguages.Count)
            {
                JournalLanguage = slot;
            }
        }
        else
        {
            SelectLanguage(slot);
        }
    }
    private void EnsureTarget()
    {
        if (!IsEditing || conflictPane is not null)
        {
            return;
        }
        if (language != 0)
        {
            SelectLanguage(0);
        }
        if (Session!.Mode == LocalizationSessionMode.Preview)
        {
            Session!.ReturnToEdit();
            PreviewChanged?.Invoke(null);
        }
    }
    private void DraftChanged()
    {
        if (Session is null)
        {
            return;
        }
        if (conflictPane is LocalizationConflictPane pane && Session!.Conflict is not null)
        {
            Session!.Conflict.Candidates[pane] = new(true, Editor.Text);
        }
        else
        {
            Session!.SetDraft(new(true, Editor.Text));
        }
        Editor.Syntax = LocalizationWorkbenchSyntax.Highlight(Editor.Text, SystemTemplate);
        status = T("draft", "Unsaved draft");
    }
    public void UseReferenceAsDraft()
    {
        if (!IsEditing || Session!.Mode == LocalizationSessionMode.Saving)
        {
            return;
        }
        string value = Editor.Text;
        SelectLanguage(0);
        Session!.SetDraft(new(true, value));
        Editor.SetText(value);
        status = T("draft", "Unsaved draft");
    }
    public void ClearTarget()
    {
        if (!IsEditing || Session!.Mode == LocalizationSessionMode.Saving)
        {
            return;
        }
        EnsureTarget();
        Session!.SetDraft(new(true, ""));
        Editor.SetText("");
        status = T("cleared", "Complete Target cleared, including every inline layout override. Preview and Save to apply.");
    }
    public void TextInput(string text)
    {
        if (journalFocus)
        {
            searchEditor.Insert(text);
            return;
        }
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (!IsEditing || Session!.Mode == LocalizationSessionMode.Saving || text.Any(character => char.IsControl(character) && character != '\n'))
        {
            return;
        }
        Editor.Insert(text);
        if (text.Contains('{'))
        {
            ShowCompletion();
        }
    }
    public void SetComposition(string text)
    {
        if (IsEditing && Session!.Mode != LocalizationSessionMode.Saving)
        {
            Editor.SetComposition(text);
        }
    }
    public void ConfirmReleased() => confirmArmed = true;
    public bool HandleCommand(UiEditCommand command, bool shift = false, bool control = false)
    {
        if (Enabled && command == UiEditCommand.TogglePicking)
        {
            PickText = !PickText;
            return true;
        }
        if (journalFocus && JournalExpanded)
        {
            searchEditor.Command(command, shift, control);
            return true;
        }
        if (!IsEditing)
        {
            return false;
        }
        if (command is UiEditCommand.PreviewPreviousPage or UiEditCommand.PreviewNextPage)
        {
            BrowsePreviewPage(command == UiEditCommand.PreviewPreviousPage ? -1 : 1);
            return true;
        }
        if (command is UiEditCommand.PreviewPreviousChoice or UiEditCommand.PreviewNextChoice)
        {
            BrowsePreviewChoice(command == UiEditCommand.PreviewPreviousChoice ? -1 : 1);
            return true;
        }
        if (Session!.Mode == LocalizationSessionMode.Saving && command is not (UiEditCommand.Copy or UiEditCommand.SelectAll or UiEditCommand.Left or UiEditCommand.Right or UiEditCommand.Up or UiEditCommand.Down or UiEditCommand.Home or UiEditCommand.End))
        {
            return true;
        }
        if (Editor.IsComposing && command is UiEditCommand.Confirm or UiEditCommand.Cancel)
        {
            return true;
        }
        if (command == UiEditCommand.Cancel && CompletionItems.Count != 0)
        {
            CompletionItems = [];
            return true;
        }
        if (command == UiEditCommand.Complete)
        {
            ShowCompletion();
            return true;
        }
        if (CompletionItems.Count != 0 && command is UiEditCommand.Up or UiEditCommand.Down)
        {
            CompletionIndex = (CompletionIndex + (command == UiEditCommand.Up ? CompletionItems.Count - 1 : 1)) % CompletionItems.Count;
            return true;
        }
        if (command == UiEditCommand.AcceptCompletion || command == UiEditCommand.Confirm && CompletionItems.Count != 0)
        {
            if (CompletionItems.Count != 0)
            {
                AcceptCompletion(CompletionIndex);
            }
            return true;
        }
        if (command == UiEditCommand.Confirm)
        {
            if (!confirmArmed || PendingSave is { IsCompleted: false })
            {
                return true;
            }
            confirmArmed = false;
            if (Session!.Mode == LocalizationSessionMode.Preview)
            {
                PendingSave = SaveAsync();
            }
            else
            {
                Preview();
            }
            return true;
        }
        if (command == UiEditCommand.Cancel)
        {
            if (DisableRequested)
            {
                CancelDisable();
            }
            else if (Session!.Mode == LocalizationSessionMode.Preview)
            {
                Session!.ReturnToEdit();
                PreviewChanged?.Invoke(null);
            }
            else if (Session.IsDirty || Session.Conflict is not null)
            {
                RequestDisable();
            }
            else
            {
                Session!.Cancel();
                PreviewChanged?.Invoke(null);
                Cancelled?.Invoke();
            }
            return true;
        }
        if (command == UiEditCommand.PageBreak)
        {
            if (PageBreakSupported)
            {
                Editor.Insert("{Next}");
            }
            else
            {
                status = T("page.unsupported", "This row does not support native page breaks.");
            }
            return true;
        }
        Editor.Command(command, shift, control);
        return true;
    }

    public void HandleControllerInput(int direction, bool confirm, bool cancel)
    {
        if (!IsEditing || Session!.Mode == LocalizationSessionMode.Saving)
        {
            return;
        }
        if (cancel)
        {
            HandleCommand(UiEditCommand.Cancel);
            if (DisableRequested)
            {
                controllerButtonId = "cancel.disable";
            }
            return;
        }
        if (editorButtonCount == 0 || direction == 0 && !confirm)
        {
            return;
        }
        int index = buttons.FindIndex(0, editorButtonCount, button => button.Id == controllerButtonId);
        if (index < 0)
        {
            index = Math.Max(0, buttons.FindIndex(0, editorButtonCount, button => button.Id == "preview"));
        }
        if (direction != 0)
        {
            index = (index + Math.Sign(direction) + editorButtonCount) % editorButtonCount;
        }
        controllerButtonId = buttons[index].Id;
        if (confirm)
        {
            buttons[index].Click();
        }
    }
    public bool PageBreakSupported { get; set; }
    private void ShowCompletion()
    {
        CompletionItems = Completions?.Invoke(Editor.Text[..Editor.Caret]) ?? LocalizationWorkbenchSyntax.Complete(Editor.Text[..Editor.Caret], SystemTemplate, NativeDictionaryLanguage);
        CompletionIndex = 0;
    }
    private void AcceptCompletion(int index)
    {
        if (index < CompletionItems.Count)
        {
            string item = CompletionItems[index];
            int start = Editor.Text.LastIndexOf('{', Math.Max(0, Editor.Caret - 1));
            if (start >= 0)
            {
                Editor.Select(start, Editor.Caret - start);
            }
            Editor.Insert(item);
        }
        CompletionItems = [];
    }
    public void Preview()
    {
        if (!IsEditing || Session!.Mode == LocalizationSessionMode.Saving)
        {
            return;
        }
        IReadOnlyList<string> errors = validate?.Invoke(Session!.Draft.Present ? Session.Draft.Text ?? "" : "") ?? [];
        if (errors.Count != 0)
        {
            status = string.Join("\n", errors);
            return;
        }
        Session!.Preview();
        PreviewChanged?.Invoke(TargetView());
        status = T("preview.status", "Preview — release Enter, then press Enter again to Save. Esc returns to Edit.");
    }
    private void SaveReviewed()
    {
        if (Session?.Mode == LocalizationSessionMode.Preview && (PendingSave is null || PendingSave.IsCompleted))
        {
            PendingSave = SaveAsync();
        }
    }
    private void EditConflict(LocalizationConflictPane pane)
    {
        if (Session?.Conflict is not LocalizationConflict conflict)
        {
            return;
        }
        conflictPane = pane;
        Editor.SetText(conflict.Candidates[pane].Text ?? "");
        Editor.ReadOnly = false;
    }
    private void PreviewConflict()
    {
        if (conflictPane is LocalizationConflictPane pane && Session?.Conflict is not null)
        {
            Session.SelectConflict(pane);
            conflictPane = null;
            Editor.SetText(Session.Draft.Text ?? "");
            Preview();
        }
    }
    private void ResetConflict()
    {
        if (conflictPane is LocalizationConflictPane pane && Session?.Conflict is LocalizationConflict conflict)
        {
            conflict.Reset(pane);
            Editor.SetText(conflict.Candidates[pane].Text ?? "");
        }
    }
    private void SelectJournalTab(LocalizationJournalTab tab)
    {
        JournalTab = tab;
        JournalScroll = 0;
    }
    private void SelectJournalLanguage(int slot)
    {
        JournalLanguage = slot;
        journalFocus = true;
    }
    private async Task SaveAsync()
    {
        LocalizationEditingSession session = Session!;
        status = T("saving", "Saving Target — wait for the transaction to finish.");
        try
        {
            LocalizationCommitResult result = await session.SaveAsync().ConfigureAwait(false);
            completedSaves.Enqueue((session, result, null));
        }
        catch (Exception error)
        {
            completedSaves.Enqueue((session, null, error));
        }
    }
    /// <summary>Called by the host update thread; publication and preview callbacks never run on a worker.</summary>
    public void Poll()
    {
        if (disposed)
        {
            return;
        }
        PollSearch();
        if (IsEditing && language == 0 && conflictPane is null)
        {
            Session!.Caret = Editor.SelectionStart;
            Session!.SelectionLength = Editor.SelectionLength;
        }
        while (completedSaves.TryDequeue(out var completion))
        {
            if (completion.Error is not null)
            {
                status = completion.Error.Message;
                completion.Session!.ReturnToEdit();
                continue;
            }
            LocalizationCommitResult result = completion.Result!;
            status = result.Message ?? T("save." + result.Status, result.Status.ToString());
            if (result.Status == LocalizationCommitStatus.Saved)
            {
                if (completion.Session.RecordChanges && completion.Session.Changes.Count > 0)
                {
                    LocalizationChange change = completion.Session.Changes[^1];
                    if (changes.All(existing => existing.Id != change.Id))
                    {
                        changes.Add(change);
                        journalRevision++;
                    }
                }
                PreviewChanged?.Invoke(null);
                if (DisableRequested)
                {
                    FinishDisable();
                }
            }
            Saved?.Invoke(result);
        }
    }
    public void Observe(LocalizationObservation observation)
    {
        observations.Add(observation);
        journalRevision++;
        if (observations.Count > 10000)
        {
            observations.RemoveAt(0);
        }
    }
    public void ResetJournalSize()
    {
        JournalWidth = 600;
        JournalHeight = 320;
        journalOffsetX = journalOffsetY = 0;
    }
    public void ResizeJournal(float width, float height)
    {
        JournalWidth = Math.Max(320, float.IsFinite(width) ? width : 600);
        JournalHeight = Math.Max(160, float.IsFinite(height) ? height : 320);
    }
    public bool OwnsPointer(float x, float y) => OwnsLayoutPointer((x - layoutX) / layoutScale, (y - layoutY) / layoutScale);

    private bool OwnsLayoutPointer(float x, float y) => Enabled && (draggingJournal || resizingJournal || selectingText || IsEditing && editorBounds.Contains(x, y) || journalBounds.Contains(x, y));

    private UiRect ToOutput(UiRect bounds)
    {
        float left = layoutX + bounds.X * layoutScale;
        float top = layoutY + bounds.Y * layoutScale;
        float right = layoutX + bounds.Right * layoutScale;
        float bottom = layoutY + bounds.Bottom * layoutScale;
        return new UiRect(left, top, right - left, bottom - top);
    }

    public bool Pointer(float x, float y, bool pressed, bool released)
    {
        x = (x - layoutX) / layoutScale;
        y = (y - layoutY) / layoutScale;
        if (released)
        {
            bool owned = draggingJournal || resizingJournal || selectingText;
            draggingJournal = resizingJournal = selectingText = false;
            return owned;
        }
        if (selectingText)
        {
            Editor.ExtendPointerSelection(x, y);
            return true;
        }
        if (draggingJournal)
        {
            journalOffsetX += x - dragX;
            journalOffsetY += y - dragY;
            dragX = x;
            dragY = y;
            return true;
        }
        if (resizingJournal)
        {
            ResizeJournal(JournalWidth - (x - dragX), JournalHeight - (y - dragY));
            dragX = x;
            dragY = y;
            return true;
        }
        if (pressed && Enabled && IsEditing && !journalBounds.Contains(x, y) && Editor.Bounds.Contains(x, y)
            && !buttons.Take(editorButtonCount).Any(button => button.Bounds.Contains(x, y)))
        {
            Editor.Pointer(x, y);
            selectingText = true;
            journalFocus = false;
            return true;
        }
        if (!pressed || !Enabled)
        {
            return false;
        }
        if (JournalExpanded && new UiRect(journalBounds.X, journalBounds.Y, 18, 18).Contains(x, y))
        {
            resizingJournal = true;
            dragX = x;
            dragY = y;
            return true;
        }
        if (new UiRect(journalBounds.Right - 28, journalBounds.Y, 28, 30).Contains(x, y))
        {
            draggingJournal = true;
            dragX = x;
            dragY = y;
            return true;
        }
        return LayoutPointer(x, y);
    }

    public bool Pointer(float x, float y) => LayoutPointer((x - layoutX) / layoutScale, (y - layoutY) / layoutScale);

    private bool LayoutPointer(float x, float y)
    {
        if (!OwnsLayoutPointer(x, y))
        {
            return false;
        }
        journalFocus = journalBounds.Contains(x, y);
        int first = journalFocus ? editorButtonCount : 0;
        int last = journalFocus ? buttons.Count - 1 : editorButtonCount - 1;
        for (int index = last; index >= first; index--)
        {
            if (buttons[index].Bounds.Contains(x, y))
            {
                buttons[index].Click();
                return true;
            }
        }
        if (!journalFocus && IsEditing && Editor.Bounds.Contains(x, y))
        {
            journalFocus = false;
            Editor.Pointer(x, y);
        }
        else if (journalFocus && JournalExpanded && searchEditor.Bounds.Contains(x, y))
        {
            searchEditor.Pointer(x, y);
        }
        return true;
    }
    private void PollSearch()
    {
        string signature = string.Join("|", Search, SearchMode, SearchCaseSensitive, JournalLanguage, SelectedProjectId, journalRevision);
        if (signature != searchSignature)
        {
            searchSignature = signature;
            searchCancellation?.Cancel();
            searchAfter = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 120 / 1000;
        }
        if (searchTask is { IsCompleted: true })
        {
            if (searchTask.IsCompletedSuccessfully && searchAfter == 0)
            {
                JournalSearchResult result = searchTask.Result;
                matchingObservations = result.Observations;
                matchingChanges = result.Changes;
                SearchError = result.Error;
                LastSearchMilliseconds = result.Milliseconds;
                JournalScroll = Math.Clamp(JournalScroll, 0, Math.Max(0, (JournalTab == LocalizationJournalTab.Dialogues ? matchingObservations.Length : matchingChanges.Length) - 1));
            }
            searchTask = null;
        }
        if (searchAfter != 0 && Stopwatch.GetTimestamp() >= searchAfter)
        {
            searchCancellation?.Dispose();
            searchCancellation = new CancellationTokenSource();
            CancellationToken token = searchCancellation.Token;
            LocalizationObservation[] dialogueSnapshot = observations.ToArray();
            LocalizationChange[] changeSnapshot = changes.Where(change => SelectedProjectId is null || change.Before.ProjectId == SelectedProjectId).ToArray();
            Func<LocalizationObservation, int, string>? textProvider = ObservationText;
            string[][]? languageSnapshot = textProvider is null ? null : dialogueSnapshot.Select(row => Enumerable.Range(0, journalLanguages.Count).Select(slot => textProvider(row, slot)).ToArray()).ToArray();
            string query = Search;
            LocalizationSearchMode mode = SearchMode;
            bool caseSensitive = SearchCaseSensitive;
            string timeoutMessage = T("search.timeout", "Search time limit reached; narrow the search.");
            searchAfter = 0;
            searchTask = Task.Run(() => SearchSnapshot(dialogueSnapshot, changeSnapshot, languageSnapshot, query, mode, caseSensitive, timeoutMessage, token), token);
        }
    }
    private static JournalSearchResult SearchSnapshot(LocalizationObservation[] dialogues, LocalizationChange[] saved, string[][]? languageValues, string query, LocalizationSearchMode mode, bool caseSensitive, string timeoutMessage, CancellationToken token)
    {
        Stopwatch timer = Stopwatch.StartNew();
        try
        {
            Regex? regex = mode == LocalizationSearchMode.Substring || query.Length == 0 ? null : new Regex(mode == LocalizationSearchMode.Wildcard ? Regex.Escape(query).Replace("\\*", ".*").Replace("\\?", ".") : query, RegexOptions.Compiled | RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase), TimeSpan.FromMilliseconds(20));
            bool Match(params string?[] values)
            {
                token.ThrowIfCancellationRequested();
                if (timer.ElapsedMilliseconds > 250)
                {
                    throw new TimeoutException(timeoutMessage);
                }
                return query.Length == 0 || values.Any(value => value is not null && (regex is null ? value.Contains(query, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) : regex.IsMatch(value)));
            }
            LocalizationObservation[] resultDialogues = dialogues.Select((row, index) => (Row: row, Index: index)).Reverse().Where(item => Match(item.Row.Text, item.Row.Identity.Key, item.Row.Identity.File, item.Row.Context) || languageValues is not null && Match(languageValues[item.Index])).Select(item => item.Row).ToArray();
            LocalizationChange[] resultChanges = saved.Reverse().Where(row => Match(row.Before.Identity.Key, row.Before.Target.Text, row.After.Text, row.Summary)).ToArray();
            return new(resultDialogues, resultChanges, null, timer.Elapsed.TotalMilliseconds);
        }
        catch (Exception error) when (error is ArgumentException or RegexMatchTimeoutException or TimeoutException)
        {
            return new([], [], error.Message, timer.Elapsed.TotalMilliseconds);
        }
    }
    public void Draw(IUiCanvas canvas, UiRect viewport, UiTheme theme)
    {
        buttons.Clear();
        editorButtonCount = 0;
        controlHits.Clear();
        if (!Enabled)
        {
            return;
        }
        if (viewport.IsEmpty)
        {
            return;
        }
        float requestedScale = float.IsFinite(TextScale) && TextScale > 0 ? TextScale : 1;
        layoutScale = Math.Min(requestedScale, Math.Min(viewport.Width / 640, viewport.Height / 430));
        layoutX = viewport.X;
        layoutY = viewport.Y;
        canvas = UiView.TransformCanvas(canvas, layoutScale, layoutX, layoutY);
        viewport = new UiRect(0, 0, viewport.Width / layoutScale, viewport.Height / layoutScale);
        editorBounds = default;
        UiRect chromeClip = viewport;
        void Label(string value, UiRect area, bool muted = false, bool wrap = false)
        {
            area = area.Intersect(chromeClip);
            if (area.IsEmpty)
            {
                return;
            }
            canvas.PushClip(area);
            canvas.Text(value, 14, area, muted ? theme.Muted : theme.Foreground, UiAlignment.Start, wrap ? UiTextFlow.Wrap : UiTextFlow.SingleLine);
            canvas.PopClip();
        }
        void Button(string id, string fallback, UiRect area, Action click, bool wrap = false)
        {
            area = area.Intersect(chromeClip);
            if (area.IsEmpty)
            {
                return;
            }
            canvas.Fill(area.Inset(1), id == controllerButtonId ? theme.Highlight : theme.BorderDark);
            string caption = T(id, fallback);
            Label(caption, area.Inset(4), wrap: wrap);
            buttons.Add((id, area, click));
            controlHits.Add(new(id, caption, ToOutput(area)));
        }

        UiSize MeasureLabel(string value, float width)
        {
            try
            {
                return canvas.MeasureText(value, 14, Math.Max(1, width));
            }
            catch (NotSupportedException)
            {
                float naturalWidth = value.Length * 8.4f;
                return new UiSize(Math.Min(width, naturalWidth), Math.Max(1, MathF.Ceiling(naturalWidth / Math.Max(1, width))) * 18);
            }
        }

        (float[] Widths, float Height) MeasureActions((string Id, string Text, Action Run)[] actions, float width)
        {
            float[] widths = actions.Select(action => Math.Max(42, MeasureLabel(T(action.Id, action.Text), float.PositiveInfinity).Width + 16)).ToArray();
            float totalWidth = widths.Sum() + 4 * (widths.Length - 1);
            if (totalWidth > width)
            {
                float ratio = Math.Max(0, width - 4 * (widths.Length - 1)) / widths.Sum();
                for (int index = 0; index < widths.Length; index++)
                {
                    widths[index] *= ratio;
                }
            }

            float height = Math.Max(26, actions.Select((action, index) => MeasureLabel(T(action.Id, action.Text), widths[index] - 8).Height + 8).DefaultIfEmpty().Max());
            return (widths, height);
        }

        void DrawActions((string Id, string Text, Action Run)[] actions, float[] widths, float height, float x, float y)
        {
            for (int index = 0; index < actions.Length; index++)
            {
                (string id, string caption, Action run) = actions[index];
                Button(id, caption, new UiRect(x, y, widths[index], height), run, wrap: true);
                x += widths[index] + 4;
            }
        }
        if (IsEditing)
        {
            float width = Math.Max(0, Math.Min(700, viewport.Width - 24));
            float height = Math.Max(0, Math.Min(600, viewport.Height - 56));
            editorBounds = new(viewport.X + 12, viewport.Y + 12, width, height);
            theme.Panel(canvas, editorBounds);
            chromeClip = editorBounds.Inset(2);
            canvas.PushClip(chromeClip);
            float x = editorBounds.X + 10;
            float y = editorBounds.Y + 8;
            string projectCaption = projectLabel.Split('·', 2)[0].Trim();
            Button("project", projectCaption, new(x, y, width - 20, 22), () => SelectProjectRequested?.Invoke());
            Label(SourceRoleBadge, new(x, y + 26, width - 20, 36), true, wrap: true);
            Button("copy.key", Session!.Base.Identity.Key, new(x, y + 65, width - 20, 26), () => CopyText?.Invoke(Session!.Base.Identity.Key));
            float tabWidth = Math.Min(160, (width - 20) / Math.Max(1, languages.Count));
            for (int index = 0; index < languages.Count; index++)
            {
                int slot = index;
                Button("language." + languages[index].Id, (index == language ? "● " : "") + languages[index].Label + (index < 3 ? " Alt+" + (index + 1) : ""), new(x + index * tabWidth, y + 94, tabWidth, 28), () => SelectLanguage(slot));
            }
            if (Session!.Mode == LocalizationSessionMode.Preview)
            {
                Button("preview.page.previous", "← Page", new(x + width - 238, y + 126, 72, 23), () => BrowsePreviewPage(-1));
                Label((PreviewPage + 1) + "/" + PreviewPageCount, new(x + width - 164, y + 126, 50, 23));
                Button("preview.page.next", "Page →", new(x + width - 112, y + 126, 82, 23), () => BrowsePreviewPage(1));
            }
            string roleLabel;
            if (language != 0)
            {
                roleLabel = T("reference", "Read-only reference — editing returns to Target");
            }
            else if (Session!.Draft is { Present: true, Text: { Length: > 0 } })
            {
                roleLabel = T("target", "Target draft");
            }
            else
            {
                roleLabel = TargetView().Length == 0 ? T("no.text", "No text available") : T("inherited", "Inherited text — Target remains empty until edited and saved");
            }
            if (Session!.Mode != LocalizationSessionMode.Conflict)
            {
                Label(roleLabel, new(x, y + 126, Session!.Mode == LocalizationSessionMode.Preview ? Math.Max(0, width - 250) : width - 20, 22), true);
            }
            const float gap = 4;
            float contentWidth = width - 20;
            List<(string Id, string Text, Action Run)> main = [("preview", "Preview", Preview)];
            if (Session!.Mode == LocalizationSessionMode.Preview)
            {
                main.Add(("save", "Save", SaveReviewed));
            }
            main.Add(("cancel", "Cancel", () => HandleCommand(UiEditCommand.Cancel)));
            main.Add(("copy.raw", "Copy raw", () => CopyText?.Invoke(Editor.SelectionLength > 0 ? Editor.SelectedText : Editor.Text)));
            main.Add(("copy.both", "Copy text + key", () => CopyText?.Invoke(Session!.Base.Identity.Key + "\n" + Editor.Text)));
            main.Add(language != 0 ? ("use.reference", "Use as draft", UseReferenceAsDraft) : ("clear", "Clear complete Target", ClearTarget));

            (string Id, string Text, Action Run)[] origin = PositionSupported
                ? [("origin.begin", "Adjust origin", () => BeginOriginAdjustmentRequested?.Invoke()),
                    ("origin.left", "X−", () => AdjustOriginRequested?.Invoke(-1, 0)),
                    ("origin.right", "X+", () => AdjustOriginRequested?.Invoke(1, 0)),
                    ("origin.up", "Y−", () => AdjustOriginRequested?.Invoke(0, -1)),
                    ("origin.down", "Y+", () => AdjustOriginRequested?.Invoke(0, 1)),
                    ("origin.reset", "Reset origin", () => ResetOriginRequested?.Invoke())]
                : [];
            (string Id, string Text, Action Run)[] review = DisableRequested
                ? [("discard.disable", "Discard and close", DiscardAndDisable), ("cancel.disable", "Cancel closing", CancelDisable)]
                : Session.Mode == LocalizationSessionMode.Conflict && Session.Conflict is not null
                    ? [("conflict.use", "Preview selected candidate", PreviewConflict), ("conflict.reset", "Reset candidate", ResetConflict)]
                    : [];
            string shortcuts = review.Length == 0 ? T("shortcuts", "Enter: Preview / Save · Shift+Enter: line · Ctrl+Enter: page · Ctrl+Space: tags · Tab/Enter: accept tag") : "";
            (string Id, string Text, Action Run)[] mainActions = main.ToArray();
            (float[] mainWidths, float mainHeight) = MeasureActions(mainActions, contentWidth);
            (float[] originWidths, float originHeight) = MeasureActions(origin, contentWidth);
            (float[] reviewWidths, float reviewHeight) = MeasureActions(review, contentWidth);
            float statusHeight = status.Length == 0 ? 0 : Math.Min(42, MeasureLabel(status, contentWidth).Height + gap);
            float shortcutsHeight = shortcuts.Length == 0 ? 0 : Math.Min(38, MeasureLabel(shortcuts, contentWidth).Height);
            float footerHeight = mainHeight + statusHeight + shortcutsHeight;
            footerHeight += origin.Length > 0 ? originHeight + gap : 0;
            footerHeight += review.Length > 0 ? reviewHeight + gap : 0;
            float actionsY = editorBounds.Bottom - footerHeight - 10;
            float fieldY = y + 152;
            float choiceHeight = Session.Mode == LocalizationSessionMode.Preview && PreviewChoices.Count != 0 ? 29 : 0;
            AuthoringCompatibilityReport? report = CompatibilityReport;
            float reportHeight = report is null ? 0 : Math.Clamp(actionsY - fieldY - choiceHeight - 40, 0, 112);
            Editor.Arrange(new(x, fieldY, contentWidth, Math.Max(0, actionsY - fieldY - reportHeight - choiceHeight - gap)));
            Editor.Draw(canvas, theme);
            if (choiceHeight > 0)
            {
                float choiceY = Editor.Bounds.Bottom + 2;
                Button("preview.choice.previous", "← Choice", new(x, choiceY, 108, 25), () => BrowsePreviewChoice(-1));
                Label(PreviewChoices[PreviewChoice], new(x + 112, choiceY, Math.Max(0, width - 238), 25));
                Button("preview.choice.next", "Choice →", new(editorBounds.Right - 122, choiceY, 110, 25), () => BrowsePreviewChoice(1));
            }
            if (report is { } compatibility && reportHeight > 0)
            {
                float noteY = MathF.Ceiling(actionsY - reportHeight);
                float noteHeight = MathF.Floor((actionsY - noteY) / 3);
                string mode = T(compatibility.PresentationMode == "Native" ? "compatibility.native" : "compatibility.system", compatibility.PresentationMode);
                string layout = T(compatibility.LayoutMode == "Original" ? "compatibility.original" : "compatibility.modern", compatibility.LayoutMode);
                string presentation = compatibility.CanPreview ? T("compatibility.renderable", "renderable") : string.Join("; ", compatibility.PresentationDiagnostics.Select(error => error.Message));
                string role = T("compatibility.role." + compatibility.Role.ToLowerInvariant(), compatibility.Role);
                Label(T("compatibility.presentation", "Presentation") + ": " + mode + " / " + layout + " · " + role + " " + compatibility.Dataset + " · " + (compatibility.ProfileId ?? "—") + " · " + presentation, new(x, noteY, contentWidth, noteHeight), wrap: true);
                string encoding = compatibility.NativeEncodingCompatible ? T("compatibility.compatible", "compatible (byte encoding only)") : T("compatibility.incompatible", "incompatible") + ": " + string.Join("; ", compatibility.EncodingDiagnostics.Select(error => error.Position < 0 ? error.Message : "[" + error.Position + ":" + error.Length + "] " + error.Message));
                Label(T("compatibility.encoding", "Native encoding (advisory)") + ": " + encoding, new(x, noteY + noteHeight, contentWidth, noteHeight), wrap: true);
                Label(T("compatibility.deployment", "Original deployment") + ": " + (compatibility.Deployment == "MemoriaOnly" ? T("compatibility.memoria", "Memoria-only UI") : T("compatibility.unverified", "unverified — resource limits and offsets have not been checked")), new(x, noteY + noteHeight * 2, contentWidth, noteHeight), true, wrap: true);
            }

            DrawActions(mainActions, mainWidths, mainHeight, x, actionsY);
            float footerY = actionsY + mainHeight;
            if (origin.Length > 0)
            {
                DrawActions(origin, originWidths, originHeight, x, footerY + gap);
                footerY += originHeight + gap;
            }
            if (statusHeight > 0)
            {
                Label(status, new(x, footerY + gap, contentWidth, statusHeight - gap), wrap: true);
                footerY += statusHeight;
            }
            if (review.Length > 0)
            {
                DrawActions(review, reviewWidths, reviewHeight, x, footerY + gap);
            }
            else if (shortcutsHeight > 0)
            {
                Label(shortcuts, new(x, footerY, contentWidth, shortcutsHeight), true, wrap: true);
            }
            if (Session.Mode == LocalizationSessionMode.Conflict && Session.Conflict is not null)
            {
                float paneWidth = contentWidth / 3;
                foreach (LocalizationConflictPane pane in Enum.GetValues<LocalizationConflictPane>())
                {
                    int index = (int)pane;
                    Button("conflict." + pane, "Edit " + pane, new(x + index * paneWidth, y + 126, paneWidth, 24), () => EditConflict(pane), wrap: true);
                }
            }
            for (int index = 0; index < Math.Min(5, CompletionItems.Count); index++)
            {
                int item = Math.Max(0, CompletionIndex - 4) + index;
                Button("completion." + item, (item == CompletionIndex ? "● " : "") + CompletionItems[item], new(x + 20, Editor.Bounds.Y + index * 26, Math.Min(320, width - 40), 26), () => AcceptCompletion(item));
            }
            canvas.PopClip();
        }
        editorButtonCount = buttons.Count;
        float journalWidth = Math.Min(viewport.Width - 16, JournalWidth);
        float journalHeight = JournalExpanded ? Math.Min(viewport.Height - 16, JournalHeight) : 32;
        journalBounds = new(Math.Clamp(viewport.Right - journalWidth - 8 + journalOffsetX, viewport.X, Math.Max(viewport.X, viewport.Right - journalWidth)), Math.Clamp(viewport.Bottom - journalHeight - 8 + journalOffsetY, viewport.Y, Math.Max(viewport.Y, viewport.Bottom - journalHeight)), journalWidth, journalHeight);
        theme.Panel(canvas, journalBounds);
        chromeClip = journalBounds;
        Button(JournalExpanded ? "journal.expanded" : "journal.collapsed", JournalExpanded ? "Journal ▾" : "Journal ▴", new(journalBounds.X, journalBounds.Y, 120, 30), () => JournalExpanded = !JournalExpanded);
        Button(PickText ? "picking.pick" : "picking.navigate", PickText ? "Pick text" : "Navigate", new(journalBounds.X + 122, journalBounds.Y, 110, 30), () => PickText = !PickText);
        Button(PreviewSelectedMod ? "selected.preview.on" : "selected.preview.off", PreviewSelectedMod ? "Selected mod preview: On" : "Selected mod preview: Off", new(journalBounds.X + 234, journalBounds.Y, Math.Max(60, journalWidth - 264), 30), () => PreviewSelectedMod = !PreviewSelectedMod);
        Label("↔", new(journalBounds.Right - 26, journalBounds.Y + 4, 24, 24));
        if (!JournalExpanded)
        {
            return;
        }
        float jx = journalBounds.X + 8;
        float jy = journalBounds.Y + 34;
        Button("dialogues", "Dialogues", new(jx, jy, 95, 25), () => SelectJournalTab(LocalizationJournalTab.Dialogues));
        Button("changes", "Changes", new(jx + 97, jy, 95, 25), () => SelectJournalTab(LocalizationJournalTab.Changes));
        Button("search.mode." + SearchMode, SearchMode.ToString(), new(jx + 194, jy, 110, 25), () => SearchMode = (LocalizationSearchMode)(((int)SearchMode + 1) % 3));
        Button("scroll.up", "↑", new(jx + 306, jy, 30, 25), () => JournalScroll = Math.Max(0, JournalScroll - 5));
        Button("scroll.down", "↓", new(jx + 338, jy, 30, 25), () => JournalScroll = Math.Min(Math.Max(0, (JournalTab == LocalizationJournalTab.Dialogues ? matchingObservations.Length : matchingChanges.Length) - 1), JournalScroll + 5));
        Button(SearchCaseSensitive ? "search.case.on" : "search.case.off", SearchCaseSensitive ? "Aa: On" : "Aa: Off", new(jx + 370, jy, 90, 25), () => SearchCaseSensitive = !SearchCaseSensitive);
        searchEditor.Arrange(new(jx, jy + 28, journalWidth - 16, 29));
        searchEditor.Draw(canvas, theme);
        float journalTabWidth = Math.Min(110, (journalWidth - 16) / Math.Max(1, journalLanguages.Count));
        for (int index = 0; index < journalLanguages.Count; index++)
        {
            int slot = index;
            Button("journal.language." + journalLanguages[index].Id, (JournalLanguage == index ? "● " : "") + journalLanguages[index].Label, new(jx + index * journalTabWidth, jy + 60, journalTabWidth, 23), () => SelectJournalLanguage(slot));
        }
        if (JournalTab == LocalizationJournalTab.Dialogues)
        {
            var rows = matchingObservations.AsEnumerable().Skip(JournalScroll).Take(Math.Max(1, (int)((journalHeight - 130) / 30))).ToArray();
            for (int index = 0; index < rows.Length; index++)
            {
                LocalizationObservation row = rows[index];
                Button("observation." + row.Id, row.Identity.Key + " · " + (ObservationText?.Invoke(row, JournalLanguage) ?? row.Text).Replace('\n', ' '), new(jx, jy + 84 + index * 30, journalWidth - 66, 28), () => OpenObservation?.Invoke(row));
                Button("copy", "Copy", new(journalBounds.Right - 56, jy + 84 + index * 30, 50, 28), () => CopyText?.Invoke(row.Identity.Key + "\n" + row.Text));
            }
        }
        else
        {
            var rows = matchingChanges.AsEnumerable().Skip(JournalScroll).Take(Math.Max(1, (int)((journalHeight - 130) / 30))).ToArray();
            for (int index = 0; index < rows.Length; index++)
            {
                LocalizationChange row = rows[index];
                Label(row.Before.Identity.Key + " · " + row.Summary, new(jx, jy + 84 + index * 30, journalWidth - 140, 28));
                Button("undo.change", "Undo", new(journalBounds.Right - 130, jy + 84 + index * 30, 60, 28), () => ReplayRequested?.Invoke(row, false));
                Button("redo.change", "Redo", new(journalBounds.Right - 68, jy + 84 + index * 30, 60, 28), () => ReplayRequested?.Invoke(row, true));
            }
        }
        if (SearchError is not null)
        {
            Label(SearchError, new(jx, journalBounds.Bottom - 24, journalWidth - 20, 24));
        }
        Label("↖", new(journalBounds.X, journalBounds.Y, 18, 18));
    }
}
