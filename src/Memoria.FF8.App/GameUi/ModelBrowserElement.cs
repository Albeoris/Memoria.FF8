using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed partial class ModelBrowserWorkspace(ModelBrowserController controller)
{
    internal const int PreviewImageId = 93002;
    private const float DesignWidth = 1280;
    private const float DesignHeight = 720;
    private UiView? view;
    private UiElement? preview;
    private UiScrollPanel? listScroll;
    private UiScrollPanel? commandsScroll;
    private UiElement? selectedListRow;
    private UiElement? selectedCommand;
    private int page = -1;
    private float listOffset;
    private float commandOffset;
    private string? version;
    private string? focusedControl;
    private bool controlsFocused;

    internal bool ControlsFocused => controlsFocused;

    internal UiRect PreviewBounds
    {
        get
        {
            _ = BuildView().FocusedElement;
            return preview?.Bounds ?? default;
        }
    }

    internal UiView BuildView()
    {
        string next = Version();
        if (next == version && view is not null)
        {
            return view;
        }

        float width = view?.ViewportWidth ?? DesignWidth;
        float height = view?.ViewportHeight ?? DesignHeight;
        version = next;
        preview = null;
        listScroll = null;
        commandsScroll = null;
        selectedListRow = null;
        selectedCommand = null;
        if (controller.Page != page)
        {
            page = controller.Page;
            listOffset = 0;
        }

        UiPanel root = new() { Padding = 16, CaptionHeight = 0, DrawBackground = false };
        UiGrid layout = new() { Gap = 10 };
        layout.ColumnDefinitions.Add(UiGridLength.Star());
        layout.RowDefinitions.Add(UiGridLength.Auto);
        layout.RowDefinitions.Add(UiGridLength.Star());
        layout.RowDefinitions.Add(UiGridLength.Auto);
        root.Children.Add(layout);
        layout.Children.Add(Header());

        UiElement body = controller.PreviewExpanded
            ? Preview(viewer: true)
            : controller.Mode == ModelBrowserMode.Catalog
                ? Catalog()
                : controller.AssetsOpen
                    ? Assets()
                    : Viewer();
        body.GridRow = 1;
        layout.Children.Add(body);

        UiGrid footer = Grid([4, 1.4f, 1.15f]);
        footer.GridRow = 2;
        footer.Children.Add(Label(controller.Message, 16));
        string? primary = controller.Mode == ModelBrowserMode.Catalog && controller.Selected is not null
            ? Text("inspector.ui.modelbrowserelement.drawcatalog.view.selected.model", "View selected model")
            : null;
        if (primary is not null)
        {
            footer.Children.Add(Button("model-view", primary, controller.OpenViewer, column: 1));
        }
        else if (controller.AssetsOpen && !controller.PreviewExpanded)
        {
            footer.Children.Add(Button("model-asset-continue", controller.ImportSelection ? Text("debug.models.import-selection", "Review selected GLB replacements") : Text("inspector.ui.modelbrowserelement.assets.drawassets.export.selection.to.glb", "Export selection to GLB"), controller.ContinueAssetSelection, enabled: controller.SelectedAssets.Count > 0, column: 1));
        }
        footer.Children.Add(Button("model-back", Text("common.back", "Back"), controller.Cancel, column: 2));
        layout.Children.Add(Panel(footer, row: 2));

        view = new UiView(root) { DesignWidth = DesignWidth, DesignHeight = DesignHeight, ViewportMode = UiViewportMode.Expand, Cancel = controller.Cancel };
        view.Resize(width, height);
        _ = view.FocusedElement;
        if (listScroll is not null)
        {
            listScroll.Offset = listOffset;
            if (selectedListRow is not null)
            {
                listScroll.EnsureVisible(selectedListRow);
            }
        }
        if (commandsScroll is not null)
        {
            commandsScroll.Offset = commandOffset;
        }
        UiElement? selection = controlsFocused ? Find(root, focusedControl) : selectedCommand ?? selectedListRow;
        if (view.Focus(selection) && selection is not null)
        {
            commandsScroll?.EnsureVisible(selection);
        }
        return view;
    }

    internal void UpdateViewport(int width, int height)
    {
        UiView active = BuildView();
        active.Resize(width, height);
        _ = active.FocusedElement;
        if (selectedListRow is not null)
        {
            listScroll?.EnsureVisible(selectedListRow);
        }
    }

    internal (float X, float Y) DesignPoint(float x, float y)
    {
        UiView active = BuildView();
        float scale = Math.Min(active.ViewportWidth / DesignWidth, active.ViewportHeight / DesignHeight);
        return (x / scale, y / scale);
    }

    internal UiRect WindowPreviewBounds()
    {
        UiView active = BuildView();
        float scale = Math.Min(active.ViewportWidth / DesignWidth, active.ViewportHeight / DesignHeight);
        UiRect bounds = PreviewBounds;
        return new(bounds.X * scale, bounds.Y * scale, bounds.Width * scale, bounds.Height * scale);
    }

    internal bool ScrollAt(float x, float y, float amount)
    {
        UiScrollPanel? scroller = commandsScroll?.Bounds.Contains(x, y) == true ? commandsScroll : listScroll?.Bounds.Contains(x, y) == true ? listScroll : null;
        if (scroller is null)
        {
            return false;
        }
        scroller.ScrollBy(amount);
        return true;
    }

    internal bool NavigateControls(MenuInput input)
    {
        if (input is MenuInput.ReverseTab or MenuInput.Actions)
        {
            controlsFocused = !controlsFocused;
            focusedControl = controller.Mode == ModelBrowserMode.Viewer && !controller.AssetsOpen ? "model-open-commands" : null;
            version = null;
            BuildView();
            return true;
        }
        if (!controlsFocused)
        {
            return false;
        }
        if (input == MenuInput.Cancel)
        {
            controlsFocused = false;
            focusedControl = null;
            version = null;
            return true;
        }
        UiKey? key = input switch
        {
            MenuInput.Up => UiKey.Up,
            MenuInput.Down => UiKey.Down,
            MenuInput.Left => UiKey.Left,
            MenuInput.Right => UiKey.Right,
            MenuInput.Confirm => UiKey.Confirm,
            MenuInput.PageUp => UiKey.PageUp,
            MenuInput.PageDown => UiKey.PageDown,
            MenuInput.Tab => UiKey.Tab,
            _ => null
        };
        if (key is { } actual)
        {
            UiView active = BuildView();
            active.Key(actual);
            if (active.FocusedElement is { } focused)
            {
                focusedControl = focused.Id;
                commandsScroll?.EnsureVisible(focused);
                listScroll?.EnsureVisible(focused);
            }
            return true;
        }
        return false;
    }

    private UiElement Header()
    {
        UiGrid header = Grid([5, 1.5f]);
        header.Children.Add(Label(Text("inspector.ui.modelbrowserelement.drawself.model.browser", "Model browser"), 24));
        if (controller.Mode == ModelBrowserMode.Viewer)
        {
            header.Children.Add(Button("model-expand", controller.PreviewExpanded ? Text("debug.models.close-preview", "Close full preview") : Text("debug.models.expand-preview", "Expand preview"), controller.ToggleExpandedPreview, column: 1));
        }
        return Panel(header);
    }

    private UiElement Catalog()
    {
        UiGrid columns = Columns([1f, 1.14f]);
        UiStack entries = Stack();
        entries.Children.Add(Button("model-search", Text("inspector.ui.modelbrowserelement.drawcatalog.search.models.and.supported", "Search models (* and ? supported)"), () => controller.SetSearchFocused(!controller.SearchFocused), value: controller.Search));
        if (controller.SearchFocused)
        {
            entries.Children.Add(Label(Text("textures.search.editing", "Type to filter. Confirm to finish."), 16));
        }
        entries.Children.Add(Label(controller.FormatSystemText("inspector.ui.modelbrowserelement.drawcatalog.models.page", "{0} models \u00B7 Page {1} / {2}", controller.Entries.Count, controller.Page + 1, controller.PageCount), 16));
        UiGrid paging = Grid([1, 1]);
        paging.Children.Add(Button("model-page-previous", Text("textures.page.previous", "Previous page"), () => controller.Navigate(MenuInput.PageUp), enabled: controller.Page > 0));
        paging.Children.Add(Button("model-page-next", Text("textures.page.next", "Next page"), () => controller.Navigate(MenuInput.PageDown), enabled: controller.Page < controller.PageCount - 1, column: 1));
        entries.Children.Add(paging);
        int start = controller.Page * ModelBrowserController.RowsPerPage;
        for (int index = start; index < Math.Min(start + ModelBrowserController.RowsPerPage, controller.Entries.Count); index++)
        {
            int target = index;
            ModelBrowserEntry entry = controller.Entries[index];
            UiElement item = Button($"model-catalog-{index}", entry.Name, () =>
            {
                bool wasSelected = controller.SelectedIndex == target;
                controller.Select(target);
                if (wasSelected)
                {
                    controller.OpenViewer();
                }
            }, value: entry.Category);
            entries.Children.Add(item);
            if (index == controller.SelectedIndex)
            {
                selectedListRow = item;
            }
        }
        if (controller.Entries.Count == 0)
        {
            entries.Children.Add(Label(Text("inspector.ui.modelbrowserelement.drawcatalog.no.models.match.this.search", "No models match this search."), 18));
        }
        listScroll = Scroll(entries, offset => listOffset = offset);
        columns.Children.Add(Panel(listScroll));
        UiGrid inspected = new() { Gap = 6, GridColumn = 1 };
        inspected.ColumnDefinitions.Add(UiGridLength.Star());
        inspected.RowDefinitions.Add(UiGridLength.Star());
        inspected.RowDefinitions.Add(UiGridLength.Star(0.52f));
        inspected.Children.Add(Preview(viewer: false));
        inspected.Children.Add(Context(row: 1));
        columns.Children.Add(inspected);
        return columns;
    }

    private UiElement Viewer()
    {
        UiGrid columns = Columns([1.7f, 1]);
        columns.Children.Add(Preview(viewer: true));
        UiStack controls = Stack();
        if (controller.Mode == ModelBrowserMode.Commands)
        {
            controls.Children.Add(Label(Text("inspector.ui.modelbrowserelement.drawself.model.commands", "Model commands"), 21));
            (string Label, string Help)[] commands =
            [
                (Text("inspector.ui.modelbrowserelement.drawself.export.to.blender", "Export to Blender"), Text("debug.models.export-help", "Choose objects and clips to export to a GLB file.")),
                (Text("inspector.ui.modelbrowserelement.drawself.import.from.blender.as.mod", "Import from Blender (as mod)"), Text("debug.models.import-help", "Review GLB replacements and their target package before installing.")),
                (controller.DefaultVariantCommandText, Text("debug.models.default-help", "Save the preferred variant for future model previews."))
            ];
            AddScope(controls);
            for (int index = 0; index < commands.Length; index++)
            {
                int command = index;
                UiElement button = Button($"model-command-{index}", commands[index].Label, () => controller.ExecuteCommand(command));
                controls.Children.Add(button);
                controls.Children.Add(Label(commands[index].Help, 16));
                if (index == controller.CommandIndex)
                {
                    selectedCommand = button;
                }
            }
        }
        else
        {
            controls.Children.Add(Button("model-open-commands", Text("inspector.ui.modelbrowserelement.drawviewer.commands", "Commands"), controller.OpenCommands, enabled: controller.CurrentVariant is not null));
            if (controller.CanReimportVisual)
            {
                controls.Children.Add(Button("model-visual-reimport", Text("model.visual.reimport", "Update from source file"), controller.UpdateVisualSource));
            }
            controls.Children.Add(Variant());
            AddScope(controls);
            controls.Children.Add(Button("model-previous", Text("inspector.ui.modelbrowserelement.drawviewer.prev", "Prev"), () => controller.StepModel(-1)));
            controls.Children.Add(Button("model-next", Text("inspector.ui.modelbrowserelement.drawviewer.next", "Next"), () => controller.StepModel(1)));
            if (controller.FieldActionCount > 0)
            {
                AddPlaybackControls(controls);
            }
            AddCameraControls(controls);
        }
        AddContext(controls);
        commandsScroll = Scroll(controls, offset => commandOffset = offset);
        columns.Children.Add(Panel(commandsScroll, column: 1));
        return columns;
    }

    private UiElement Context(int row)
    {
        UiStack content = Stack();
        content.Children.Add(Variant());
        AddScope(content);
        AddContext(content);
        commandsScroll = Scroll(content, offset => commandOffset = offset);
        return Panel(commandsScroll, row: row);
    }

    private UiElement Variant()
    {
        return Button("model-variant", Text("debug.models.variant", "Variant"), controller.CycleVariant, enabled: controller.CurrentVariant is not null, value: controller.CurrentVariant?.DisplayName ?? "");
    }

    private void AddScope(UiStack content)
    {
        if (!string.IsNullOrEmpty(controller.ScopeDescription))
        {
            content.Children.Add(Label(controller.ScopeDescription, 16));
        }
    }

    private void AddContext(UiStack content)
    {
        foreach (string line in controller.Selected?.Details ?? [])
        {
            content.Children.Add(Label(line, 16));
        }
        content.Children.Add(Label(controller.Hints, 15));
    }

    private void AddCameraControls(UiStack controls)
    {
        controls.Children.Add(Label(Text("debug.models.camera", "Preview camera"), 19));
        string[] labels = [Text("model.camera.front", "Front"), Text("model.camera.side", "Side"), Text("model.camera.top", "Top"), Text("model.camera.reset", "Reset")];
        for (int index = 0; index < labels.Length; index++)
        {
            ModelPreviewView target = (ModelPreviewView)index;
            controls.Children.Add(Button($"model-camera-{index}", labels[index], () => controller.SetCameraView(target)));
        }
        UiGrid zoom = Grid([1, 1]);
        zoom.Children.Add(Button("model-zoom-in", Text("debug.models.zoom-in", "Zoom in"), () => controller.ZoomBy(1.1f)));
        zoom.Children.Add(Button("model-zoom-out", Text("debug.models.zoom-out", "Zoom out"), () => controller.ZoomBy(1 / 1.1f), column: 1));
        controls.Children.Add(zoom);
    }

    private UiElement Preview(bool viewer)
    {
        UiGrid body = new() { Gap = 4 };
        body.RowDefinitions.Add(UiGridLength.Auto);
        body.RowDefinitions.Add(UiGridLength.Star());
        body.ColumnDefinitions.Add(UiGridLength.Star());
        body.Children.Add(Label(controller.Selected?.Name ?? Text("inspector.ui.modelbrowserelement.drawcatalog.model.preview", "Model preview"), 22));
        preview = new PreviewSurface(controller, viewer) { Id = "model-preview", GridRow = 1 };
        body.Children.Add(preview);
        return Panel(body);
    }

    private string Version()
    {
        string entries = string.Join("\n", controller.Entries.Skip(controller.Page * ModelBrowserController.RowsPerPage).Take(ModelBrowserController.RowsPerPage).Select(entry => entry.Id + "\"" + entry.Name));
        string assets = controller.AssetsOpen ? string.Join("\n", controller.VisibleAssets.Skip(controller.AssetIndex / AssetPageSize * AssetPageSize).Take(AssetPageSize).Select(row => row.Id + ":" + controller.SelectedAssets.Contains(row.Id))) : "";
        return string.Join("|", controller.Mode, controller.PreviewExpanded, controller.AssetsOpen, controller.VisualEditor?.Revision, controller.SelectedIndex, controller.CommandIndex,
            controller.CurrentVariant?.DisplayName, controller.Entries.Count, entries, controller.Search, controller.SearchFocused,
            controller.ClipsTab, controller.AssetSearch, controller.AssetIndex, controller.ActiveClip, controller.Playing, controller.Loop,
            controller.PlaybackSpeed, controller.ClipDuration, controller.FieldActionSlot, controller.FieldActionCount, controller.FieldActionDescription, controller.FieldPreviewHasSprings, controller.FieldPreviewSpringsEnabled, controller.PreviewFocused, controller.ImportSelection, controller.AssetsOpen ? controller.SelectionSummary : null,
            controller.DiscoveryStatus, controller.Message, controller.ScopeDescription, controller.Hints, controller.TextScale, assets);
    }

    private UiActionSettingRow Button(string id, string label, Action click, bool enabled = true, string value = "", int column = 0) => new()
    {
        Id = id,
        Text = label,
        Value = value,
        FontSize = 17 * controller.TextScale,
        ContentMeasured = true,
        TextInset = 13,
        Enabled = enabled,
        GridColumn = column,
        Click = click
    };

    private UiLabel Label(string label, float size) => new() { Text = label, FontSize = size * controller.TextScale, TextFlow = UiTextFlow.Wrap };
    private string Text(string key, string english) => controller.SystemText(key, english);
    private static UiStack Stack() => new() { UseMeasuredSizes = true, Gap = 5 };

    private static UiGrid Columns(float[] weights)
    {
        UiGrid columns = Grid(weights);
        columns.RowDefinitions[0] = UiGridLength.Star();
        return columns;
    }

    private static UiGrid Grid(float[] columns)
    {
        UiGrid grid = new() { Gap = 6 };
        grid.RowDefinitions.Add(UiGridLength.Auto);
        foreach (float weight in columns)
        {
            grid.ColumnDefinitions.Add(UiGridLength.Star(weight));
        }
        return grid;
    }

    private static UiPanel Panel(UiElement child, int row = 0, int column = 0)
    {
        UiPanel panel = new() { Padding = 9, CaptionHeight = 0, GridRow = row, GridColumn = column };
        panel.Children.Add(child);
        return panel;
    }

    private static UiScrollPanel Scroll(UiElement content, Action<float> changed)
    {
        UiScrollPanel scroll = new() { MeasureContent = true, Focusable = false, OffsetChanged = changed };
        scroll.Children.Add(content);
        return scroll;
    }

    private static UiElement? Find(UiElement root, string? id)
    {
        return id is null ? null : root.Id == id && root.Enabled ? root : root.Children.Select(child => Find(child, id)).FirstOrDefault(child => child is not null);
    }

    private sealed class PreviewSurface : UiElement
    {
        private readonly ModelBrowserController controller;
        private readonly bool viewer;

        internal PreviewSurface(ModelBrowserController controller, bool viewer)
        {
            this.controller = controller;
            this.viewer = viewer;
            Focusable = true;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, theme.BorderDark);
            if (controller.PreviewImageAvailable)
            {
                canvas.Image(new(UiImageKind.HostArtwork, PreviewImageId), Bounds);
                if (controller.AssetsOpen && controller.VisualEditor is { PickingBones: true } picker)
                {
                    var points = picker.ProjectJoints(Bounds, controller.Camera);
                    for (int i = 0; i < points.Count; i++)
                    {
                        var point = points[i];
                        if (!Bounds.Contains(point.X, point.Y))
                        {
                            continue;
                        }
                        int parent = picker.PickModel.Bones[i].Parent;
                        if (parent >= 0 && Bounds.Contains(points[parent].X, points[parent].Y))
                        {
                            canvas.Line(point.X, point.Y, points[parent].X, points[parent].Y, new UiColor(71, 220, 244), 1.5f);
                        }
                        canvas.Fill(new UiRect(point.X - 3, point.Y - 3, 6, 6), new UiColor(255, 215, 94));
                    }
                }
            }
        }

        public override void Pointer(float x, float y)
        {
            if (!viewer)
            {
                controller.OpenViewer();
            }
            else if (controller.AssetsOpen)
            {
                if (controller.VisualEditor is { PickingBones: true } editor && editor.PickJoint(new(x, y), Bounds, controller.Camera))
                {
                    return;
                }
                controller.SetPreviewFocused();
            }
        }
    }
}
