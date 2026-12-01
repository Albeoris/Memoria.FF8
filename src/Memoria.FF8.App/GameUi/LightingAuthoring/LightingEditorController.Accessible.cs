using System.Numerics;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.GameUi;

public sealed partial class LightingEditorController
{
    private static readonly UiRect AccessibleControlsBounds = new(604, 25, 122, 34);
    private UiView? accessibleView;
    private UiScrollPanel? accessibleScroll;
    private UiStack? accessibleRows;
    private string? accessibleFocusId;
    private float accessibleOffset;
    private int accessiblePage;
    private float accessibleScale;
    internal bool AccessibleControlsOpen { get; private set; }
    internal string DraftStatus => IsDirty ? T("lighting.editor.draft-state.unsaved", "Unsaved") : T("lighting.editor.draft-state.saved", "Saved");

    internal void OpenAccessibleControls()
    {
        if (!OverlayVisible || !CommitPendingEdit())
        {
            return;
        }
        AccessibleControlsOpen = true;
        accessiblePage = 0;
        accessibleOffset = 0;
        accessibleFocusId = null;
        accessibleView = null;
    }

    private void CloseAccessibleControls()
    {
        if (!CommitPendingEdit())
        {
            return;
        }
        AccessibleControlsOpen = false;
        accessibleView = null;
    }

    private void RefreshAccessibleControls()
    {
        accessibleFocusId = accessibleView?.FocusedElement?.Id;
        accessibleOffset = accessibleScroll?.Offset ?? 0;
        accessibleView = null;
    }

