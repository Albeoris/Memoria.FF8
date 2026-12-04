using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static bool IsModDestination(string screen) => screen is "mods" or "mods-catalog" or "mods-downloads" or "mods-create";

    private void OpenModDestination(string screen)
    {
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
            foreach ((string destination, string id, string label) in new[]
            {
                ("mods", "installed", menus.SystemText("mods.library.installed", "Installed")),
                ("mods-catalog", "catalog", menus.SystemText("mods.library.catalog", "Catalog")),
                ("mods-downloads", "downloads", menus.SystemText("mods.library.downloads", "Downloads")),
                ("mods-create", "create", menus.SystemText("mods.workspace.workshop", "Workshop"))
            })
            {
                if (menus.modLibrary is null && destination is "mods-catalog" or "mods-downloads")
                {
                    continue;
                }
                int jobs = destination == "mods-downloads" ? menus.OrdinaryJobs.Count(job => !job.IsHistory) : 0;
                UiButton button = new()
                {
                    Id = (workshop ? "mods-" : "") + id + "-tab",
                    Text = jobs == 0 ? label : $"{label} ({jobs})",
                    DrawBackground = false,
                    TextInset = 6,
                    FontSize = 17 * scale,
                    TextFlow = UiTextFlow.SingleLine,
                    Click = () => menus.OpenModDestination(destination)
                };
                button.FocusChanged = focused =>
                {
                    if (focused && workshop)
                    {
                        menus.createModsFocusedControlId = button.Id;
                    }
                    else if (focused)
                    {
                        menus.modFocusedControlId = button.Id;
                    }
                };
                Children.Add(button);
            }
            int index = screen switch
            {
                "mods" => 0,
                "mods-catalog" => 1,
                "mods-downloads" => 2,
                _ => Children.Count - 1
            };
            active = (UiButton)Children[index];
        }

        private float TabWidth(float available) => Math.Min(222 * scale, available / Children.Count);

        public override UiSize Measure(UiSize available)
        {
            float width = TabWidth(available.Width);
            foreach (UiButton button in Children.Cast<UiButton>())
            {
                button.FontSize = Math.Min(17 * scale, Math.Max(13, (width - 18) / Math.Max(1, button.Text.Length * 0.62f)));
            }
            float height = Children.Max(button => button.Measure(new UiSize(width, available.Height)).Height);
            return new UiSize(available.Width, height + 3);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float width = TabWidth(bounds.Width);
            for (int index = 0; index < Children.Count; index++)
            {
                Children[index].Arrange(new UiRect(bounds.X + index * width, bounds.Y, width, Math.Max(0, bounds.Height - 3)));
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.RowSeparator(canvas, new UiRect(Bounds.X, Bounds.Bottom - 1, Bounds.Width, 1));
            canvas.Fill(new UiRect(active.Bounds.X, Bounds.Bottom - 3, active.Bounds.Width, 3), theme.Foreground);
        }
    }
}
