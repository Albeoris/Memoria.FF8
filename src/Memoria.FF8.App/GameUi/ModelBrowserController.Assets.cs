using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed record ModelBrowserAssetRow(string Id, string Name, string Group, bool IsClip, bool Supported = true, string Detail = "", bool DefaultSelected = true)
{
    public string? RigId { get; init; }
    public bool RequiresExplicitSelection { get; init; }
    public bool IsSpring { get; init; }
    public string? RequiredGeometry { get; init; }
    public Func<string>? ReadName { get; init; }
    public Func<string>? ReadGroup { get; init; }
    public Func<string>? ReadDetail { get; init; }
    public string DisplayName => ReadName?.Invoke() ?? Name;
    public string DisplayGroup => ReadGroup?.Invoke() ?? Group;
    public string DisplayDetail => ReadDetail?.Invoke() ?? Detail;
}

public sealed partial class ModelBrowserController
{
    private readonly List<ModelBrowserAssetRow> assets = [];
    private readonly HashSet<string> assetIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> selectedAssets = new(StringComparer.Ordinal);
    private Action? assetContinue;
    private bool manuallySelectedAssets;
    private Func<string>? beforeAssetHints;
    public bool AssetsOpen { get; private set; }
    public bool ImportSelection { get; private set; }
    public bool ClipsTab { get; private set; }
    public bool PreviewFocused { get; private set; }
    public string AssetSearch { get; private set; } = "";
    private Func<string>? readDiscoveryStatus;
    public string DiscoveryStatus
    {
        get => readDiscoveryStatus?.Invoke() ?? SystemText("model.discovery.pending", "Discovering");
        private set => readDiscoveryStatus = () => value;
    }
    public int AssetIndex { get; private set; }
    public string? ActiveObject { get; private set; }
    public string? ActiveClip { get; private set; }
    public bool Playing { get; private set; } = true;
    public bool Loop { get; private set; } = true;
    public float PlaybackSpeed { get; private set; } = 1;
    public float PlaybackSeconds { get; private set; }
    public float ClipDuration { get; private set; }
    public int PlaybackRevision { get; private set; }
    public float PlaybackElapsed { get; private set; }
    public int FieldActionSlot { get; private set; }
    public int FieldActionCount { get; private set; }
    public bool FieldPreviewHasSprings { get; private set; }
    public bool FieldPreviewSpringsEnabled { get; private set; } = true;
    private Func<int, string>? describeFieldAction;
    public string FieldActionDescription => describeFieldAction?.Invoke(FieldActionSlot) ?? "";
    public float ClipFrameSeconds { get; private set; } = 1f / 30;
    public IReadOnlyList<ModelBrowserAssetRow> Assets => assets;
    public IReadOnlySet<string> SelectedAssets => selectedAssets;
    public IReadOnlyList<ModelBrowserAssetRow> VisibleAssets => assets.Where(row => row.IsClip == ClipsTab && MatchesSearch(row.Name + " " + row.Group + " " + row.Detail + " " + row.DisplayName + " " + row.DisplayGroup + " " + row.DisplayDetail, AssetSearch)).ToArray();
    public int HiddenSelectedCount
    {
        get
        {
            HashSet<string> visible = VisibleAssets.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
            return selectedAssets.Count(id => !visible.Contains(id));
        }
    }
    public string SelectionSummary => ImportSelection
        ? FormatSystemText("model.import.selected-count", "{0} geometry ? {1} clips ? {2} Spring Bones", assets.Count(row => !row.IsClip && !row.IsSpring && selectedAssets.Contains(row.Id)), assets.Count(row => row.IsClip && selectedAssets.Contains(row.Id)), assets.Count(row => row.IsSpring && selectedAssets.Contains(row.Id)))
        : FormatSystemText("model.selection.summary", "{0} objects · {1} groups · {2} components · {3} rigs · {4} discovered · {5} hidden", assets.Count(row => !row.IsClip && selectedAssets.Contains(row.Id)), assets.Where(row => row.IsClip && selectedAssets.Contains(row.Id)).Select(row => row.Group).Distinct().Count(), assets.Count(row => row.IsClip && selectedAssets.Contains(row.Id)), assets.Where(row => selectedAssets.Contains(row.Id)).Select(row => row.RigId).Where(rig => rig is not null).Distinct().Count(), assets.Count, HiddenSelectedCount);

    public void ResetAssets()
    {
        VisualEditor = null;
        EditImportedVisual = null;
        assets.Clear();
        assetIds.Clear();
        selectedAssets.Clear();
        manuallySelectedAssets = false;
        ActiveObject = null;
        ActiveClip = null;
        AssetIndex = 0;
        PlaybackSeconds = 0;
        readDiscoveryStatus = null;
    }

