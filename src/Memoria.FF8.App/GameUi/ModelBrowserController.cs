using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed record ModelBrowserVariant(string Id, string Name)
{
    public Func<string>? ReadName { get; init; }
    public string DisplayName => ReadName?.Invoke() ?? Name;
}
public sealed record ModelBrowserEntry(string Id, string Name, string Category, string SearchText, IReadOnlyList<ModelBrowserVariant> Variants, IReadOnlyList<string>? Details = null);
public enum ModelBrowserMode
{
    Catalog,
    Viewer,
    Commands
}

/// <summary>Renderer-independent model catalog, viewer and interchange controls.</summary>
public sealed partial class ModelBrowserController
{
    internal Func<string, string, string>? LocalizeText { get; set; }
    internal Func<string?>? InterfaceLanguage { get; set; }
    internal float TextScale { get; set; } = 1;
    internal string ScopeDescription { get; set; } = "";
    internal bool PreviewExpanded { get; private set; }
    internal ModelVisualEditor? VisualEditor { get; set; }
    internal Action<ModelBrowserEntry, ModelBrowserVariant>? ReimportVisual { get; set; }
    internal Func<string, bool>? HasVisualSource { get; set; }
    internal bool CanReimportVisual => Selected is { } entry && HasVisualSource?.Invoke(entry.Id) == true;

    internal void UpdateVisualSource()
    {
        if (Selected is { } entry && CurrentVariant is { } variant)
        {
            ReimportVisual?.Invoke(entry, variant);
        }
    }

    internal string SystemText(string id, string original) => Memoria.FF8.Resources.Localization.SystemTextCatalog.Translate(LocalizeText, id, original, InterfaceLanguage?.Invoke());

    internal string FormatSystemText(string id, string original, params object?[] arguments) => Memoria.FF8.Resources.Localization.SystemTextCatalog.Format(SystemText(id, original), original, arguments);

    public const int RowsPerPage = 12;
    internal const int CommandCount = 3;
    internal const int DefaultVariantCommand = 2;
    private readonly Action close;
    private readonly Action<ModelBrowserEntry, ModelBrowserVariant> export;
    private readonly Action<ModelBrowserEntry, ModelBrowserVariant> import;
    private readonly Action<string>? saveDefaultVariant;
    private readonly Func<string, string, bool>? packageProvidesModel;
    private readonly ModelBrowserWorkspace workspace;
    private ModelBrowserEntry[] catalog = [];
    private ModelBrowserEntry[] entries = [];
    private string defaultVariantId;
    private string? previewVariantId;

    public ModelBrowserController(IEnumerable<ModelBrowserEntry> entries, Action close, Action<ModelBrowserEntry, ModelBrowserVariant> export, Action<ModelBrowserEntry, ModelBrowserVariant> import, string? defaultVariantId = null, Action<string>? saveDefaultVariant = null, Func<string, string, bool>? packageProvidesModel = null)
    {
        this.close = close;
        this.export = export;
        this.import = import;
        this.defaultVariantId = string.IsNullOrWhiteSpace(defaultVariantId) ? "original" : defaultVariantId;
        this.saveDefaultVariant = saveDefaultVariant;
        this.packageProvidesModel = packageProvidesModel;
        workspace = new(this);
        Refresh(entries);

    }