    internal UiView BuildAccessibleControlsView()
    {
        if (accessibleView is { } current && accessibleScale == TextScale)
        {
            return current;
        }
        accessibleScale = TextScale;
        UiAnchorPanel root = new();
        UiPanel panel = new() { Padding = 12, CaptionHeight = 0, Anchors = new UiAnchors(0.10f, 0.035f, 0.90f, 0.965f) };
        root.Children.Add(panel);
        UiGrid body = new() { Gap = 7 };
        body.RowDefinitions.Add(UiGridLength.Auto);
        body.RowDefinitions.Add(UiGridLength.Star());
        body.RowDefinitions.Add(UiGridLength.Auto);
        body.ColumnDefinitions.Add(UiGridLength.Star());
        panel.Children.Add(body);

        UiStack header = new() { Gap = 3, UseMeasuredSizes = true };
        header.Children.Add(AccessibleLabel(F("lighting.editor.accessible.title", "Field lighting controls · {0}", DisplayFieldName ?? Draft.FieldName), 22));
        header.Children.Add(AccessibleLabel(F("lighting.editor.accessible.package", "Package: {0}", ModName) + " · " + DraftStatus, 16));
        string[] labels =
        [
            T("lighting.editor.scene-sources", "Scene sources"),
            T("lighting.editor.light-properties", "Light properties"),
            T("lighting.editor.accessible.receivers", "Shadow receivers"),
            T("lighting.editor.accessible.viewport", "Viewport")
        ];
        bool modal = ShortcutsVisible || DiscardConfirmation || ColorPickerVisible;
        if (!modal)
        {
            header.Children.Add(new UiChoiceRow
            {
                Id = "lighting-controls-category",
                Text = T("debug.ff7.sections", "Sections"),
                Items = labels,
                SelectedIndex = accessiblePage,
                SelectionChanged = SetAccessiblePage,
                FontSize = 17 * TextScale,
                ContentMeasured = true
            });
        }
        body.Children.Add(header);

        UiStack rows = new() { Gap = 4, UseMeasuredSizes = true };
        accessibleRows = rows;
        if (DiscardConfirmation)
        {
            rows.Children.Add(AccessibleLabel(T("lighting.editor.discard-unsaved-lighting-changes", "Discard unsaved lighting changes?"), 20));
            AddAction("lighting-discard-changes", T("lighting.editor.discard-changes", "Discard changes"), DiscardAndClose);
            AddAction("lighting-keep-editing", T("lighting.editor.continue-editing", "Continue editing"), ContinueEditing);
        }
        else if (ShortcutsVisible)
        {
            if (CapturingShortcut is { } capture)
            {
                rows.Children.Add(AccessibleLabel(F("lighting.editor.press-a-chord-for-3", "Press a chord for {0}", ShortcutLabel(capture)), 20));
                AddAction("lighting-cancel-capture", T("lighting.editor.cancel-capture", "Cancel capture"), () => CapturingShortcut = null);
            }
            else
            {
                foreach (LightingEditorCommand command in Enum.GetValues<LightingEditorCommand>())
                {
                    AddAction($"lighting-shortcut-{command}", ShortcutLabel(command), () => CapturingShortcut = command, value: DescribeShortcut(command));
                    if (command is not (LightingEditorCommand.OpenEditor or LightingEditorCommand.ToggleVisibility))
                    {
                        AddAction($"lighting-clear-shortcut-{command}", F("lighting.editor.accessible.clear-shortcut", "Clear {0}", ShortcutLabel(command)), () => TryConfigureShortcuts(Shortcuts.Rebind(command, null)));
                    }
                }
                AddAction("lighting-shortcut-defaults", T("lighting.editor.restore-defaults", "Restore defaults"), () => TryConfigureShortcuts(new()));
                AddAction("lighting-shortcuts-back", T("common.back", "Back"), () => ShortcutsVisible = false);
            }
        }
        else if (ColorPickerVisible)
        {
            for (int index = 0; index < ColorPalette.Length; index++)
            {
                int swatch = index;
                UiColor color = ColorPalette[swatch];
                AddAction($"lighting-color-{swatch}", F("lighting.editor.accessible.color", "RGB {0} / {1} / {2}", color.R, color.G, color.B), () => Press(LightingEditorLayout.ColorChoice(swatch)));
            }
            AddAction("lighting-color-back", T("common.back", "Back"), () => ColorPickerVisible = false);
        }
        else
        {
            switch (accessiblePage)
            {
                case 0:
                    AddAction("lighting-add-light", T("lighting.editor.add-light", "Add light"), AddLight);
                    AddAction("lighting-add-fill", T("lighting.editor.add-fill", "Add fill"), AddFillLight);
                    AddAction("lighting-add-sunlight", T("lighting.editor.add-sunlight", "Add sunlight"), AddSunlight);
                    AddAction("lighting-delete-light", T("lighting.editor.delete", "Delete"), DeleteSelected, Selected is not null);
                    foreach (FieldLight light in Draft.Lights)
                    {
                        AddAction("lighting-light-" + light.Id, light.Name, () =>
                        {
                            Select(light.Id);
                            SetAccessiblePage(1);
                        }, value: light.Id == SelectedId ? "›" : "");
                    }
                    break;
                case 1:
                    AddAction("lighting-light-enabled", T("lighting.editor.source-enabled", "Light enabled"), ToggleEnabled, Selected is not null, Selected is { } source ? State(source.Enabled) : "");
                    AddAction("lighting-primary-shadow", T("lighting.editor.primary-shadow", "Primary shadow"), TogglePrimary, Selected is not null, Selected is not null ? State(Draft.PrimaryLightId == SelectedId) : "");
                    AddAction("lighting-color-picker", T("lighting.editor.light-color", "Light color"), () => ColorPickerVisible = true, Selected is not null, Selected is { } colorSource ? F("lighting.editor.accessible.color", "RGB {0} / {1} / {2}", (int)Math.Round(colorSource.Color.X * 255), (int)Math.Round(colorSource.Color.Y * 255), (int)Math.Round(colorSource.Color.Z * 255)) : "");
                    AddProperties(LightingProperty.Name, LightingProperty.ShadowSoftness);
                    break;
                case 2:
                    AddAction("lighting-receiver-overlay", T("lighting.editor.receivers-overlay", "Receivers overlay"), () => Press(ReceiverOverlayButton), value: receiverOverlay ? "✓" : "");
                    AddAction("lighting-add-floor", T("lighting.editor.add-floor", "Add floor"), () => PlaceOnScene("floor"));
                    AddAction("lighting-add-wall", T("lighting.editor.add-wall", "Add wall"), () => PlaceOnScene("wall"));
                    AddAction("lighting-receiver-previous", T("lighting.editor.accessible.previous-receiver", "Previous receiver"), () => CycleReceiver(-1), Draft.ShadowReceivers.Count > 0);
                    AddAction("lighting-receiver-next", T("lighting.editor.accessible.next-receiver", "Next receiver"), () => CycleReceiver(1), Draft.ShadowReceivers.Count > 0);
                    AddAction("lighting-receiver-enable", SelectedReceiver?.Enabled == true ? T("lighting.editor.enabled", "Enabled") : T("lighting.editor.disabled", "Disabled"), () => Press(ReceiverEnabledButton), SelectedReceiver is not null);
                    AddAction("lighting-receiver-remove", T("lighting.editor.remove-patch", "Remove patch"), () => Press(DeleteReceiverButton), SelectedReceiver is not null);
                    AddProperties(LightingProperty.ReceiverX, LightingProperty.ReceiverHeading);
                    break;
                case 3:
                    AddAction("lighting-move-gizmo", T("lighting.editor.move", "Move"), () => SetToolForScene(LightingTransformTool.Translate), SupportsTransform(LightingTransformTool.Translate));
                    AddAction("lighting-aim-gizmo", T("lighting.editor.aim", "Aim"), () => SetToolForScene(LightingTransformTool.Rotate), Selected is not null);
                    AddAction("lighting-orbit-gizmo", T("lighting.editor.rotate-light-around-pivot", "Rotate light around pivot"), () => SetToolForScene(LightingTransformTool.Orbit), SupportsTransform(LightingTransformTool.Orbit));
                    AddAction("lighting-pick-pivot", T("lighting.editor.pick-scene-pivot", "Pick scene pivot"), () =>
                    {
                        Press(LightingEditorLayout.Pivot);
                        CloseAccessibleControls();
                    });
                    AddAction("lighting-reset-view", T("lighting.editor.reset-view", "Reset view"), Viewport.Reset);
                    AddAction("lighting-inspection-gray", T("lighting.editor.gray-material", "Gray material"), () => Press(InspectionGray), value: PreviewGrayMaterial ? "✓" : "");
                    AddAction("lighting-inspection-wrap", T("lighting.editor.wrap-preview", "Wrap preview"), () => Press(InspectionWrap), value: PreviewWrapLighting ? "✓" : "");
                    AddAction("lighting-inspection-orbit", InspectionView ? T("lighting.editor.game-camera", "Game camera") : T("lighting.editor.3d-inspection", "3D inspection"), () => Press(InspectionOrbit));
                    AddAction("lighting-inspection-backdrop", T("lighting.editor.backdrop-preview", "Backdrop preview"), () => Press(InspectionBackdrop), value: PreviewInspectionBackdrop ? "✓" : "");
                    break;
            }
            AddAction("lighting-undo", T("lighting.editor.undo", "Undo"), Undo, History.CanUndo);
            AddAction("lighting-redo", T("lighting.editor.redo", "Redo"), Redo, History.CanRedo);
            AddAction("lighting-shortcuts", T("lighting.editor.shortcuts", "Shortcuts"), () => ShortcutsVisible = true);
            AddAction("lighting-save", T("lighting.editor.save-field", "Save field"), () => Save());
            AddAction("lighting-exit", T("lighting.editor.cancel-close", "Cancel / Close"), () => RequestClose());
        }

        accessibleScroll = new UiScrollPanel { Id = "lighting-controls-scroll", Focusable = false, MeasureContent = true, GridRow = 1 };
        accessibleScroll.Children.Add(rows);
        body.Children.Add(accessibleScroll);
        UiGrid footer = new() { GridRow = 2, Gap = 8 };
        footer.RowDefinitions.Add(UiGridLength.Auto);
        footer.ColumnDefinitions.Add(UiGridLength.Star(5));
        footer.ColumnDefinitions.Add(UiGridLength.Star());
        string hint = propertyEdit is null ? Message : T("lighting.editor.accessible.editing", "Type a value. Enter applies it. Escape cancels the edit.");
        footer.Children.Add(AccessibleLabel(hint, 16));
        footer.Children.Add(new UiActionSettingRow
        {
            Id = "lighting-controls-back",
            Text = T("common.back", "Back"),
            ContentMeasured = true,
            FontSize = 17 * TextScale,
            GridColumn = 1,
            Click = BackAccessibleControls
        });
        body.Children.Add(footer);

        accessibleView = new UiView(root) { DesignWidth = DesignWidth, DesignHeight = DesignHeight, ViewportMode = UiViewportMode.Expand, Cancel = BackAccessibleControls };
        accessibleView.Resize(view.ViewportWidth, view.ViewportHeight);
        _ = accessibleView.FocusedElement;
        accessibleScroll.Offset = accessibleOffset;
        UiElement? focus = rows.Children.FirstOrDefault(child => child.Id == accessibleFocusId && child.Enabled);
        if (focus is not null)
        {
            accessibleView.Focus(focus);
            accessibleScroll.EnsureVisible(focus);
        }
        return accessibleView;

        void AddAction(string id, string label, Action action, bool enabled = true, string value = "")
        {
            UiActionSettingRow row = new()
            {
                Id = id,
                Text = label,
                Value = value,
                Enabled = enabled,
                FontSize = 18 * TextScale,
                ContentMeasured = true,
                Click = () =>
                {
                    action();
                    if (AccessibleControlsOpen && accessibleView is not null)
                    {
                        RefreshAccessibleControls();
                    }
                }
            };
            rows.Children.Add(row);
        }

        void AddProperties(LightingProperty first, LightingProperty last)
        {
            for (LightingProperty property = first; property <= last; property++)
            {
                LightingProperty selected = property;
                if (CanEditProperty(selected))
                {
                    AddAction($"lighting-property-{selected}", AccessiblePropertyLabel(selected), () => BeginPropertyEdit(selected), value: PropertyText(selected) + (EditingProperty == selected ? "|" : ""));
                }
            }
        }

        void Press(UiRect bounds) => PointerPress(new Vector2(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));

        void PlaceOnScene(string kind)
        {
            BeginReceiverPlacement(kind);
            if (receiverPlacementKind is not null)
            {
                CloseAccessibleControls();
            }
        }

        void SetToolForScene(LightingTransformTool tool)
        {
            SetTool(tool);
            CloseAccessibleControls();
        }
    }

