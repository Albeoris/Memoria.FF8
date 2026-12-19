using System.Globalization;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const string ModDiagnosticsScreen = "mods-diagnostics";
    private const string ModDiagnosticDetailsScreen = "mods-package-diagnostics";
    private const string ModDiagnosticsList = "commands";
    private const string ModDiagnosticsTab = "diagnostics-tab";
    private const string ModDiagnosticMessage = "mods-diagnostic-message";
    private const string ModDiagnosticBack = "mods-diagnostic-back";
    private const string ModDiagnosticUpdate = "mods-diagnostic-update";

    private sealed record DiagnosticGroup(string? PackageId, string? Name, ModDiagnostic[] Diagnostics);

    private IReadOnlyList<ModDiagnostic> observedModDiagnostics = [];
    private IReadOnlyList<ModPackage> observedDiagnosticPackages = [];
    private IReadOnlyList<RemoteModEntry> observedDiagnosticLanguages = [];
    private ModCatalogGame? observedDiagnosticGame;
    private DiagnosticGroup[] diagnosticGroups = [];
    private string? diagnosticModId;
    private string? diagnosticModName;
    private string modDiagnosticsFocus = ModDiagnosticsList;
    private float diagnosticMessageOffset;

    private bool IsModDiagnosticsScreen => ScreenId is ModDiagnosticsScreen or ModDiagnosticDetailsScreen;

    private string DiagnosticsText(string key, string fallback) => SystemText("mods.diagnostics." + key, fallback);

    private void RegisterModDiagnostics()
    {
        Register(new MenuScreenDefinition
        {
            Id = ModDiagnosticsScreen,
            Title = "Mods · Diagnostics",
            Help = "",
            Entries = _ => ModDiagnosticGroups(),
            BuildContent = (controller, panel) => panel.Children.Add(new ModDiagnosticsElement(controller))
        });
        Register(new MenuScreenDefinition
        {
            Id = ModDiagnosticDetailsScreen,
            Title = "Mods · Package diagnostics",
            Help = "",
            Entries = _ => ModDiagnosticEntries(),
            Details = _ => ModDiagnosticDetails(),
            BuildContent = (controller, panel) => panel.Children.Add(new ModDiagnosticsElement(controller))
        });
    }

    private void RefreshModDiagnostics()
    {
        IReadOnlyList<ModDiagnostic> diagnostics = modService?.PresentationDiagnostics ?? [];
        IReadOnlyList<ModPackage> packages = modService?.InstalledPackages ?? [];
        IReadOnlyList<RemoteModEntry> languages = modLibrarySnapshot?.LanguageEntries ?? [];
        if (observedDiagnosticGame == modScope.Game && ReferenceEquals(packages, observedDiagnosticPackages) && ReferenceEquals(languages, observedDiagnosticLanguages)
            && (ReferenceEquals(diagnostics, observedModDiagnostics) || diagnostics.SequenceEqual(observedModDiagnostics)))
        {
            observedModDiagnostics = diagnostics;
            return;
        }

        int groupIndex = _selections.GetValueOrDefault(ModDiagnosticsScreen);
        int detailIndex = _selections.GetValueOrDefault(ModDiagnosticDetailsScreen);
        bool wasEmpty = diagnosticGroups.Length == 0;
        DiagnosticGroup? selectedGroup = diagnosticGroups.ElementAtOrDefault(groupIndex);
        ModDiagnostic? selectedDiagnostic = OpenDiagnosticGroup()?.Diagnostics.ElementAtOrDefault(detailIndex);
        observedModDiagnostics = diagnostics;
        observedDiagnosticPackages = packages;
        observedDiagnosticLanguages = languages;
        observedDiagnosticGame = modScope.Game;

        var installed = packages.ToLookup(package => package.Id, StringComparer.OrdinalIgnoreCase);
        diagnosticGroups = diagnostics.Distinct()
            .GroupBy(diagnostic => diagnostic.PackageId, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Key is null || !installed[group.Key].Any(package => !modScope.Includes(package) || LanguagePackages.IsLanguage(package, languages)))
            .Select(group => new DiagnosticGroup(group.Key, group.Key is { } id ? installed[id].FirstOrDefault()?.Name ?? id : null, group.ToArray()))
            .OrderBy(group => group.PackageId is not null)
            .ThenBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(group => group.PackageId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (ScreenId == ModDiagnosticsScreen && wasEmpty && diagnosticGroups.Length > 0 && modDiagnosticsFocus == ModDiagnosticsTab)
        {
            modDiagnosticsFocus = ModDiagnosticsList;
        }
        int matchingGroup = selectedGroup is null ? -1 : Array.FindIndex(diagnosticGroups, group => string.Equals(group.PackageId, selectedGroup.PackageId, StringComparison.OrdinalIgnoreCase));
        _selections[ModDiagnosticsScreen] = matchingGroup >= 0 ? matchingGroup : Math.Clamp(groupIndex, 0, Math.Max(0, diagnosticGroups.Length - 1));
        DiagnosticGroup? currentGroup = OpenDiagnosticGroup();
        if (currentGroup is not null)
        {
            diagnosticModName = currentGroup.Name;
        }
        ModDiagnostic[] current = currentGroup?.Diagnostics ?? [];
        int matchingDiagnostic = selectedDiagnostic is null ? -1 : Array.IndexOf(current, selectedDiagnostic);
        if (matchingDiagnostic < 0 && selectedDiagnostic is not null)
        {
            matchingDiagnostic = Array.FindIndex(current, diagnostic => diagnostic.Code == selectedDiagnostic.Code && diagnostic.RelativePath == selectedDiagnostic.RelativePath);
        }
        int nextDetail = matchingDiagnostic >= 0 ? matchingDiagnostic : Math.Clamp(detailIndex, 0, Math.Max(0, current.Length - 1));
        _selections[ModDiagnosticDetailsScreen] = nextDetail;
        if (selectedDiagnostic != current.ElementAtOrDefault(nextDetail))
        {
            diagnosticMessageOffset = 0;
        }
        _view = null;
    }

    private DiagnosticGroup? OpenDiagnosticGroup() => diagnosticGroups.FirstOrDefault(group => string.Equals(group.PackageId, diagnosticModId, StringComparison.OrdinalIgnoreCase));

    private IReadOnlyList<MenuEntry> ModDiagnosticGroups()
    {
        RefreshModDiagnostics();
        return diagnosticGroups.Length == 0
            ? [NoDiagnosticsEntry()]
            : diagnosticGroups.Select(group => new MenuEntry("diagnostic-mod-" + group.PackageId, group.Name ?? DiagnosticsText("general", "Mod manager"), "", Action: new("mod-diagnostics-open", group.PackageId ?? ""), Destination: ModDiagnosticDetailsScreen)).ToArray();
    }

    private IReadOnlyList<MenuEntry> ModDiagnosticEntries()
    {
        RefreshModDiagnostics();
        return OpenDiagnosticGroup() is { Diagnostics.Length: > 0 } group
            ? group.Diagnostics.Select((diagnostic, index) => new MenuEntry("diagnostic-" + index, ModDiagnosticType(diagnostic), diagnostic.Message)).ToArray()
            : [NoDiagnosticsEntry()];
    }

    private MenuEntry NoDiagnosticsEntry() => new("none", DiagnosticsText("none", "No current diagnostics"), "", Enabled: false);

    private IReadOnlyList<string> ModDiagnosticDetails()
    {
        RefreshModDiagnostics();
        string name = diagnosticModName ?? DiagnosticsText("general", "Mod manager");
        ModDiagnostic? diagnostic = OpenDiagnosticGroup()?.Diagnostics.ElementAtOrDefault(SelectedIndex);
        if (diagnostic is null)
        {
            return [name];
        }
        return diagnostic.RelativePath is { Length: > 0 } path
            ? [name, diagnostic.Message, path]
            : [name, diagnostic.Message];
    }

    private void OpenModDiagnosticDetails(string subjectId)
    {
        diagnosticModId = subjectId.Length == 0 ? null : subjectId;
        diagnosticModName = OpenDiagnosticGroup()?.Name;
        modDiagnosticsFocus = ModDiagnosticsList;
        diagnosticMessageOffset = 0;
    }

    private RemoteModEntry? DiagnosticUpdateEntry()
    {
        if (OpenDiagnosticGroup() is not { PackageId: { } id } || modLibrary is null)
        {
            return null;
        }
        ModPackage? package = observedDiagnosticPackages.FirstOrDefault(package => package.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        return package is not null && OwnedCatalogEntry(package) is { } entry && EntryJob(entry) is null && ReplacementFor(entry) == ModPackageReplacement.Update
            ? entry : null;
    }

    private string ModDiagnosticType(ModDiagnostic diagnostic)
    {
        return diagnostic.Code switch
        {
            "native-availability" or "native-compatibility-role" or "texture-import-incompatible" or "Junction.Compatibility" or "Demaster.ShaderNotSupported" => DiagnosticsText("compatibility", "Compatibility"),
            "native-descriptor" or "native-receipt" => DiagnosticsText("metadata", "Package metadata"),
            "configuration-read-failed" or "configuration-write-failed" or "configuration-rollback-failed" or "invalid-package-configuration" or "invalid-package-priority" => DiagnosticsText("settings", "Mod settings"),
            "duplicate-package" => DiagnosticsText("duplicate", "Duplicate mod"),
            "normalized-path-conflict" or "Tonberry.DuplicateKey" or "Tonberry.AmbiguousImage" or "Junction.FieldGroupConflict" or "Junction.ResourceGroupConflict" => DiagnosticsText("file-conflict", "Conflicting files"),
            "native-resource-lease" or "package-link-rejected" or "package-read-failed" or "watcher-error" => DiagnosticsText("file-access", "File access"),
            "invalid-texture-layouts" or "Memoria.InvalidTexture" => DiagnosticsText("texture", "Invalid texture"),
            "resource-rejected" or "replacement-failed" or "junction-replacement-failed" or "Memoria.MovieReplacementFailed" => DiagnosticsText("resource", "Resource could not load"),
            "resource-reload-required" or "resource-rebind-boundary" or "library-publication-boundary" or "Memoria.GuardianForceBoundary" or "Demaster.ExternalFileRebindRequired" or "Demaster.GuestDataRebindRequired" => DiagnosticsText("waiting", "Changes pending"),
            "Memoria.GuardianForceReview" => DiagnosticsText("review", "Gameplay changes need review"),
            "reload-failed" or "resource-rebind-failed" or "library-activation" => DiagnosticsText("apply-failed", "Changes could not apply"),
            "texture-import-stale" or "texture-import-failed" => DiagnosticsText("texture-import", "Texture import"),
            "Memoria.FieldSceneViewConflict" or "Memoria.GuardianForceConflict" => DiagnosticsText("mod-conflict", "Conflicting changes"),
            "Tonberry.MissingImage" or "Memoria.MissingGuardianForcePayload" => DiagnosticsText("missing", "Missing mod files"),
            string code when code.StartsWith("Memoria.Conflicting", StringComparison.Ordinal) => DiagnosticsText("mod-conflict", "Conflicting changes"),
            string code when code.StartsWith("Memoria.Invalid", StringComparison.Ordinal) || code.StartsWith("Junction.Invalid", StringComparison.Ordinal) || code.StartsWith("Demaster.Invalid", StringComparison.Ordinal) => DiagnosticsText("invalid-data", "Invalid mod data"),
            string code when code.StartsWith("Memoria.Unsupported", StringComparison.Ordinal) || code.StartsWith("Junction.Unsupported", StringComparison.Ordinal) => DiagnosticsText("compatibility", "Compatibility"),
            _ => DiagnosticsText("other", "Mod notice")
        };
    }

    private void ScrollModDiagnostics(int x, int y, int delta)
    {
        UiView view = BuildView();
        (float localX, float localY) = view.ToDesignPoint(x, y);
        UiElement[] controls = FocusableDescendants(view.Root).Where(control => control.Visible && control.Bounds.Contains(localX, localY)).ToArray();
        if (controls.OfType<UiScrollPanel>().FirstOrDefault(panel => panel.Id == ModDiagnosticMessage) is { } message)
        {
            message.ScrollBy(-delta / 120f * 48 * TextScale);
        }
        else if (controls.OfType<UiList>().FirstOrDefault(list => list.Id == ModDiagnosticsList) is { } list)
        {
            list.ScrollOffset -= Math.Sign(delta) * 3;
        }
    }

    private sealed class ModDiagnosticsElement : UiElement
    {
        private readonly MenuController menus;
        private readonly ModWorkspaceTabs tabs;
        private readonly UiList list;
        private readonly UiButton? back;
        private readonly UiButton? update;
        private readonly UiLabel? package;
        private readonly UiScrollPanel? message;

        public ModDiagnosticsElement(MenuController menus)
        {
            this.menus = menus;
            Id = menus.ScreenId;
            tabs = new ModWorkspaceTabs(menus, ModDiagnosticsScreen);
            Children.Add(tabs);

            bool details = menus.ScreenId == ModDiagnosticDetailsScreen;
            MenuEntry[] entries = menus.Entries.ToArray();
            list = new()
            {
                Id = ModDiagnosticsList,
                Items = entries.Select(entry => entry.Label).ToArray(),
                EnabledItems = entries.Select(entry => entry.Enabled).ToArray(),
                FontSize = 17 * menus.TextScale,
                RowHeight = 38 * menus.TextScale,
                TextFlow = UiTextFlow.Wrap,
                KeepSelectionVisibleOnDraw = false,
                Focusable = entries.Any(entry => entry.Enabled),
                ShowSelection = entries.Any(entry => entry.Enabled),
                SelectedIndex = menus.SelectedIndex
            };
            list.FocusChanged = focused =>
            {
                if (focused)
                {
                    menus.modDiagnosticsFocus = ModDiagnosticsList;
                }
            };
            list.SelectionChanged = index =>
            {
                menus.diagnosticMessageOffset = 0;
                menus.Select(index, entries.Length);
            };
            Children.Add(list);

            if (!details)
            {
                list.SecondaryItems = menus.diagnosticGroups.Select(group => group.Diagnostics.Length.ToString(CultureInfo.CurrentCulture)).ToArray();
                list.SecondaryWidth = 0.18f;
                list.SecondaryAlignment = UiAlignment.End;
                list.Confirmed = menus.Activate;
                return;
            }

            back = new()
            {
                Id = ModDiagnosticBack,
                Text = menus.DiagnosticsText("back", "Back"),
                FontSize = 17 * menus.TextScale,
                TextInset = 12,
                Click = menus.Back
            };
            back.FocusChanged = focused =>
            {
                if (focused)
                {
                    menus.modDiagnosticsFocus = ModDiagnosticBack;
                }
            };
            IReadOnlyList<string> content = menus.ModDiagnosticDetails();
            package = menus.Label(content[0], 24, UiTextFlow.Wrap);
            if (menus.DiagnosticUpdateEntry() is not null)
            {
                update = new()
                {
                    Id = ModDiagnosticUpdate,
                    Text = menus.ReplacementLabel(ModPackageReplacement.Update),
                    FontSize = 17 * menus.TextScale,
                    TextInset = 12,
                    Enabled = !menus.IsFixtureContext,
                    Click = () =>
                    {
                        if (!menus.RejectCatalogMutation() && menus.DiagnosticUpdateEntry() is { } entry)
                        {
                            menus.modLibrary!.QueueReplacementAndInstall(entry, ModPackageReplacement.Update);
                        }
                    }
                };
                update.FocusChanged = focused =>
                {
                    if (focused)
                    {
                        menus.modDiagnosticsFocus = ModDiagnosticUpdate;
                    }
                };
            }
            message = new()
            {
                Id = ModDiagnosticMessage,
                MeasureContent = true,
                Visible = content.Count > 1,
                OffsetChanged = offset => menus.diagnosticMessageOffset = offset
            };
            message.FocusChanged = focused =>
            {
                if (focused)
                {
                    menus.modDiagnosticsFocus = ModDiagnosticMessage;
                }
            };
            UiStack lines = new() { UseMeasuredSizes = true, Gap = 8 * menus.TextScale };
            foreach (string line in content.Skip(1))
            {
                lines.Children.Add(menus.Label(line, 17, UiTextFlow.Wrap));
            }
            message.Children.Add(lines);
            Children.Add(back);
            Children.Add(package);
            if (update is not null)
            {
                Children.Add(update);
            }
            Children.Add(message);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            const float gap = 8;
            float tabHeight = tabs.Measure(new UiSize(bounds.Width, bounds.Height)).Height;
            tabs.Arrange(new(bounds.X, bounds.Y, bounds.Width, tabHeight));
            float top = tabs.Bounds.Bottom + gap;
            if (back is null || package is null || message is null)
            {
                list.Arrange(new(bounds.X, top, bounds.Width, Math.Max(0, bounds.Bottom - top)));
                return;
            }

            float backWidth = Math.Min(bounds.Width * 0.32f, 130 * menus.TextScale);
            float updateWidth = update is null ? 0 : Math.Min(bounds.Width * 0.32f, 160 * menus.TextScale);
            float titleWidth = Math.Max(0, bounds.Width - backWidth - gap - (update is null ? 0 : updateWidth + gap));
            float headerHeight = Math.Max(40 * menus.TextScale, package.Measure(new UiSize(titleWidth, bounds.Height)).Height);
            back.Arrange(new(bounds.X, top, backWidth, headerHeight));
            package.Arrange(new(back.Bounds.Right + gap, top, titleWidth, headerHeight));
            update?.Arrange(new(bounds.Right - updateWidth, top, updateWidth, headerHeight));
            top = package.Bounds.Bottom + gap;
            float availableHeight = Math.Max(0, bounds.Bottom - top);
            if (message.Visible && bounds.Width < 680 * menus.TextScale)
            {
                float listHeight = Math.Min(availableHeight * 0.45f, list.Measure(new UiSize(bounds.Width, availableHeight)).Height);
                list.Arrange(new(bounds.X, top, bounds.Width, listHeight));
                float messageTop = list.Bounds.Bottom + gap;
                message.Arrange(new(bounds.X, messageTop, bounds.Width, Math.Max(0, bounds.Bottom - messageTop)));
            }
            else
            {
                float listWidth = message.Visible ? bounds.Width * 0.35f : bounds.Width;
                list.Arrange(new(bounds.X, top, listWidth, availableHeight));
                float messageLeft = list.Bounds.Right + gap;
                message.Arrange(new(messageLeft, top, Math.Max(0, bounds.Right - messageLeft), availableHeight));
            }
            message.Offset = menus.diagnosticMessageOffset;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            if (!list.Bounds.IsEmpty)
            {
                theme.Panel(canvas, list.Bounds);
            }
            if (message is { Visible: true })
            {
                theme.RowSeparator(canvas, new UiRect(message.Bounds.X, message.Bounds.Y, message.Bounds.Width, 1));
            }
        }
    }
}