    public event Action<MenuSound>? SoundRequested;
    public IReadOnlyList<ModelBrowserEntry> Entries => entries;
    public ModelBrowserEntry? Selected => entries.ElementAtOrDefault(SelectedIndex);
    public ModelBrowserVariant? CurrentVariant => Selected?.Variants.ElementAtOrDefault(VariantIndex);
    public int SelectedIndex { get; private set; }
    public int VariantIndex { get; private set; }
    public int Page => SelectedIndex / RowsPerPage;
    public int PageCount => Math.Max(1, (entries.Length + RowsPerPage - 1) / RowsPerPage);
    public ModelBrowserMode Mode { get; private set; }
    public int CommandIndex { get; private set; }
    internal bool CurrentVariantIsDefault => string.Equals(CurrentVariant?.Id, defaultVariantId, StringComparison.OrdinalIgnoreCase);
    internal string DefaultVariantCommandText => CurrentVariantIsDefault
        ? FormatSystemText("model.variant.is.default", "{0} is the default", CurrentVariant?.DisplayName)
        : FormatSystemText("model.variant.set.default", "Set {0} as default", CurrentVariant?.DisplayName);
    public string Search { get; private set; } = "";
    public bool SearchFocused { get; private set; }
    public ModelPreviewCamera Camera { get; } = new();
    public float RotationX => Camera.Pitch;
    public float RotationY => Camera.Yaw;
    public float Zoom => Camera.Zoom;
    private Func<string>? readMessage;
    public string Message
    {
        get => readMessage?.Invoke() ?? "";
        private set => readMessage = () => value;
    }
    private Func<string>? readHints;
    public string Hints
    {
        get => readHints?.Invoke() ?? SystemText("model.hints.default", "LMB / MMB: orbit / Shift-drag: pan / RMB: roll + zoom / Wheel: zoom\nArrows: select / rotate / Confirm: view / commands / Cancel: back");
        private set => readHints = () => value;
    }
    public UiRect PreviewBounds => workspace.PreviewBounds;
    internal bool PreviewImageAvailable { get; set; }
    internal bool ControlsFocused => workspace.ControlsFocused;
    internal void UpdateViewport(int width, int height) => workspace.UpdateViewport(width, height);
    internal (float X, float Y) DesignPoint(float x, float y) => workspace.DesignPoint(x, y);
    internal UiRect WindowPreviewBounds() => workspace.WindowPreviewBounds();
    internal bool ScrollAt(float x, float y, float amount) => workspace.ScrollAt(x, y, amount);

    internal void ToggleExpandedPreview()
    {
        if (Mode == ModelBrowserMode.Viewer)
        {
            PreviewExpanded = !PreviewExpanded;
        }
    }

    public UiView BuildView() => workspace.BuildView();

    public void SetMessage(string message)
    {
        Message = message;
    }

    public void SetMessage(Func<string> message)
    {
        readMessage = message;
    }

    public void SetHints(Func<string> hints)
    {
        readHints = hints;
    }

    public void SetHints(string hints)
    {
        Hints = hints;
    }

    public void Refresh(IEnumerable<ModelBrowserEntry> source)
    {
        string? selected = Selected?.Id;
        catalog = source.ToArray();
        Filter(selected);
        int preview = FindVariant(previewVariantId);
        if (preview < 0)
        {
            previewVariantId = null;
        }
        VariantIndex = preview >= 0 ? preview : DefaultVariantIndex();
    }

    public void SetSearch(string search)
    {
        string? selected = Selected?.Id;
        Search = search;
        Filter(selected);
    }

    private void Filter(string? selected)
    {
        entries = catalog.Where(entry => MatchesSearch(entry.SearchText + " " + entry.Id + " " + entry.Name + " " + entry.Category + " " + string.Join(" ", entry.Variants.Select(variant => variant.Id + " " + variant.Name + " " + variant.DisplayName)) + " " + string.Join(" ", entry.Details ?? []), Search)).ToArray();
        int preserved = Array.FindIndex(entries, entry => entry.Id == selected);
        SelectedIndex = preserved >= 0 ? preserved : 0;
        if (preserved < 0)
        {
            ResetModel();
        }
    }

    public static bool MatchesSearch(string text, string search)
    {
        // Wildcards are unanchored, just like a plain substring query, without regex backtracking.
        string pattern = "*" + search.Trim() + "*";
        int input = 0;
        int token = 0;
        int star = -1;
        int retry = 0;
        while (input < text.Length)
        {
            if (token < pattern.Length && pattern[token] != '*' && (pattern[token] == '?' || char.ToUpperInvariant(pattern[token]) == char.ToUpperInvariant(text[input])))
            {
                input++;
                token++;
            }
            else if (token < pattern.Length && pattern[token] == '*')
            {
                star = token++;
                retry = input;
            }
            else if (star >= 0)
            {
                token = star + 1;
                input = ++retry;
            }
            else
            {
                return false;
            }
        }
        while (token < pattern.Length && pattern[token] == '*')
        {
            token++;
        }
        return token == pattern.Length;
    }

    public void SetSearchFocused(bool focused)
    {
        SearchFocused = focused && (Mode == ModelBrowserMode.Catalog || AssetsOpen);
    }

    public void TextInput(char character)
    {
        if (SearchFocused && !char.IsControl(character))
        {
            if (AssetsOpen)
            {
                SetAssetSearch(AssetSearch + character);
            }
            else
            {
                SetSearch(Search + character);
            }
        }
    }

    public void Backspace()
    {
        if (SearchFocused && AssetsOpen)
        {
            SetAssetSearch(AssetSearch.Length > 0 ? AssetSearch[..^1] : "");
            return;
        }
        if (SearchFocused && Search.Length > 0)
        {
            SetSearch(Search[..^1]);
        }
    }