    internal bool NavigateAccessibleControls(UiKey key)
    {
        UiView active = BuildAccessibleControlsView();
        if (key == UiKey.Cancel)
        {
            BackAccessibleControls();
            return true;
        }
        if (key is UiKey.PageUp or UiKey.PageDown)
        {
            return accessibleScroll?.Key(key) == true;
        }
        if (key == UiKey.Tab && !ShortcutsVisible && !ColorPickerVisible && !DiscardConfirmation)
        {
            SetAccessiblePage((accessiblePage + 1) % 4);
            return true;
        }
        bool handled = active.Key(key);
        if (accessibleView is not null && active.FocusedElement is { } focused && accessibleRows?.Children.Contains(focused) == true)
        {
            accessibleScroll?.EnsureVisible(focused);
        }
        return handled;
    }

    private void SetAccessiblePage(int page)
    {
        if (!CommitPendingEdit())
        {
            return;
        }
        accessiblePage = page;
        accessibleOffset = 0;
        accessibleFocusId = null;
        accessibleView = null;
    }

    private void BackAccessibleControls()
    {
        if (DiscardConfirmation)
        {
            ContinueEditing();
        }
        else if (CapturingShortcut is not null)
        {
            CapturingShortcut = null;
        }
        else if (ShortcutsVisible)
        {
            ShortcutsVisible = false;
        }
        else if (ColorPickerVisible)
        {
            ColorPickerVisible = false;
        }
        else if (propertyEdit is not null)
        {
            CancelProperty();
        }
        else
        {
            CloseAccessibleControls();
        }
        if (AccessibleControlsOpen)
        {
            RefreshAccessibleControls();
        }
    }

