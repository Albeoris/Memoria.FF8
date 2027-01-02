using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal static bool IsModDestination(string screen) => screen is "mods" or "mods-catalog" or "mods-downloads" or "mods-create" or ModDiagnosticsScreen;

    private IEnumerable<(string Screen, string Id, string Label)> ModDestinations()
    {
        yield return ("mods", "installed", SystemText("mods.library.installed", "Installed"));
        if (modLibrary is not null)
        {
            yield return ("mods-catalog", "catalog", SystemText("mods.library.catalog", "Catalog"));
            yield return ("mods-downloads", "downloads", SystemText("mods.library.downloads", "Downloads"));
        }
        if (!Ff7Settings)
        {
            yield return ("mods-create", "create", SystemText("mods.workspace.workshop", "Workshop"));
        }
        yield return (ModDiagnosticsScreen, "diagnostics", DiagnosticsText("title", "Diagnostics"));
    }

    private void OpenModDestination(string screen)
    {
        if (ScreenId == ModDiagnosticDetailsScreen)
        {
            modDiagnosticsFocus = ModDiagnosticsList;
            Back();
        }
        if (screen != ScreenId)
        {
            installedSearchEditing = false;
            catalogSearchEditing = false;
            CancelPendingCatalogComparison();
            Push(screen);
        }
    }

    private sealed class ModWorkspaceTabs : UiElement
    {
        private readonly UiButton active;
        private readonly float scale;

        public ModWorkspaceTabs(MenuController menus, string screen)
        {
            Id = "mod-workspace-tabs";
            scale = menus.TextScale;
            bool workshop = screen == "mods-create";
            UiButton? activeButton = null;
            foreach ((string destination, string id, string label) in menus.ModDestinations())
            {
                int jobs = destination == "mods-downloads" ? menus.OrdinaryJobs.Count(job => !job.IsHistory) : 0;
                UiButton button = new()
                {
                    Id = (workshop ? "mods-" : "") + id + "-tab",
                    Text = jobs == 0 ? label : $"{label} ({jobs})",
                    DrawBackground = false,
                    TextInset = 6,
                    FontSize = 17 * scale,
                    TextFlow = UiTextFlow.SingleLine,
                    TextAccent = destination == ModDiagnosticsScreen ? new(255, 201, 88) : null,
                    Click = () => menus.OpenModDestination(destination)
                };
                button.FocusChanged = focused =>
                {
                    if (focused && workshop)
                    {
                        menus.createModsFocusedControlId = button.Id;
                    }
                    else if (focused && menus.IsModDiagnosticsScreen)
                    {
                        menus.modDiagnosticsFocus = button.Id;
                    }
                    else if (focused)
                    {
                        menus.modFocusedControlId = button.Id;
                    }
                };
                Children.Add(button);
                if (destination == screen)
                {
                    activeButton = button;
                }
            }
            active = activeButton ?? throw new ArgumentOutOfRangeException(nameof(screen));
        }

        private int Columns(float width) => Math.Clamp((int)(width / (100 * MathF.Sqrt(scale))), 1, Children.Count);

        private int Rows(int columns) => (Children.Count + columns - 1) / columns;

        private float TabWidth(float available, int columns) => Math.Min(222 * scale, available / columns);

        public override UiSize Measure(UiSize available)
        {
            int columns = Columns(available.Width);
            float width = TabWidth(available.Width, columns);
            foreach (UiButton button in Children.Cast<UiButton>())
            {
                button.FontSize = Math.Min(17 * scale, Math.Max(13, (width - 18) / Math.Max(1, button.Text.Length * 0.62f)));
            }
            float height = Children.Max(button => button.Measure(new UiSize(width, available.Height)).Height);
            return new UiSize(available.Width, (height + 3) * Rows(columns));
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            int columns = Columns(bounds.Width);
            float width = TabWidth(bounds.Width, columns);
            float rowHeight = bounds.Height / Rows(columns);
            for (int index = 0; index < Children.Count; index++)
            {
                Children[index].Arrange(new UiRect(bounds.X + index % columns * width, bounds.Y + index / columns * rowHeight, Math.Max(0, width - 1), Math.Max(0, rowHeight - 3)));
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.RowSeparator(canvas, new UiRect(Bounds.X, Bounds.Bottom - 1, Bounds.Width, 1));
            UiColor color = active.TextAccent is { } accent ? theme.ReadableAccent(accent) : theme.Foreground;
            canvas.Fill(new UiRect(active.Bounds.X, active.Bounds.Bottom, active.Bounds.Width, 3), color);
        }
    }
}
