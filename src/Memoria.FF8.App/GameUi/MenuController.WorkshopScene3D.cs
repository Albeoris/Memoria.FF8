using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static readonly (string Id, string Title, string[] Entries)[] Scene3DWorkshopGroups =
    [
        ("resources", "Resources", ["import", "reimport", "export"]),
        ("camera", "Camera and placement", ["view", "instance", "enabled", "project", "frame-fit", "camera-motion", "pose", "calibrate", "placement", "surface"]),
        ("animation", "Animation", ["clip", "clip-play", "clip-time"]),
        ("background", "Background and states", ["replace", "modules", "capture-states", "cover-states"]),
        ("preview", "View", ["inspection", "orbit", "preview", "compare", "lighting"])
    ];

    private static readonly string[] Scene3DHeaderEntryIds = ["save", "undo", "redo", "close"];
    private string scene3DWorkspaceGroup = "resources";
    internal Func<string>? Scene3DWorkshopContext { get; set; }
    private UiRect scene3DWorkshopCanvas;

    internal UiRect GetScene3DWorkshopCanvas()
    {
        UiView view = BuildView();
        (float originX, float originY) = view.ToDesignPoint(0, 0);
        (float endX, float endY) = view.ToDesignPoint(view.ViewportWidth, view.ViewportHeight);
        float scaleX = view.ViewportWidth / (endX - originX);
        float scaleY = view.ViewportHeight / (endY - originY);
        return new((scene3DWorkshopCanvas.X - originX) * scaleX, (scene3DWorkshopCanvas.Y - originY) * scaleY, scene3DWorkshopCanvas.Width * scaleX, scene3DWorkshopCanvas.Height * scaleY);
    }

    private UiElement BuildScene3DWorkshop()
    {
        bool main = ScreenId == "field-scene-3d-edit";
        IReadOnlyList<MenuEntry> entries = Entries;
        (string Id, string Title, string[] Entries) group = Scene3DWorkshopGroups.First(group => group.Id == scene3DWorkspaceGroup);
        UiStack navigation = WorkshopStack();
        navigation.Padding = new(6);
        if (main)
        {
            foreach ((string id, string title, string[] commands) in Scene3DWorkshopGroups)
            {
                string label = WorkshopText("scene.group." + id, title);
                navigation.Children.Add(WorkshopRow("scene3d-group-" + id, label, "", () =>
                {
                    scene3DWorkspaceGroup = id;
                    int first = entries.ToList().FindIndex(entry => entry.Enabled && commands.Contains(entry.Id, StringComparer.Ordinal));
                    if (first >= 0)
                    {
                        Select(first, entries.Count);
                    }
                    else
                    {
                        _view = null;
                    }
                }, selected: id == scene3DWorkspaceGroup, compact: true));
            }
        }
        else
        {
            navigation.Children.Add(WorkshopRow("scene3d-workshop-back", SystemText("common.back", "Back"), "", Back, compact: true));
        }

        UiStack inspector = WorkshopStack();
        inspector.Children.Add(WorkshopLabel(main ? WorkshopText("scene.group." + group.Id, group.Title) : CurrentScreen.Title, 20));
        for (int index = 0; index < entries.Count; index++)
        {
            int command = index;
            MenuEntry entry = entries[index];
            if (main && !group.Entries.Contains(entry.Id, StringComparer.Ordinal))
            {
                continue;
            }
            inspector.Children.Add(WorkshopRow(entry.Id, entry.Label, entry.DisabledReason ?? entry.Help, () => Activate(command), entry.Enabled, focus: TrackWorkshopPageFocus));
        }
        foreach (string details in CurrentScreen.Details(this).Where(details => !string.IsNullOrWhiteSpace(details)))
        {
            inspector.Children.Add(WorkshopLabel(details, 15, true));
        }

        UiStack toolbar = new() { Orientation = UiOrientation.Horizontal, Gap = 6 };
        if (main)
        {
            foreach (string commandId in Scene3DHeaderEntryIds)
            {
                int index = entries.ToList().FindIndex(entry => entry.Id == commandId);
                if (index >= 0)
                {
                    MenuEntry entry = entries[index];
                    UiButton button = new()
                    {
                        Id = entry.Id, Text = entry.Label, Enabled = entry.Enabled, FontSize = 17 * TextScale, TextFlow = UiTextFlow.Wrap, TextInset = 10, Click = () => Activate(index),
                        FocusChanged = focused =>
                        {
                            if (focused)
                            {
                                TrackWorkshopPageFocus(entry.Id);
                            }
                        }
                    };
                    toolbar.Children.Add(button);
                }
            }
        }
        UiScrollPanel rail = WorkshopScroll("scene3d-navigation", navigation);
        UiScrollPanel detail = WorkshopScroll("scene3d-inspector", inspector);
        return new Scene3DWorkshopElement(this, WorkshopLabel(Scene3DWorkshopContext?.Invoke() ?? CurrentScreen.Title, 18), toolbar, rail, detail);
    }

    private sealed class Scene3DWorkshopElement : UiElement
    {
        private readonly MenuController menus;
        private readonly UiLabel title;
        private readonly UiStack toolbar;
        private readonly UiScrollPanel navigation;
        private readonly UiScrollPanel inspector;

        public Scene3DWorkshopElement(MenuController menus, UiLabel title, UiStack toolbar, UiScrollPanel navigation, UiScrollPanel inspector)
        {
            this.menus = menus;
            this.title = title;
            this.toolbar = toolbar;
            this.navigation = navigation;
            this.inspector = inspector;
            Children.Add(title);
            Children.Add(toolbar);
            Children.Add(navigation);
            Children.Add(inspector);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float unit = menus.TextScale;
            const float gap = 6;
            UiRect inner = bounds.Inset(gap);
            float titleHeight = Math.Min(58 * unit, title.Measure(new(inner.Width, float.PositiveInfinity)).Height);
            title.Arrange(new(inner.X, inner.Y, inner.Width, titleHeight));
            float top = inner.Y + titleHeight + gap;
            if (toolbar.Children.Count > 0)
            {
                float buttonWidth = (inner.Width - toolbar.Gap * (toolbar.Children.Count - 1)) / toolbar.Children.Count;
                float toolbarHeight = toolbar.Children.Max(button => button.Measure(new(buttonWidth, float.PositiveInfinity)).Height);
                toolbar.Arrange(new(inner.X, top, inner.Width, toolbarHeight));
                top = toolbar.Bounds.Bottom + gap;
            }
            float height = Math.Max(0, inner.Bottom - top);
            bool compact = bounds.Width < 930;
            float navigationWidth = inner.Width * (compact ? 0.30f : 0.20f);
            navigation.Arrange(new(inner.X, top, navigationWidth, height));
            float right = navigation.Bounds.Right + gap;
            if (compact)
            {
                float canvasHeight = height * 0.52f;
                menus.scene3DWorkshopCanvas = new(right, top, Math.Max(0, inner.Right - right), canvasHeight);
                inspector.Arrange(new(right, top + canvasHeight + gap, Math.Max(0, inner.Right - right), Math.Max(0, height - canvasHeight - gap)));
            }
            else
            {
                float inspectorWidth = inner.Width * 0.27f;
                inspector.Arrange(new(inner.Right - inspectorWidth, top, inspectorWidth, height));
                menus.scene3DWorkshopCanvas = new(right, top, Math.Max(0, inspector.Bounds.X - right - gap), height);
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
            canvas.Fill(menus.scene3DWorkshopCanvas, new UiColor(12, 17, 25));
            canvas.Fill(navigation.Bounds, theme.BorderDark);
            canvas.Fill(inspector.Bounds, theme.BorderDark);
        }
    }
}