    private string State(bool on) => on ? T("debug.addactor.value.on", "On") : T("debug.addactor.value.off", "Off");

    private UiLabel AccessibleLabel(string text, float size) => new() { Text = text, FontSize = size * TextScale, TextFlow = UiTextFlow.Wrap };

    private string AccessiblePropertyLabel(LightingProperty property) => property switch
    {
        LightingProperty.Name => T("lighting.editor.accessible.name", "Name"),
        LightingProperty.PositionX or LightingProperty.PositionY or LightingProperty.PositionZ => F("lighting.editor.accessible.position", "Position {0}", property.ToString()[^1]),
        LightingProperty.DirectionX or LightingProperty.DirectionY or LightingProperty.DirectionZ => F("lighting.editor.accessible.direction", "Direction {0}", property.ToString()[^1]),
        LightingProperty.ReceiverX or LightingProperty.ReceiverY or LightingProperty.ReceiverZ => F("lighting.editor.accessible.receiver-center", "Center {0}", property.ToString()[^1]),
        LightingProperty.ReceiverWidth => T("lighting.editor.width", "Width"),
        LightingProperty.ReceiverExtent => SelectedReceiver?.Kind == "wall" ? T("lighting.editor.height", "Height") : T("lighting.editor.depth", "Depth"),
        LightingProperty.ReceiverHeading => T("lighting.editor.heading", "Heading °"),
        _ => LightingPropertyLabel(property)
    };
}