    public void Select(int index)
    {
        int next = Math.Clamp(index, 0, Math.Max(0, entries.Length - 1));
        if (next != SelectedIndex)
        {
            SelectedIndex = next;
            ResetModel();
            SoundRequested?.Invoke(MenuSound.Move);
        }
        SearchFocused = false;
    }

    private void ResetModel()
    {
        CloseAssetPanel();
        previewVariantId = null;
        VariantIndex = DefaultVariantIndex();
        Camera.Reset();
        Message = "";
    }

    private int FindVariant(string? id)
    {
        if (id is not null && Selected is { } entry)
        {
            for (int index = 0; index < entry.Variants.Count; index++)
            {
                if (entry.Variants[index].Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }
        }
        return -1;
    }

    private int DefaultVariantIndex()
    {
        int preferred = FindVariant(defaultVariantId);
        if (preferred >= 0 && (defaultVariantId is "original" or "resolved" || packageProvidesModel?.Invoke(Selected!.Id, defaultVariantId) != false))
        {
            return preferred;
        }
        int resolved = FindVariant("resolved");
        return resolved >= 0 ? resolved : Math.Max(0, FindVariant("original"));
    }

    public void SelectVariant(int index)
    {
        CloseAssetPanel();
        VariantIndex = Math.Clamp(index, 0, Math.Max(0, (Selected?.Variants.Count ?? 0) - 1));
        previewVariantId = CurrentVariant?.Id;
    }

    public void CycleVariant()
    {
        if (Selected is { Variants.Count: > 0 } entry)
        {
            SelectVariant((VariantIndex + 1) % entry.Variants.Count);
        }
    }

    public void Rotate(float horizontal, float vertical)
    {
        if (Mode == ModelBrowserMode.Viewer && float.IsFinite(horizontal) && float.IsFinite(vertical))
        {
            Camera.Rotate(horizontal, vertical);
        }
    }

    public void ZoomBy(float factor)
    {
        if (Mode == ModelBrowserMode.Viewer && float.IsFinite(factor) && factor > 0)
        {
            Camera.ZoomBy(factor);
        }
    }

    private enum PreviewDrag
    {
        None,
        Orbit,
        Pan,
        RollZoom
    }

    private PreviewDrag previewDrag;
    private float previewPointerX;
    private float previewPointerY;
    private bool previewButtonsHeld;

    public bool PreviewDragging => previewDrag != PreviewDrag.None;

    public void UpdatePreviewPointer(float x, float y, bool left, bool middle, bool right, bool shift, bool active)
    {
        bool held = left || middle || right;
        if (!active || Mode != ModelBrowserMode.Viewer)
        {
            previewDrag = PreviewDrag.None;
            previewButtonsHeld = held;
            return;
        }
        if (previewDrag == PreviewDrag.None && held && !previewButtonsHeld && PreviewBounds.Contains(x, y))
        {
            previewDrag = shift && (left || middle) ? PreviewDrag.Pan : right ? PreviewDrag.RollZoom : PreviewDrag.Orbit;
            SetPreviewFocused();
        }
        else if (previewDrag != PreviewDrag.None && held)
        {
            float dx = x - previewPointerX;
            float dy = y - previewPointerY;
            if (previewDrag == PreviewDrag.Orbit)
            {
                Camera.Rotate(dx * 0.01f, dy * 0.01f);
            }
            else if (previewDrag == PreviewDrag.Pan)
            {
                float size = Math.Min(PreviewBounds.Width, PreviewBounds.Height);
                Camera.PanBy(dx / size, dy / size);
            }
            else
            {
                Camera.Rotate(0, 0, -dx * 0.01f);
                Camera.ZoomBy(MathF.Exp(-dy * 0.01f));
            }
        }
        if (!held)
        {
            previewDrag = PreviewDrag.None;
        }
        previewPointerX = x;
        previewPointerY = y;
        previewButtonsHeld = held;
    }

    public void SetCameraView(ModelPreviewView view)
    {
        if (view == ModelPreviewView.Side)
        {
            Camera.SetView(MathF.PI / 2);
        }
        else if (view == ModelPreviewView.Top)
        {
            Camera.SetView(0, MathF.PI / 2);
        }
        else if (view == ModelPreviewView.Front)
        {
            Camera.SetView();
        }
        else
        {
            Camera.Reset();
        }
    }

    public void StepModel(int direction)
    {
        if (entries.Length > 0 && direction != 0)
        {
            Select((SelectedIndex + Math.Sign(direction) + entries.Length) % entries.Length);
        }
    }

    public void OpenViewer()
    {
        if (Selected is not null)
        {
            Mode = ModelBrowserMode.Viewer;
            SearchFocused = false;
        }
    }

    public void OpenCommands()
    {
        if (Mode != ModelBrowserMode.Catalog && !PreviewExpanded && CurrentVariant is not null)
        {
            Mode = ModelBrowserMode.Commands;
            CommandIndex = 0;
        }
    }

    public void ExecuteCommand(int index)
    {
        if (Mode != ModelBrowserMode.Commands || Selected is not { } entry || CurrentVariant is not { } variant || index is < 0 or >= CommandCount)
        {
            return;
        }
        if (index == DefaultVariantCommand)
        {
            if (!CurrentVariantIsDefault)
            {
                try
                {
                    saveDefaultVariant?.Invoke(variant.Id);
                    defaultVariantId = variant.Id;
                    previewVariantId = variant.Id;
                    CommandIndex = index;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Mode = ModelBrowserMode.Viewer;
                    SetMessage(() => FormatSystemText("model.variant.save.failed", "Could not save the default variant. {0}", exception.Message));
                }
            }
            return;
        }
        Mode = ModelBrowserMode.Viewer;
        if (index == 0)
        {
            export(entry, variant);
        }
        else
        {
            import(entry, variant);
        }
    }

    public void Cancel()
    {
        SoundRequested?.Invoke(MenuSound.Cancel);
        if (PreviewExpanded)
        {
            PreviewExpanded = false;
            return;
        }
        if (AssetsOpen)
        {
            CloseAssetPanel();
            return;
        }
        if (Mode == ModelBrowserMode.Commands)
        {
            Mode = ModelBrowserMode.Viewer;
        }
        else if (Mode == ModelBrowserMode.Viewer)
        {
            Mode = ModelBrowserMode.Catalog;
        }
        else
        {
            close();
        }
    }

    public void Navigate(MenuInput input)
    {
        if (workspace.NavigateControls(input))
        {
            return;
        }
        if (input == MenuInput.Cancel)
        {
            Cancel();
            return;
        }
        if (input == MenuInput.FocusRight || input == MenuInput.Tab && Mode == ModelBrowserMode.Viewer && !AssetsOpen)
        {
            ToggleExpandedPreview();
            return;
        }
        if (PreviewExpanded && input == MenuInput.Confirm)
        {
            ToggleExpandedPreview();
            return;
        }
        if (AssetsOpen)
        {
            NavigateAssets(input);
            return;
        }
        if (Mode == ModelBrowserMode.Commands)
        {
            if (input is MenuInput.Up or MenuInput.Down)
            {
                CommandIndex = (CommandIndex + (input == MenuInput.Up ? CommandCount - 1 : 1)) % CommandCount;
            }
            else if (input == MenuInput.Confirm)
            {
                ExecuteCommand(CommandIndex);
            }
            return;
        }
        if (input is MenuInput.PageLeft or MenuInput.PageRight)
        {
            StepModel(input == MenuInput.PageLeft ? -1 : 1);
            return;
        }
        if (input == MenuInput.Alternate)
        {
            CycleVariant();
            return;
        }
        if (Mode == ModelBrowserMode.Catalog)
        {
            switch (input)
            {
                case MenuInput.Tab:
                    SetSearchFocused(!SearchFocused);
                    break;
                case MenuInput.Up:
                case MenuInput.Down:
                    Select(SelectedIndex + (input == MenuInput.Up ? -1 : 1));
                    break;
                case MenuInput.PageUp:
                case MenuInput.PageDown:
                    Select(SelectedIndex + (input == MenuInput.PageUp ? -RowsPerPage : RowsPerPage));
                    break;
                case MenuInput.Confirm:
                    OpenViewer();
                    break;
            }
            return;
        }
        switch (input)
        {
            case MenuInput.Left:
                Rotate(-0.1f, 0);
                break;
            case MenuInput.Right:
                Rotate(0.1f, 0);
                break;
            case MenuInput.Up:
                Rotate(0, -0.1f);
                break;
            case MenuInput.Down:
                Rotate(0, 0.1f);
                break;
            case MenuInput.PageUp:
                ZoomBy(1.1f);
                break;
            case MenuInput.PageDown:
                ZoomBy(1 / 1.1f);
                break;
            case MenuInput.Confirm:
                OpenCommands();
                break;
        }
    }
}
