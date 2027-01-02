using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static readonly string[] WorkshopFamilies = ["lighting", "scene", "gf", "localization", "assets", "field"];
    private string workshopFamily = "lighting";
    private string createModsFocusedControlId = "workshop-family-lighting";
    private readonly Dictionary<string, float> workshopScrollOffsets = new(StringComparer.Ordinal);
    internal Func<bool>? WorkshopSceneAvailable { get; set; }
    internal Action<string>? OpenWorkshopLocalization { get; set; }

    private bool IsWorkshopHome => ScreenId == "mods-create";
    internal bool IsWorkshopAuthoringScreen => IsWorkshopHome || IsGuardianAbilityWorkspace || IsScene3DCanvasScreen || ScreenId is "workshop-field-editor" or "workshop-package" or "workshop-package-characters" or "lighting-create" or "lighting-authoring" or "lighting-shortcuts" or "field-scene-3d" or "field-scene-3d-close" or "localization-workbench" or "localization-catalog" or "localization-review" or "localization-stack" or "localization-new" or "localization-patch" or "localization-convert" or "localization-datasets" or "localization-text";
    private bool IsWorkshopScrollableScreen => IsWorkshopHome || IsScene3DCanvasScreen || IsLocalizationTextEditing || ScreenId is "workshop-field-editor" or "workshop-package" or "field-scene-3d-close" or "localization-workbench" or "localization-catalog" or "localization-review" or "localization-stack" or "localization-new" or "localization-patch" or "localization-convert" or "localization-datasets" or "mods-gf-packages";

    internal static bool SameWorkshopPackagePath(string first, string second)
    {
        return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private string WorkshopText(string id, string fallback) => SystemText("workshop." + id, fallback);

    private (string Title, string Description) WorkshopFamilyText(string family) => family switch
    {
        "lighting" => (WorkshopText("lighting.title", "Lighting"), WorkshopText("lighting.description", "Light sources and field shadows")),
        "scene" => (WorkshopText("scene.title", "3D scenes"), WorkshopText("scene.description", "Geometry, cameras and animation")),
        "gf" when rosterServices is not null => (RosterTitle, R("subtitle", "Guardians, effects and abilities")),
        "gf" => (WorkshopText("gf.title", "GF abilities"), WorkshopText("gf.description", "Abilities and learning order")),
        "localization" => (WorkshopText("localization.title", "Translations"), WorkshopText("localization.description", "Translations, patches and priority")),
        "assets" => (WorkshopText("assets.title", "Models and textures"), WorkshopText("assets.description", "Exchange resources with editors")),
        _ => (WorkshopText("field.title", "Field events"), WorkshopText("field.description", "Actors, dialogue and scripts"))
    };

    private static string WorkshopFamilyForEntry(string entry) => entry switch
    {
        "mods-lighting-create" or "mods-lighting-edit" => "lighting",
        "mods-scene3d-create" or "mods-scene3d-edit" or "workshop-scene-export" => "scene",
        "mods-create-new" or "mods-edit-existing" or "mods-edit-playthrough" or "mods-create-roster" => "gf",
        "workshop-models" or "workshop-textures" => "assets",
        "workshop-field" => "field",
        _ => "localization"
    };

    private void RegisterModWorkshop()
    {
        RegisterWorkshopPackageForm();
        Register(new()
        {
            Id = "mods-create",
            Title = "Workshop",
            TitleText = _ => WorkshopText("title", "Workshop"),
            Help = "Choose what you want to make or edit.",
            HelpText = _ => WorkshopText("help", "Choose what you want to make or edit."),
            Entries = _ => CreateModEntries(),
            BuildContent = (c, panel) => panel.Children.Add(c.BuildCreateModsPage())
        });
        Register(new()
        {
            Id = "workshop-field-editor",
            Title = "Field editor",
            TitleText = _ => WorkshopText("field.editor", "Field editor"),
            Help = "Edit actors, dialogue and field scripts in the launcher tool.",
            Entries = _ => [new("back", SystemText("common.back", "Back"), "", Action: new("menu-back"))],
            BuildContent = (c, panel) => panel.Children.Add(c.BuildWorkshopCommandPage(
                c.WorkshopText("field.editor", "Field editor"),
                c.WorkshopText("field.path", "Launcher → Tools → Field Editor"),
                c.Entries,
                [
                    c.WorkshopText("field.handoff", "Choose a Classic installation, the destination mod package and the field in the launcher. Save the field contribution to that package and return to it in Installed Mods."),
                    c.WorkshopText("field.shortcuts", "Ctrl+O opens a field. Ctrl+S saves the contribution. F5 starts a test and Shift+F5 stops it.")
                ])),
            GalleryEligible = false
        });
    }

    private UiElement BuildCreateModsPage()
    {
        if (Entries.Any(entry => entry.Id == createModsFocusedControlId && entry.Id != "mods-installed-tab"))
        {
            workshopFamily = WorkshopFamilyForEntry(createModsFocusedControlId);
        }
        return new CreateModsElement(this);
    }

    private void SelectWorkshopFamily(string family)
    {
        workshopFamily = family;
        createModsFocusedControlId = "workshop-family-" + family;
        _view = null;
    }

    internal void OpenModWorkshop(string? contributionType = null, string? packageId = null)
    {
        string? family = contributionType?.ToLowerInvariant() switch
        {
            "lighting" or "light" => "lighting",
            "scene" or "scene3d" or "field-scene-3d" or "fieldscene3d" => "scene",
            "gf" or "guardian" or "guardian-abilities" => "gf",
            "localization" or "translation" => "localization",
            "assets" or "texture" or "model" => "assets",
            "field" => "field",
            _ => null
        };
        if (family is not null)
        {
            SelectWorkshopFamily(family);
        }
        if (!IsWorkshopHome)
        {
            OpenModDestination("mods-create");
        }
        if (family is not null && packageId is not null && modService?.InstalledPackages.FirstOrDefault(package => package.Id == packageId) is { } package)
        {
            OpenWorkshopProject(family, package);
        }
    }

    private bool NavigateWorkshopCommand(MenuInput input)
    {
        if (IsScene3DCanvasScreen && input is MenuInput.FocusLeft or MenuInput.FocusRight or MenuInput.Actions)
        {
            UiView current = BuildView();
            string paneId = input == MenuInput.FocusRight ? "scene3d-inspector" : "scene3d-navigation";
            UiScrollPanel? pane = WorkshopScrolls(current.Root).FirstOrDefault(candidate => candidate.Id == paneId);
            if (pane is not null && FocusableDescendants(pane).FirstOrDefault(element => element.Enabled && element.Visible) is { } sceneControl)
            {
                current.Focus(sceneControl);
            }
            return true;
        }
        if (IsWorkshopScrollableScreen && input == MenuInput.ReverseTab)
        {
            UiView current = BuildView();
            UiElement[] controls = FocusableDescendants(current.Root).Where(element => element.Visible && element.Enabled && !element.Bounds.IsEmpty).ToArray();
            if (controls.Length > 0)
            {
                int index = Array.IndexOf(controls, current.FocusedElement);
                current.Focus(controls[(index + controls.Length - 1) % controls.Length]);
            }
            return true;
        }
        if (!IsWorkshopHome || input is not (MenuInput.FocusLeft or MenuInput.FocusRight or MenuInput.Alternate or MenuInput.Actions))
        {
            return false;
        }
        UiView view = BuildView();
        bool left = input == MenuInput.FocusLeft || input == MenuInput.Alternate && view.FocusedElement?.Id?.StartsWith("workshop-family-", StringComparison.Ordinal) != true;
        string? id = left ? "workshop-family-" + workshopFamily : WorkshopEntries().FirstOrDefault(entry => entry.Enabled)?.Id;
        if (FocusableDescendants(view.Root).FirstOrDefault(element => element.Id == id && element.Enabled) is { } target)
        {
            view.Focus(target);
        }
        return true;
    }

    private bool HandleWorkshopWheel(int x, int y, int delta)
    {
        if (!IsWorkshopScrollableScreen)
        {
            return false;
        }
        UiView view = BuildView();
        (float pointX, float pointY) = view.ToDesignPoint(x, y);
        foreach (UiScrollPanel scroll in WorkshopScrolls(view.Root))
        {
            if (scroll.Bounds.Contains(pointX, pointY))
            {
                scroll.ScrollBy(-delta / 120f * 52 * TextScale);
                break;
            }
        }
        return true;
    }

    private static IEnumerable<UiScrollPanel> WorkshopScrolls(UiElement element)
    {
        if (element is UiScrollPanel scroll)
        {
            yield return scroll;
        }
        foreach (UiElement child in element.Children)
        {
            foreach (UiScrollPanel pane in WorkshopScrolls(child))
            {
                yield return pane;
            }
        }
    }

    private IEnumerable<MenuEntry> WorkshopEntries() => Entries.Where(entry => entry.Id != "mods-installed-tab" && WorkshopFamilyForEntry(entry.Id) == workshopFamily);

    private IEnumerable<ModPackage> WorkshopProjects() => modService?.InstalledPackages
        .Where(package => !package.IsBundled && package.Official is null && (workshopFamily switch
        {
            "lighting" => package.HasLighting,
            "scene" => package.HasFieldScene3D,
            "gf" => package.Format == ModFormat.Memoria && (File.Exists(Path.Combine(package.RootDirectory, GuardianForceAbilityMods.PayloadPath)) || IsGuardianRosterProject(package)),
            "localization" => package.HasLocalization || package.HasFf7Localization,
            _ => false
        }))
        .OrderBy(package => package.Name, StringComparer.CurrentCultureIgnoreCase) ?? Enumerable.Empty<ModPackage>();

    private bool IsGuardianRosterProject(ModPackage package)
    {
        return rosterServices is not null && File.Exists(Path.Combine(package.RootDirectory, GuardianRosterDocument.PayloadPath));
    }

    private bool CanEditGuardianProject(ModPackage package)
    {
        return readGuardianEditor is not null && package.Status != ModEffectiveStatus.IncompatibleEdition && (GuardianEditorEditionSupported || IsGuardianRosterProject(package));
    }

    private void OpenWorkshopProject(string family, ModPackage package)
    {
        switch (family)
        {
            case "lighting" when lightingAuthoringAction is not null && package.HasLighting:
                Push("lighting-authoring");
                lightingAuthoringAction("select:" + package.Id);
                break;
            case "scene" when Scene3DAction is not null && package.HasFieldScene3D:
                Push("field-scene-3d");
                Scene3DAction("package:" + package.Id);
                break;
            case "gf" when CanEditGuardianProject(package):
                if (IsGuardianRosterProject(package))
                {
                    OpenRoster(package);
                }
                else
                {
                    Execute(new("gf-editor-target", package.Id));
                }
                break;
            case "localization" when OpenWorkshopLocalization is not null && (package.HasLocalization || package.HasFf7Localization):
                OpenWorkshopLocalization(package.RootDirectory);
                break;
        }
    }

    internal UiElement BuildWorkshopCommandPage(string title, string? subtitle, IReadOnlyList<MenuEntry> entries, IEnumerable<string>? details = null)
    {
        UiStack rows = WorkshopStack();
        rows.Children.Add(WorkshopLabel(title, 24));
        if (!string.IsNullOrEmpty(subtitle))
        {
            rows.Children.Add(WorkshopLabel(subtitle, 16, true));
        }
        if (details is not null)
        {
            foreach (string line in details.Where(line => line.Length > 0))
            {
                rows.Children.Add(WorkshopLabel(line, 16, true));
            }
        }
        for (int index = 0; index < entries.Count; index++)
        {
            int command = index;
            MenuEntry entry = entries[index];
            rows.Children.Add(WorkshopRow(entry.Id, entry.Label, entry.Help, () => Activate(command), entry.Enabled, false, TrackWorkshopPageFocus));
        }
        return WorkshopScroll("workshop-page", rows);
    }

    private void TrackWorkshopPageFocus(string id)
    {
        int index = Entries.ToList().FindIndex(entry => entry.Id == id);
        if (index >= 0)
        {
            _selections[ScreenId] = index;
        }
    }

    private UiStack WorkshopStack() => new() { Padding = new(12), Gap = 6 * TextScale, UseMeasuredSizes = true };

    private UiLabel WorkshopLabel(string text, float size, bool muted = false) => new() { Text = text, FontSize = size * TextScale, Muted = muted, TextFlow = UiTextFlow.Wrap };

    private UiElement WorkshopRow(string id, string title, string description, Action action, bool enabled = true, bool selected = false, Action<string>? focus = null, bool compact = false)
    {
        return new WorkshopCommand(this, title, description, action, selected, compact)
        {
            Id = id,
            Enabled = enabled,
            Focusable = true,
            FocusChanged = focused =>
            {
                if (focused)
                {
                    focus?.Invoke(id);
                }
            }
        };
    }

    private UiScrollPanel WorkshopScroll(string id, UiStack content, string? remember = null)
    {
        UiScrollPanel scroll = new() { Id = id, Focusable = false, MeasureContent = true };
        scroll.Children.Add(content);
        if (remember is not null)
        {
            scroll.OffsetChanged = offset => workshopScrollOffsets[remember] = offset;
        }
        return scroll;
    }

    private sealed class CreateModsElement : UiElement
    {
        private readonly MenuController menus;
        private readonly ModWorkspaceTabs tabs;
        private readonly UiScrollPanel rail;
        private readonly UiScrollPanel commands;
        private readonly string commandOffsetKey;
        private bool restoreOffsets = true;

        public CreateModsElement(MenuController menus)
        {
            this.menus = menus;
            tabs = new(menus, "mods-create");
            Children.Add(tabs);

            UiStack families = menus.WorkshopStack();
            families.Padding = new(6);
            foreach (string family in WorkshopFamilies)
            {
                (string title, string description) = menus.WorkshopFamilyText(family);
                families.Children.Add(menus.WorkshopRow("workshop-family-" + family, title, description, () => menus.SelectWorkshopFamily(family), selected: family == menus.workshopFamily, focus: TrackFocus, compact: true));
            }
            rail = menus.WorkshopScroll("workshop-families", families, "families");
            Children.Add(rail);

            UiStack content = menus.WorkshopStack();
            content.Children.Add(menus.WorkshopLabel(menus.WorkshopFamilyText(menus.workshopFamily).Title, 24));
            foreach (MenuEntry entry in menus.WorkshopEntries())
            {
                content.Children.Add(menus.WorkshopRow(entry.Id, entry.Label, entry.DisabledReason ?? entry.Help, () => menus.Activate(menus.Entries.ToList().FindIndex(item => item.Id == entry.Id)), entry.Enabled, focus: TrackFocus));
            }
            if (menus.workshopFamily is "lighting" or "scene" or "gf" or "localization")
            {
                content.Children.Add(menus.WorkshopLabel(menus.WorkshopText("projects", "My projects"), 20));
                ModPackage[] projects = menus.WorkshopProjects().ToArray();
                if (projects.Length == 0)
                {
                    content.Children.Add(menus.WorkshopLabel(menus.WorkshopText("projects.empty", "Your local packages will appear here."), 16, true));
                }
                foreach (ModPackage package in projects)
                {
                    bool enabled = menus.workshopFamily switch
                    {
                        "gf" => menus.CanEditGuardianProject(package),
                        "lighting" => menus.lightingAuthoringAction is not null,
                        "scene" => menus.Scene3DAction is not null,
                        "localization" => menus.OpenWorkshopLocalization is not null,
                        _ => false
                    };
                    string id = "workshop-project-" + package.Id;
                    content.Children.Add(menus.WorkshopRow(id, package.Name, package.RootDirectory, () => menus.OpenWorkshopProject(menus.workshopFamily, package), enabled, focus: TrackFocus));
                }
            }
            commandOffsetKey = "commands:" + menus.workshopFamily;
            commands = menus.WorkshopScroll("workshop-commands", content, commandOffsetKey);
            Children.Add(commands);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float top = bounds.Y;
            float tabsHeight = tabs.Measure(new(bounds.Width, float.PositiveInfinity)).Height;
            tabs.Arrange(new(bounds.X, top, bounds.Width, tabsHeight));
            top += tabsHeight;
            float railWidth = bounds.Width * (bounds.Width < 980 ? 0.32f : 0.27f);
            float height = Math.Max(0, bounds.Bottom - top);
            rail.Arrange(new(bounds.X, top, railWidth, height));
            commands.Arrange(new(bounds.X + railWidth, top, Math.Max(0, bounds.Width - railWidth), height));
            if (restoreOffsets)
            {
                restoreOffsets = false;
                rail.Offset = menus.workshopScrollOffsets.GetValueOrDefault("families");
                commands.Offset = menus.workshopScrollOffsets.GetValueOrDefault(commandOffsetKey);
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
            canvas.Fill(rail.Bounds, theme.BorderDark);
        }

        private void TrackFocus(string id)
        {
            menus.createModsFocusedControlId = id;
            menus.TrackWorkshopPageFocus(id);
        }
    }

    private sealed class WorkshopCommand : UiElement
    {
        private readonly MenuController menus;
        private readonly Action action;
        private readonly bool selected;
        private readonly float horizontalInset;
        private readonly UiLabel titleLabel;
        private readonly UiLabel descriptionLabel;

        public WorkshopCommand(MenuController menus, string title, string description, Action action, bool selected, bool compact)
        {
            this.menus = menus;
            this.action = action;
            this.selected = selected;
            horizontalInset = (compact ? 8 : 12) * menus.TextScale;
            titleLabel = menus.WorkshopLabel(title, compact ? 16 : 18);
            descriptionLabel = menus.WorkshopLabel(description, compact ? 13 : 15, true);
            descriptionLabel.Visible = description.Length > 0;
            Children.Add(titleLabel);
            Children.Add(descriptionLabel);
        }

        public override UiSize Measure(UiSize available)
        {
            UiSize textSpace = new(Math.Max(0, available.Width - horizontalInset * 2), float.PositiveInfinity);
            float height = titleLabel.Measure(textSpace).Height + (descriptionLabel.Visible ? descriptionLabel.Measure(textSpace).Height : 0);
            return new(available.Width, height + 12 * menus.TextScale);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float width = Math.Max(0, bounds.Width - horizontalInset * 2);
            float titleHeight = titleLabel.Measure(new(width, float.PositiveInfinity)).Height;
            float top = bounds.Y + 6 * menus.TextScale;
            titleLabel.Arrange(new(bounds.X + horizontalInset, top, width, titleHeight));
            descriptionLabel.Arrange(new(bounds.X + horizontalInset, top + titleHeight, width, Math.Max(0, bounds.Bottom - top - titleHeight)));
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            if (IsFocused || selected)
            {
                theme.Selection(canvas, Bounds);
            }
            canvas.Line(Bounds.X, Bounds.Bottom - 1, Bounds.Right, Bounds.Bottom - 1, theme.BorderLight, 1);
            titleLabel.Enabled = Enabled;
        }

        public override bool Key(UiKey key)
        {
            if (!Enabled || key != UiKey.Confirm)
            {
                return false;
            }
            action();
            return true;
        }

        public override void Pointer(float x, float y)
        {
            if (Enabled && Bounds.Contains(x, y))
            {
                action();
            }
        }

        public override UiElement? HitTest(float x, float y) => Visible && Enabled && Bounds.Contains(x, y) ? this : null;
    }
}
