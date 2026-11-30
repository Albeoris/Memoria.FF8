using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed class TextureBrowserWorkspace(TextureBrowserController controller)
{
    private UiView? view;
    private UiSettingsWorkspace? workspace;
    private UiScrollPanel? inspectorScroll;
    private UiScrollPanel? navigationScroll;
    private UiScrollPanel? contentScroll;
    private ViewState? state;
    private bool inspectorOpen;
    private bool navigationOpen;
    private bool expanded;
    private float inspectorOffset;
    private float navigationOffset;
    private float contentOffset;

    public bool IsModal => expanded || inspectorOpen || navigationOpen && workspace?.CompactNavigation == true;

    public void FocusCommands()
    {
        if (workspace?.CompactNavigation == true)
        {
            navigationOpen = true;
        }
    }

    public void ToggleInspector()
    {
        navigationOpen = false;
        inspectorOpen = !inspectorOpen;
    }

    public bool CloseModal()
    {
        if (expanded)
        {
            expanded = false;
            return true;
        }
        if (inspectorOpen)
        {
            inspectorOpen = false;
            return true;
        }
        if (navigationOpen)
        {
            navigationOpen = false;
            return true;
        }
        return false;
    }

    public void Confirm()
    {
        BuildView().Key(UiKey.Confirm);
    }

    public bool HandleModalInput(MenuInput input)
    {
        if (!IsModal)
        {
            return false;
        }
        if (input == MenuInput.Cancel)
        {
            CloseModal();
            return true;
        }
        if (expanded || inspectorOpen)
        {
            if (input == MenuInput.Confirm && (expanded || controller.PreviewAvailable || controller.ImportedPreviewAvailable))
            {
                expanded = !expanded;
            }
            if (input == MenuInput.Alternate)
            {
                CloseModal();
            }
            if (input is MenuInput.PageUp or MenuInput.PageDown or MenuInput.Up or MenuInput.Down)
            {
                float pages = input is MenuInput.PageUp or MenuInput.PageDown ? 0.8f : 0.15f;
                if (inspectorScroll is { } scroll)
                {
                    scroll.ScrollBy((input is MenuInput.PageUp or MenuInput.Up ? -pages : pages) * scroll.Bounds.Height);
                }
            }
            return true;
        }
        if (input == MenuInput.Confirm)
        {
            Confirm();
            return true;
        }
        if (input is MenuInput.Up or MenuInput.Down)
        {
            BuildView().Key(input == MenuInput.Up ? UiKey.Up : UiKey.Down);
            return true;
        }
        return false;
    }

    public UiView BuildView()
    {
        int first = controller.Page * TextureBrowserController.RowsPerPage;
        string? destination = controller.WriteDestination?.Invoke();
        bool reviewing = controller.HasImportReview?.Invoke() == true;
        string[] labels = controller.Rows.Skip(first).Take(TextureBrowserController.RowsPerPage).Select(controller.RowLabel).ToArray();
        ViewState next = new(controller.Rows, string.Join("\n", labels), controller.Index, controller.Scope, controller.Resolved, controller.Search, controller.SearchFocused, controller.CommandsFocused, controller.CommandIndex, controller.Selection.Count, controller.TextScale, controller.Busy, controller.Filtering, controller.Matching, controller.PreviewAvailable, controller.ImportedPreviewAvailable, controller.ScopeDescription, controller.Message, reviewing, destination, expanded, navigationOpen, inspectorOpen);
        if (view is not null && next == state)
        {
            return view;
        }

        if (state?.Index != next.Index)
        {
            inspectorOffset = 0;
        }
        if (state?.Index / TextureBrowserController.RowsPerPage != controller.Page)
        {
            contentOffset = 0;
        }
        float width = view?.ViewportWidth ?? 1280;
        float height = view?.ViewportHeight ?? 720;
        state = next;
        UiPanel root = new() { Padding = 14, DrawBackground = false, CaptionHeight = 0 };
        UiElement? selection = null;

        if (expanded)
        {
            root.Children.Add(BuildExpandedPreview());
        }
        else
        {
            navigationScroll = Scroller(BuildCommands(reviewing), offset => navigationOffset = offset);
            contentScroll = Scroller(BuildRows(out selection), offset => contentOffset = offset);
            inspectorScroll = Scroller(BuildInspector(destination, reviewing), offset => inspectorOffset = offset);
            workspace = new()
            {
                Navigation = Panel(navigationScroll),
                Content = Panel(contentScroll),
                Inspector = Panel(inspectorScroll),
                Header = BuildHeader(),
                Footer = BuildFooter(),
                TextScale = controller.TextScale,
                NavigationOpen = navigationOpen,
                InspectorOpen = inspectorOpen
            };
            root.Children.Add(workspace);
        }

        view = new UiView(root) { DesignWidth = 1280, DesignHeight = 720, ViewportMode = UiViewportMode.Expand, Cancel = controller.Cancel };
        view.Resize(width, height);
        _ = view.FocusedElement;
        RestoreOffset(navigationScroll, navigationOffset);
        RestoreOffset(contentScroll, contentOffset);
        RestoreOffset(inspectorScroll, inspectorOffset);
        if (!expanded && controller.CommandsFocused && !inspectorOpen)
        {
            selection = navigationScroll?.Children[0].Children.FirstOrDefault(child => child.Id == $"texture-command-{controller.CommandIndex}");
            if (selection is not null)
            {
                navigationScroll?.EnsureVisible(selection);
            }
        }
        else if (selection is not null)
        {
            contentScroll?.EnsureVisible(selection);
        }
        view.Focus(selection);
        return view;

        static void RestoreOffset(UiScrollPanel? panel, float offset)
        {
            if (panel is { Bounds.IsEmpty: false })
            {
                panel.Offset = offset;
            }
        }
    }

    private UiElement BuildHeader()
    {
        UiGrid header = Grid([5, 1.4f, 1.4f]);
        header.Children.Add(Label(controller.Text("textures.title", "FFVIII · Textures"), 24));
        header.Children.Add(Button(controller.Text("textures.commands", "Commands"), () =>
        {
            inspectorOpen = false;
            navigationOpen = !navigationOpen;
        }, "texture-commands", column: 1));
        header.Children.Add(Button(controller.Text("debug.ff7.details", "Details"), ToggleInspector, "texture-details", column: 2));
        return Panel(header);
    }

    private UiElement BuildFooter()
    {
        UiGrid footer = Grid([5, 1]);
        footer.Children.Add(Label(controller.Filtering ? controller.Text("textures.filtering", "Filtering catalog...") : controller.Message, 16));
        footer.Children.Add(Button(controller.Busy ? controller.Text("textures.cancel", "Cancel") : controller.Text("common.back", "Back"), controller.Cancel, "texture-back", column: 1));
        return Panel(footer);
    }

    private UiElement BuildCommands(bool reviewing)
    {
        string[] commands =
        [
            controller.Text("textures.scope.scene", "Current scene"),
            controller.Text("textures.scope.all", "All textures"),
            controller.Text("textures.scope.selected", "Selected"),
            controller.Resolved ? controller.Text("textures.source.resolved", "Resolved") : controller.Text("textures.source.original", "Original"),
            controller.Text("textures.export", "Export folder"),
            reviewing ? controller.Text("textures.import.write", "Import selected replacements") : controller.Text("textures.import", "Review folder"),
            controller.Text("textures.import.reimport", "Review again"),
            controller.Text("textures.open.folder", "Open working folder"),
            controller.Text("textures.import.files.review", "Review files"),
            controller.Text("textures.open.mod", "Open mod folder"),
            controller.Text("textures.mods", "Mods")
        ];
        UiStack rows = Stack();
        if (navigationOpen)
        {
            rows.Children.Add(Button(controller.Text("common.back", "Back"), () => navigationOpen = false, "texture-close-commands"));
        }
        for (int index = 0; index < commands.Length; index++)
        {
            int command = index;
            string stateMarker = index < 3 && controller.Scope == index || controller.CommandsFocused && controller.CommandIndex == index ? "›" : "";
            rows.Children.Add(Button(commands[index], () =>
            {
                navigationOpen = false;
                controller.Execute(command);
            }, $"texture-command-{index}", stateMarker));
        }
        return rows;
    }

    private UiElement BuildRows(out UiElement? selection)
    {
        selection = null;
        UiStack rows = Stack();
        rows.Children.Add(Button(controller.Text("textures.search.caption", "Search textures"), controller.FocusSearch, "texture-search", controller.Search));
        if (controller.SearchFocused)
        {
            rows.Children.Add(Label(controller.Text("textures.search.editing", "Type to filter. Confirm to finish."), 16));
        }
        rows.Children.Add(Label(controller.FormatText("textures.summary", "{0} targets / {1} checked · Page {2} / {3}", controller.Leaves.Count, controller.Selection.Count, controller.Page + 1, Math.Max(1, (controller.Rows.Count + TextureBrowserController.RowsPerPage - 1) / TextureBrowserController.RowsPerPage)), 16));
        if (!controller.Matching)
        {
            UiGrid marks = Grid([1, 1, 1]);
            marks.Children.Add(Button(controller.Text("textures.select.all", "All"), controller.SelectAll, "texture-mark-all"));
            marks.Children.Add(Button(controller.Text("textures.select.clear", "Clear"), controller.ClearSelection, "texture-clear", column: 1));
            marks.Children.Add(Button(controller.Text("textures.select.filtered", "Filter"), controller.SelectFiltered, "texture-filtered", column: 2));
            rows.Children.Add(marks);
        }

        int start = controller.Page * TextureBrowserController.RowsPerPage;
        for (int index = start; index < Math.Min(start + TextureBrowserController.RowsPerPage, controller.Rows.Count); index++)
        {
            int row = index;
            UiActionSettingRow item = Button(controller.RowLabel(controller.Rows[row]), () => controller.Select(row), $"texture-target-{row}", row == controller.Index ? "›" : "");
            rows.Children.Add(item);
            if (row == controller.Index)
            {
                selection = item;
            }
        }
        UiGrid actions = Grid([2, 1, 1]);
        if (controller.Selected is { } selected)
        {
            string label = controller.Matching ? controller.Text("textures.match.choose", "Use candidate") : controller.Text("textures.selection.toggle", "Mark or unmark");
            if (selected.GroupNode)
            {
                label = controller.Text("textures.selection.expand", "Expand or collapse");
            }
            actions.Children.Add(Button(label, selected.GroupNode ? controller.ToggleExpansion : controller.Toggle, "texture-act-on-target"));
        }
        actions.Children.Add(Button(controller.Text("textures.page.previous", "Previous page"), () => controller.Navigate(MenuInput.PageUp), "texture-previous", column: 1));
        actions.Children.Add(Button(controller.Text("textures.page.next", "Next page"), () => controller.Navigate(MenuInput.PageDown), "texture-next", column: 2));
        rows.Children.Add(actions);
        return rows;
    }

    private UiElement BuildInspector(string? destination, bool reviewing)
    {
        UiStack details = Stack();
        if (inspectorOpen)
        {
            details.Children.Add(Button(controller.Text("common.back", "Back"), ToggleInspector, "texture-close-details"));
        }
        if (reviewing && !string.IsNullOrEmpty(destination))
        {
            details.Children.Add(Label(controller.FormatText("textures.destination", "Write to {0}", destination), 19));
        }
        details.Children.Add(Label(controller.ScopeDescription, 16));
        if (controller.Selected is { } selected)
        {
            details.Children.Add(Label(selected.Name, 20));
        }
        if (controller.PreviewAvailable || controller.ImportedPreviewAvailable)
        {
            details.Children.Add(Button(controller.Text("textures.preview.expand", "Expand preview"), () => expanded = true, "texture-expand-preview"));
            details.Children.Add(BuildImages(155));
        }
        if (controller.Selected is { } detail)
        {
            details.Children.Add(Label(detail.Detail, 17));
        }
        return details;
    }

    private UiElement BuildExpandedPreview()
    {
        UiGrid dialog = new() { Gap = 9, Padding = 9 };
        dialog.RowDefinitions.Add(UiGridLength.Auto);
        dialog.RowDefinitions.Add(UiGridLength.Star());
        dialog.RowDefinitions.Add(UiGridLength.Auto);
        dialog.ColumnDefinitions.Add(UiGridLength.Star());
        dialog.Children.Add(Label(controller.Selected?.Name ?? controller.Text("textures.title", "FFVIII · Textures"), 24));
        UiElement images = BuildImages(null);
        images.GridRow = 1;
        dialog.Children.Add(images);
        UiElement close = Button(controller.Text("common.back", "Back"), () => expanded = false, "texture-close-preview");
        close.GridRow = 2;
        dialog.Children.Add(close);
        return Panel(dialog);
    }

    private UiElement BuildImages(float? height)
    {
        bool both = controller.Matching && controller.ImportedPreviewAvailable;
        UiGrid grid = Grid(both ? [1, 1] : [1]);
        grid.RowDefinitions.Clear();
        grid.RowDefinitions.Add(UiGridLength.Auto);
        grid.RowDefinitions.Add(height.HasValue ? UiGridLength.Pixel(height.Value) : UiGridLength.Star());
        string source = controller.Resolved ? controller.Text("textures.match.resolved", "Candidate: Resolved") : controller.Text("textures.match.original", "Candidate: Original");
        AddImage(source, TextureBrowserController.PreviewImageId, controller.PreviewAvailable, 0, "texture-candidate-image");
        if (both)
        {
            AddImage(controller.Text("textures.match.imported", "Imported image"), TextureBrowserController.ImportedPreviewImageId, true, 1, "texture-imported-image");
        }
        return grid;

        void AddImage(string text, int image, bool available, int column, string id)
        {
            UiLabel caption = Label(text, 15);
            caption.GridColumn = column;
            grid.Children.Add(caption);
            if (available)
            {
                grid.Children.Add(new UiImage { Id = id, Source = new(UiImageKind.HostArtwork, image), GridColumn = column, GridRow = 1 });
            }
        }
    }

    private UiActionSettingRow Button(string title, Action run, string id, string value = "", int column = 0) => new()
    {
        Id = id,
        Text = title,
        Value = value,
        FontSize = 17 * controller.TextScale,
        ContentMeasured = true,
        TextInset = 12,
        GridColumn = column,
        Click = run
    };

    private UiLabel Label(string title, float size) => new() { Text = title, FontSize = size * controller.TextScale, TextFlow = UiTextFlow.Wrap };
    private static UiStack Stack() => new() { Gap = 5, UseMeasuredSizes = true };
    private static UiGrid Grid(float[] columns)
    {
        UiGrid grid = new() { Gap = 6 };
        grid.RowDefinitions.Add(UiGridLength.Auto);
        foreach (float column in columns)
        {
            grid.ColumnDefinitions.Add(UiGridLength.Star(column));
        }
        return grid;
    }

    private static UiPanel Panel(UiElement child)
    {
        UiPanel panel = new() { Padding = 8, CaptionHeight = 0 };
        panel.Children.Add(child);
        return panel;
    }

    private static UiScrollPanel Scroller(UiElement content, Action<float> changed)
    {
        UiScrollPanel scroll = new() { MeasureContent = true, OffsetChanged = changed, Focusable = false };
        scroll.Children.Add(content);
        return scroll;
    }

    private sealed record ViewState(IReadOnlyList<TextureBrowserRow> Rows, string Labels, int Index, int Scope, bool Resolved,
        string Search, bool SearchFocused, bool CommandsFocused, int CommandIndex, int Count, float Scale, bool Busy, bool Filtering,
        bool Matching, bool PreviewAvailable, bool ImportedPreviewAvailable, string ScopeDescription, string Message, bool Reviewing,
        string? Destination, bool Expanded, bool NavigationOpen, bool InspectorOpen);
}