    internal Action? EditImportedVisual { get; set; }

    public void AddAsset(ModelBrowserAssetRow row)
    {
        if (!assetIds.Add(row.Id))
        {
            return;
        }
        assets.Add(row);
        if (row.Supported && row.DefaultSelected && !row.RequiresExplicitSelection && !manuallySelectedAssets)
        {
            SetAssetSelected(row, true);
        }
        if (row.IsClip && row.Supported && row.DefaultSelected)
        {
            ActiveClip ??= row.Id;
        }
        if (!row.IsClip && row.Supported)
        {
            ActiveObject ??= row.Id;
        }
    }

    public void SetDiscoveryStatus(string status) => DiscoveryStatus = status;

    public void SetDiscoveryStatus(Func<string> status) => readDiscoveryStatus = status;

    public void OpenAssetPanel(Action? continueAction = null, bool importing = false)
    {
        if (!AssetsOpen)
        {
            beforeAssetHints = readHints;
        }
        readHints = () => SystemText("model.hints.selection", "LMB / MMB: orbit / Shift-drag: pan / RMB: roll + zoom / Wheel: zoom\nTab: preview / list / Arrows: navigate / Confirm or Space: checkbox / Back: cancel");
        AssetsOpen = true;
        ImportSelection = importing;
        assetContinue = continueAction;
        PreviewFocused = false;
        SearchFocused = false;
        Mode = ModelBrowserMode.Viewer;
    }

    public void CloseAssetPanel()
    {
        AssetsOpen = false;
        readHints = beforeAssetHints;
        beforeAssetHints = null;
        assetContinue = null;
        SearchFocused = false;
        PreviewFocused = false;
    }

    public void ContinueAssetSelection()
    {
        if (selectedAssets.Count > 0)
        {
            assetContinue?.Invoke();
        }
    }

    public void SetAssetSearch(string search)
    {
        AssetSearch = search;
        AssetIndex = 0;
    }

    public void SetAssetTab(bool clips)
    {
        if (clips && VisualEditor is { } editor)
        {
            if (!editor.Expanded)
            {
                editor.ToggleExpanded();
            }
            editor.SelectTab(true);
            clips = false;
        }
        ClipsTab = clips;
        AssetIndex = 0;
        SearchFocused = false;
        PreviewFocused = false;
    }

    public void ToggleAsset(string id)
    {
        ModelBrowserAssetRow? row = assets.FirstOrDefault(row => row.Id == id);
        if (row?.Supported != true)
        {
            return;
        }
        manuallySelectedAssets = true;
        SetAssetSelected(row, !selectedAssets.Contains(id));
    }

    private void SetAssetSelected(ModelBrowserAssetRow row, bool selected)
    {
        if (!selected)
        {
            selectedAssets.Remove(row.Id);
            foreach (ModelBrowserAssetRow dependent in assets.Where(candidate => candidate.RequiredGeometry == row.Id))
            {
                selectedAssets.Remove(dependent.Id);
            }
            return;
        }
        if (row.RequiredGeometry is { } id && !selectedAssets.Contains(id))
        {
            ModelBrowserAssetRow? geometry = assets.Find(candidate => candidate.Id == id);
            if (geometry is not { Supported: true, RequiresExplicitSelection: false })
            {
                return;
            }
            selectedAssets.Add(id);
        }
        selectedAssets.Add(row.Id);
    }

    public int GroupSelection(string group)
    {
        ModelBrowserAssetRow[] rows = assets.Where(row => row.Group == group && row.Supported && !row.RequiresExplicitSelection && row.IsClip == ClipsTab).ToArray();
        int count = rows.Count(row => selectedAssets.Contains(row.Id));
        return count == 0 ? 0 : count == rows.Length ? 2 : 1;
    }

    public void ToggleGroup(string group)
    {
        bool select = GroupSelection(group) != 2;
        manuallySelectedAssets = true;
        foreach (ModelBrowserAssetRow row in assets.Where(row => row.Group == group && row.Supported && !row.RequiresExplicitSelection && row.IsClip == ClipsTab))
        {
            SetAssetSelected(row, select);
        }
    }

    public void SelectAssets(bool visibleOnly, bool clear = false)
    {
        manuallySelectedAssets = true;
        if (clear)
        {
            selectedAssets.Clear();
            return;
        }
        foreach (ModelBrowserAssetRow row in visibleOnly ? VisibleAssets : assets)
        {
            if (row.Supported && !row.RequiresExplicitSelection)
            {
                SetAssetSelected(row, true);
            }
        }
    }

