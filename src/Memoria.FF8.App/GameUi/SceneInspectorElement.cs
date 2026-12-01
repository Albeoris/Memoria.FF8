using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed class SceneInspectorWorkspace(SceneInspectorController controller)
{
    internal const int PreviewImageId = 93003;
    private const float Width = 1280;
    private const float Height = 720;
    private UiView? view;
    private UiElement? preview;
    private UiScrollPanel? entriesScroll;
    private UiScrollPanel? detailsScroll;
    private UiElement? focus;
    private int page = -1;
    private int detailsPage = -1;
    private float rowOffset;
    private float detailOffset;
    private string? version;

    internal UiRect WindowPreviewBounds(int width, int height)
    {
        UiView active = BuildView();
        active.Resize(width, height);
        _ = active.FocusedElement;
        float scale = Math.Min(width / Width, height / Height);
        UiRect bounds = preview?.Bounds ?? default;
        return new(bounds.X * scale, bounds.Y * scale, bounds.Width * scale, bounds.Height * scale);
    }

    internal void ScrollAt(float x, float y, int wheel)
    {
        UiView active = BuildView();
        float scale = Math.Min(active.ViewportWidth / Width, active.ViewportHeight / Height);
        x /= scale;
        y /= scale;
        UiScrollPanel? scroll = detailsScroll?.Bounds.Contains(x, y) == true ? detailsScroll : entriesScroll?.Bounds.Contains(x, y) == true ? entriesScroll : null;
        scroll?.ScrollBy(-wheel / 120f * 70 * controller.TextScale);
    }

    internal UiView BuildView()
    {
        int start = controller.Page * SceneInspectorController.RowsPerPage;
        var entries = controller.Entries.Skip(start).Take(SceneInspectorController.RowsPerPage).ToArray();
        string stamp = string.Join("|", controller.Snapshot?.FieldName, controller.Snapshot?.FieldId, controller.Snapshot?.Frame, controller.Kind, controller.Filter, controller.Focus,
            controller.SelectedIndex, controller.PageCount, controller.DetailPage, controller.DetailPageCount, controller.Message, controller.TextScale, controller.InterfaceLanguage?.Invoke(),
            string.Join("\n", entries.Select(entry => entry.Id + ":" + entry.Name + ":" + entry.Enabled)), string.Join("\n", controller.VisibleDetails));
        if (stamp == version && view is not null)
        {
            return view;
        }
        version = stamp;
        float width = view?.ViewportWidth ?? Width;
        float height = view?.ViewportHeight ?? Height;
        focus = null;
        if (controller.Page != page)
        {
            page = controller.Page;
            rowOffset = 0;
        }
        if (controller.DetailPage != detailsPage)
        {
            detailsPage = controller.DetailPage;
            detailOffset = 0;
        }

        UiPanel root = new() { Padding = 16, DrawBackground = false, CaptionHeight = 0 };
        UiGrid layout = new() { Gap = 9 };
        layout.ColumnDefinitions.Add(UiGridLength.Star());
        layout.RowDefinitions.Add(UiGridLength.Auto);
        layout.RowDefinitions.Add(UiGridLength.Star());
        layout.RowDefinitions.Add(UiGridLength.Auto);
        root.Children.Add(layout);
        string header = controller.Snapshot is { } field
            ? controller.FormatSystemText("inspector.workspace.title", "Field inspector · {0}", field.FieldName)
            : Text("inspector.ui.sceneinspectorelement.drawself.no.field.scene.is.loaded", "No field scene is loaded");
        layout.Children.Add(Panel(Label(header, 24)));

        UiGrid body = Grid([1.13f, 0.87f]);
        body.GridRow = 1;
        body.RowDefinitions[0] = UiGridLength.Star();
        preview = new PreviewSurface(controller) { Id = "scene-inspector-preview" };
        body.Children.Add(preview);
        UiGrid checks = new() { GridColumn = 1, Gap = 7 };
        checks.ColumnDefinitions.Add(UiGridLength.Star());
        checks.RowDefinitions.Add(UiGridLength.Star());
        checks.RowDefinitions.Add(UiGridLength.Star(0.7f));
        checks.Children.Add(Entries(entries, start));
        checks.Children.Add(Details());
        body.Children.Add(checks);
        layout.Children.Add(body);

        UiGrid footer = Grid([3.2f, 1.4f, 1.4f, 1]);
        footer.Children.Add(Label(controller.Message, 16));
        footer.Children.Add(Button("scene-inspector-toggle", controller.Selected?.Enabled == true ? Text("inspector.workspace.disable", "Disable selected") : Text("inspector.workspace.enable", "Enable selected"), controller.ToggleSelected, enabled: controller.Selected is not null, column: 1));
        UiElement reset = Button("scene-inspector-reset", Text("inspector.ui.sceneinspectorelement.drawself.reset.all", "Reset all"), controller.ResetAll, enabled: controller.Snapshot is not null, column: 2);
        UiElement back = Button("scene-inspector-back", Text("common.back", "Back"), controller.Close, column: 3);
        footer.Children.Add(reset);
        footer.Children.Add(back);
        layout.Children.Add(Panel(footer, row: 2));

        if (controller.Focus is SceneInspectorFocus.Reset or SceneInspectorFocus.Back)
        {
            focus = controller.Focus == SceneInspectorFocus.Reset ? reset : back;
        }
        view = new UiView(root) { DesignWidth = Width, DesignHeight = Height, ViewportMode = UiViewportMode.Expand, Cancel = controller.Close };
        view.Resize(width, height);
        _ = view.FocusedElement;
        entriesScroll!.Offset = rowOffset;
        detailsScroll!.Offset = detailOffset;
        if (focus is not null)
        {
            view.Focus(focus);
        }
        return view;
    }

    private UiElement Entries(SceneInspectorEntry[] pageEntries, int start)
    {
        UiStack rows = Stack();
        UiGrid tabs = Grid([1, 1, 1]);
        foreach (SceneInspectorKind kind in Enum.GetValues<SceneInspectorKind>())
        {
            tabs.Children.Add(Button($"scene-inspector-kind-{kind}", controller.KindLabel(kind), () => controller.SetKind(kind), value: controller.Kind == kind ? "›" : "", column: (int)kind));
        }
        rows.Children.Add(tabs);
        UiElement filter = Button("scene-inspector-filter", Text("inspector.workspace.filter", "Filter"), controller.CycleFilter, value: controller.FilterLabel);
        rows.Children.Add(filter);
        if (controller.Focus == SceneInspectorFocus.Filter)
        {
            focus = filter;
        }
        rows.Children.Add(Label(controller.FormatSystemText("inspector.workspace.page", "{0} entries · Page {1} / {2}", controller.Entries.Count, controller.Page + 1, controller.PageCount), 16));

        for (int relative = 0; relative < pageEntries.Length; relative++)
        {
            int index = start + relative;
            SceneInspectorEntry entry = pageEntries[relative];
            UiElement item = Button($"scene-inspector-entry-{index}", entry.Name, () => controller.Select(index), value: entry.Enabled ? Text("inspector.ui.sceneinspectorelement.drawself.on", "On") : Text("inspector.ui.sceneinspectorelement.drawself.off", "Off"));
            rows.Children.Add(item);
            if (controller.Focus == SceneInspectorFocus.Entries && controller.SelectedIndex == index)
            {
                focus = item;
            }
        }
        if (pageEntries.Length == 0)
        {
            rows.Children.Add(Label(Text("inspector.ui.sceneinspectorelement.drawself.no.entries.match.this.tab.and.filter", "No entries match this tab and filter."), 16));
        }
        rows.Children.Add(Pager("scene-inspector-entry-page", () => controller.Navigate(MenuInput.PageUp), () => controller.Navigate(MenuInput.PageDown), controller.Page > 0, controller.Page + 1 < controller.PageCount));
        entriesScroll = Scroll(rows, offset => rowOffset = offset);
        return Panel(entriesScroll);
    }

    private UiElement Details()
    {
        UiStack details = Stack();
        details.Children.Add(Label(controller.Selected?.Name ?? Text("inspector.ui.sceneinspectorelement.drawself.details", "Details"), 20));
        string scope = controller.Kind switch
        {
            SceneInspectorKind.Event => Text("inspector.ui.sceneinspectorelement.drawself.suspends.one.script.in.place.other.scripts", "Suspends one script in place. Other scripts waiting for it may remain blocked."),
            SceneInspectorKind.Object => Text("inspector.ui.sceneinspectorelement.drawself.object.visibility.affects.the.preview.its.event", "Object visibility affects the preview. Its event scripts continue independently."),
            _ => Text("inspector.ui.sceneinspectorelement.drawself.toggle.field.background.layers.and.preview.their", "Toggle field background layers and preview their composition.")
        };
        details.Children.Add(Label(scope, 16));
        if (controller.Snapshot is { } field)
        {
            details.Children.Add(Label(controller.FormatSystemText("inspector.workspace.coordinates", "Field {0} · frame {1}", field.FieldId, field.Frame), 15));
        }
        foreach (string line in controller.VisibleDetails)
        {
            details.Children.Add(Label(line, 16));
        }
        if (controller.DetailPageCount > 1)
        {
            details.Children.Add(Pager("scene-inspector-detail-page", () => controller.ChangeDetailPage(-1), () => controller.ChangeDetailPage(1), controller.DetailPage > 0, controller.DetailPage + 1 < controller.DetailPageCount));
        }
        detailsScroll = Scroll(details, offset => detailOffset = offset);
        return Panel(detailsScroll, row: 1);
    }

    private UiGrid Pager(string id, Action previous, Action next, bool hasPrevious, bool hasNext)
    {
        UiGrid pager = Grid([1, 1]);
        pager.Children.Add(Button(id + "-previous", Text("textures.page.previous", "Previous page"), previous, enabled: hasPrevious));
        pager.Children.Add(Button(id + "-next", Text("textures.page.next", "Next page"), next, enabled: hasNext, column: 1));
        return pager;
    }

    private UiActionSettingRow Button(string id, string label, Action click, bool enabled = true, string value = "", int column = 0) => new()
    {
        Id = id,
        Text = label,
        Value = value,
        FontSize = 17 * controller.TextScale,
        ContentMeasured = true,
        Enabled = enabled,
        GridColumn = column,
        Click = click
    };

    private UiLabel Label(string label, float size) => new() { Text = label, FontSize = size * controller.TextScale, TextFlow = UiTextFlow.Wrap };
    private string Text(string key, string english) => controller.SystemText(key, english);
    private static UiStack Stack() => new() { UseMeasuredSizes = true, Gap = 5 };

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

    private static UiPanel Panel(UiElement child, int row = 0)
    {
        UiPanel panel = new() { Padding = 8, CaptionHeight = 0, GridRow = row };
        panel.Children.Add(child);
        return panel;
    }

    private static UiScrollPanel Scroll(UiElement content, Action<float> changed)
    {
        UiScrollPanel scroll = new() { MeasureContent = true, Focusable = false, OffsetChanged = changed };
        scroll.Children.Add(content);
        return scroll;
    }

    private sealed class PreviewSurface(SceneInspectorController controller) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            if (controller.SyntheticPreviewAvailable)
            {
                canvas.Image(new(UiImageKind.HostArtwork, PreviewImageId), Bounds);
            }
        }
    }
}