    public void SelectAssetRow(int index, bool preview = false)
    {
        IReadOnlyList<ModelBrowserAssetRow> visible = VisibleAssets;
        AssetIndex = Math.Clamp(index, 0, Math.Max(0, visible.Count - 1));
        PreviewFocused = false;
        SearchFocused = false;
        if (preview && visible.ElementAtOrDefault(AssetIndex) is { Supported: true } row)
        {
            if (row.IsClip)
            {
                ActiveClip = row.Id;
                PlaybackSeconds = 0;
            }
            else
            {
                ActiveObject = row.Id;
            }
        }
    }

    public void SetPreviewFocused()
    {
        PreviewFocused = true;
        SearchFocused = false;
    }
    public void TogglePlayback() => Playing = !Playing;
    public void ToggleLoop() => Loop = !Loop;
    public void CyclePlaybackSpeed() => PlaybackSpeed = PlaybackSpeed >= 2 ? 0.25f : PlaybackSpeed * 2;
    public void ResetView()
    {
        Camera.Reset();
    }
    public void SetClipTiming(float duration, float frameSeconds)
    {
        ClipDuration = Math.Max(0, duration);
        ClipFrameSeconds = float.IsFinite(frameSeconds) && frameSeconds > 0 ? frameSeconds : 1f / 30;
    }
    public void Seek(float seconds)
    {
        PlaybackSeconds = Math.Clamp(seconds, 0, ClipDuration);
        PlaybackElapsed = 0;
        PlaybackRevision++;
    }

    public void StepFrame(int direction)
    {
        Playing = false;
        float frame = MathF.Round(PlaybackSeconds / ClipFrameSeconds);
        float seconds = (frame + direction) * ClipFrameSeconds;
        if (direction < 0)
        {
            Seek(seconds);
        }
        else
        {
            PlaybackSeconds = Math.Clamp(seconds, 0, ClipDuration);
            PlaybackElapsed += ClipFrameSeconds;
        }
    }
    internal void SetFieldPreview(int actionCount, bool hasSprings, Func<int, string>? describeAction = null, int slot = 0, bool preservePhase = false)
    {
        bool sameAction = FieldActionCount == actionCount && FieldActionSlot == slot;
        FieldActionCount = actionCount;
        FieldActionSlot = Math.Clamp(slot, 0, Math.Max(0, actionCount - 1));
        FieldPreviewHasSprings = hasSprings;
        describeFieldAction = describeAction;
        if (!sameAction || !preservePhase)
        {
            Seek(0);
        }
    }

    public void StepFieldAction(int direction)
    {
        if (FieldActionCount > 1)
        {
            FieldActionSlot = (FieldActionSlot + direction + FieldActionCount) % FieldActionCount;
            Seek(0);
        }
    }

    public void ToggleFieldPreviewSprings() => FieldPreviewSpringsEnabled = !FieldPreviewSpringsEnabled;

    public void AdvancePlayback(float seconds)
    {
        if (!Playing)
        {
            return;
        }
        float elapsed = Math.Max(0, seconds) * PlaybackSpeed;
        if (FieldActionCount > 0)
        {
            PlaybackElapsed += elapsed;
        }
        if (ClipDuration > 0)
        {
            float next = PlaybackSeconds + elapsed;
            PlaybackSeconds = Loop ? next % (ClipDuration + ClipFrameSeconds) : Math.Min(next, ClipDuration);
        }
    }

    private void NavigateAssets(MenuInput input)
    {
        if (input == MenuInput.Tab)
        {
            PreviewFocused = !PreviewFocused;
            SearchFocused = false;
        }
        else if (input == MenuInput.Confirm)
        {
            if (!PreviewFocused && VisibleAssets.ElementAtOrDefault(AssetIndex) is { } row)
            {
                ToggleAsset(row.Id);
                SelectAssetRow(AssetIndex, true);
            }
        }
        else if (PreviewFocused)
        {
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
            }
        }
        else if (input is MenuInput.Up or MenuInput.Down or MenuInput.PageUp or MenuInput.PageDown)
        {
            int step = input is MenuInput.PageUp or MenuInput.PageDown ? 7 : 1;
            SelectAssetRow(AssetIndex + (input is MenuInput.Up or MenuInput.PageUp ? -step : step), true);
        }
        else if (input is MenuInput.Left or MenuInput.Right)
        {
            SetAssetTab(input == MenuInput.Right);
        }
    }
}
