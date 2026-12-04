using System.Numerics;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed class LightingEditorElement(LightingEditorController controller) : UiElement
{
    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        controller.DrawEditor(canvas, theme);
    }
}

public sealed partial class LightingEditorController
{
    private static readonly UiColor PanelColor = new(24, 29, 38, 245);
    private static readonly UiColor InputColor = new(13, 18, 26);
    private static readonly UiColor AccentColor = new(79, 175, 219);
    private static readonly UiColor ErrorColor = new(255, 199, 118);
    private static readonly UiColor[] AxisColors = [new(241, 84, 88), new(100, 215, 118), new(90, 151, 255)];
    private static readonly UiColor[] ColorPalette = [new(255, 255, 255), new(255, 220, 170), new(255, 150, 55), new(255, 65, 65), new(255, 120, 190), new(175, 100, 255), new(95, 150, 255), new(80, 235, 255), new(110, 255, 125), new(255, 240, 85), new(128, 128, 128), new(0, 0, 0)];

    internal void DrawEditor(IUiCanvas canvas, UiTheme theme)
    {
        if (!OverlayVisible)
        {
            return;
        }
        DrawSceneGuides(canvas, theme);
        if (IsDraggingLight)
        {
            return;
        }
        DrawReceiverGuides(canvas);
        if (controllerPickPoint is { } point)
        {
            canvas.Line(point.X - 10, point.Y, point.X + 10, point.Y, AccentColor, 3);
            canvas.Line(point.X, point.Y - 10, point.X, point.Y + 10, AccentColor, 3);
        }
        if (AccessibleControlsOpen)
        {
            return;
        }
        Panel(canvas, LightingEditorLayout.Header);
        Panel(canvas, LightingEditorLayout.Sources);
        Panel(canvas, LightingEditorLayout.Properties);
        Panel(canvas, LightingEditorLayout.Footer);
        Label(canvas, F("lighting.editor.field-lights-0-1", "Field lights / {0} · {1}", DisplayFieldName ?? Draft.FieldName, DraftStatus), 20, new(26, 20, 560, 26), theme.Foreground);
        Label(canvas, F("lighting.editor.0-authoring-preview-simulation-paused", "{0} · Authoring preview · Simulation paused", ModName), 13, new(26, 47, 560, 18), AccentColor);
        Button(canvas, theme, AccessibleControlsBounds, T("lighting.editor.accessible.controls", "Controls"));
        Button(canvas, theme, LightingEditorLayout.Undo, T("lighting.editor.undo", "Undo"), false, History.CanUndo);
        Button(canvas, theme, LightingEditorLayout.Redo, T("lighting.editor.redo", "Redo"), false, History.CanRedo);
        Button(canvas, theme, LightingEditorLayout.Settings, T("lighting.editor.shortcuts", "Shortcuts"));
        Button(canvas, theme, LightingEditorLayout.Save, T("lighting.editor.save-field", "Save field"), true);
        Button(canvas, theme, LightingEditorLayout.Cancel, T("lighting.editor.cancel-close", "Cancel / Close"));
        Button(canvas, theme, LightingEditorLayout.Move, T("lighting.editor.move", "Move"), ActiveTool == LightingTransformTool.Translate, SupportsTransform(LightingTransformTool.Translate));
        Button(canvas, theme, LightingEditorLayout.Rotate, T("lighting.editor.aim", "Aim"), ActiveTool == LightingTransformTool.Rotate);
        Button(canvas, theme, LightingEditorLayout.Orbit, T("lighting.editor.rotate-light-around-pivot", "Rotate light around pivot"), ActiveTool == LightingTransformTool.Orbit, SupportsTransform(LightingTransformTool.Orbit));
        Button(canvas, theme, LightingEditorLayout.Pivot, T("lighting.editor.pick-scene-pivot", "Pick scene pivot"), PickingPivot);
        Button(canvas, theme, LightingEditorLayout.ResetView, T("lighting.editor.reset-view", "Reset view"));
        DrawReceiverTools(canvas, theme);
        DrawInspectionTools(canvas, theme);
        DrawSources(canvas, theme);
        DrawProperties(canvas, theme);
        string moveHint = SupportsTransform(LightingTransformTool.Translate) ? F("lighting.editor.drag-marker-0-move", "Drag marker / {0} move · ", DescribeShortcut(LightingEditorCommand.Translate)) : "";
        string hints = transform is null
            ? F("lighting.editor.0-1-aim-wheel-zoom-middle-drag", "{0}{1} aim · Wheel zoom · Middle-drag pan · {2} hide UI", moveHint, DescribeShortcut(LightingEditorCommand.Rotate), DescribeShortcut(LightingEditorCommand.ToggleVisibility))
            : F("lighting.editor.0-1-2-constrain-3-confirm-right", "{0}/{1}/{2} constrain · {3} confirm · Right click cancel", DescribeShortcut(LightingEditorCommand.AxisX), DescribeShortcut(LightingEditorCommand.AxisY), DescribeShortcut(LightingEditorCommand.AxisZ), DescribeShortcut(LightingEditorCommand.Confirm));
        Label(canvas, Message, 14, new(24, 656, 1232, 21), ErrorColor);
        Label(canvas, hints, 13, new(24, 682, 1232, 18), theme.Muted);
        if (transform is not null || propertyEdit is not null)
        {
            Button(canvas, theme, LightingEditorLayout.CancelEdit, T("lighting.editor.cancel-edit", "Cancel edit"));
        }
        if (transform is { } active)
        {
            string constraint = active.Axis != LightingAxis.None ? F("lighting.editor.world-axis", "World {0}", active.Axis) : active.Tool switch
            {
                LightingTransformTool.Translate => T("lighting.editor.camera-plane", "Camera plane"),
                LightingTransformTool.Rotate => T("lighting.editor.camera-axis", "Camera axis"),
                _ => T("lighting.editor.world-z", "World Z")
            };
            string numeric = active.Numeric.Length == 0 ? T("lighting.editor.mouse", "Mouse") : active.Tool == LightingTransformTool.Translate ? F("lighting.editor.units", "{0} units", active.Numeric) : active.Numeric + "°";
            Panel(canvas, new(270, 566, 675, 34));
            string tool = active.Tool switch
            {
                LightingTransformTool.Translate => T("lighting.editor.move", "Move"),
                LightingTransformTool.Rotate => T("lighting.editor.aim", "Aim"),
                _ => T("lighting.editor.rotate-light-around-pivot", "Rotate light around pivot")
            };
            Label(canvas, tool + "  /  " + constraint + "  /  " + numeric, 17, new(281, 574, 650, 24), theme.Foreground);
        }
        if (!string.IsNullOrEmpty(RendererStatus))
        {
            Panel(canvas, new(270, 232, 675, 42));
            Label(canvas, RendererStatus, 13, new(280, 240, 655, 28), ErrorColor);
        }
        if (SelectionLocationNotice is { } locationNotice)
        {
            Panel(canvas, new(270, 280, 675, 48));
            canvas.Text(locationNotice, 13, new(280, 286, 655, 38), ErrorColor);
        }
        if (ShortcutsVisible)
        {
            DrawShortcutDialog(canvas, theme);
        }
        if (ColorPickerVisible)
        {
            DrawColorPicker(canvas, theme);
        }
        if (DiscardConfirmation)
        {
            DrawDiscardDialog(canvas, theme);
        }
    }

    private void DrawSources(IUiCanvas canvas, UiTheme theme)
    {
        Label(canvas, T("lighting.editor.scene-sources", "Scene sources"), 16, new(24, 94, 216, 22), theme.Foreground);
        Button(canvas, theme, LightingEditorLayout.Add, T("lighting.editor.add-light", "Add light"));
        Button(canvas, theme, LightingEditorLayout.AddFill, T("lighting.editor.add-fill", "Add fill"));
        Button(canvas, theme, LightingEditorLayout.AddSunlight, T("lighting.editor.add-sunlight", "Add sunlight"));
        Button(canvas, theme, LightingEditorLayout.Delete, T("lighting.editor.delete", "Delete"), false, Selected is not null);
        for (int row = 0; row < LightingEditorLayout.VisibleLights && ListOffset + row < Draft.Lights.Count; row++)
        {
            FieldLight light = Draft.Lights[ListOffset + row];
            UiRect bounds = LightingEditorLayout.LightRow(row);
            canvas.Fill(bounds, light.Id == SelectedId ? new UiColor(39, 83, 108) : InputColor);
            canvas.Fill(new(bounds.X + 5, bounds.Y + 8, 10, 10), light.Enabled ? LightColor(light) : new UiColor(74, 74, 74));
            Label(canvas, light.Name, 14, new(bounds.X + 22, bounds.Y + 5, bounds.Width - 50, 20), light.Enabled ? theme.Foreground : theme.Muted);
            if (Draft.PrimaryLightId == light.Id)
            {
                Label(canvas, "P", 15, new(bounds.Right - 20, bounds.Y + 5, 16, 20), ErrorColor);
            }
        }
        if (Draft.Lights.Count == 0)
        {
            canvas.Text(T("lighting.editor.no-lights-in-this-field-n-nadd", "No lights in this field.\n\nAdd light places a spotlight above the ground pivot. Add sunlight lights the scene from a single direction."), 15, new(28, 202, 208, 200), theme.Muted);
        }
        Label(canvas, F("lighting.editor.0-8-enabled-1-total", "{0} / 8 enabled · {1} total", Draft.Lights.Count(light => light.Enabled), Draft.Lights.Count), 13, new(24, 550, 218, 24), theme.Muted);
        Label(canvas, T("lighting.editor.p-primary-shadow-source", "P = Primary shadow source"), 13, new(24, 575, 218, 23), theme.Muted);
        Label(canvas, T("lighting.editor.mouse-wheel-scrolls-sources", "Mouse wheel scrolls sources"), 12, new(24, 604, 218, 21), theme.Muted);
    }

    private void DrawProperties(IUiCanvas canvas, UiTheme theme)
    {
        string title = Selected switch
        {
            { IsSunlight: true } => T("lighting.editor.sunlight-properties", "SUNLIGHT PROPERTIES"),
            not null => T("lighting.editor.spotlight-properties", "SPOTLIGHT PROPERTIES"),
            _ => T("lighting.editor.light-properties", "Light properties")
        };
        Label(canvas, title, 16, new(972, 94, 282, 22), theme.Foreground);
        if (Selected is { } selected)
        {
            DrawNumeric(canvas, theme, LightingProperty.Name);
            canvas.Fill(LightingEditorLayout.ColorSwatch, LightColor(selected));
            Label(canvas, "RGB", 12, LightingEditorLayout.ColorSwatch.Inset(6), selected.Color.LengthSquared() > 1 ? InputColor : theme.Foreground);
            Button(canvas, theme, LightingEditorLayout.Enabled, selected.Enabled ? "✓ " + T("lighting.editor.enabled", "Enabled") : T("lighting.editor.disabled", "Disabled"), selected.Enabled);
            Button(canvas, theme, LightingEditorLayout.Primary, Draft.PrimaryLightId == selected.Id ? "✓ " + T("lighting.editor.primary-shadow", "Primary shadow") : T("lighting.editor.primary-shadow", "Primary shadow"), Draft.PrimaryLightId == selected.Id);
            if (!selected.IsSunlight)
            {
                Label(canvas, T("lighting.editor.position-x-y-z-height", "Position: X / Y / Z (height)"), 13, new(972, 188, 282, 20), theme.Muted);
                DrawNumeric(canvas, theme, LightingProperty.PositionX);
                DrawNumeric(canvas, theme, LightingProperty.PositionY);
                DrawNumeric(canvas, theme, LightingProperty.PositionZ);
            }
            Label(canvas, T("lighting.editor.outward-aim-x-y-z-normalized", "Outward aim: X / Y / Z (normalized)"), 13, new(972, 240, 282, 20), theme.Muted);
            DrawNumeric(canvas, theme, LightingProperty.DirectionX);
            DrawNumeric(canvas, theme, LightingProperty.DirectionY);
            DrawNumeric(canvas, theme, LightingProperty.DirectionZ);
            foreach (LightingProperty property in Enum.GetValues<LightingProperty>().Where(property => property is >= LightingProperty.Red and <= LightingProperty.OuterCone && CanEditProperty(property)))
            {
                DrawSlider(canvas, theme, property);
            }
        }
        else
        {
            canvas.Text(T("lighting.editor.select-a-light-in-the-list-or", "Select a light in the list or click a spotlight marker.\n\nXY is ground. Positive Z is height."), 15, new(977, 130, 272, 290), theme.Muted);
        }
        Label(canvas, T("lighting.editor.ground-shadow", "GROUND SHADOW"), 13, new(972, 501, 282, 20), AccentColor);
        DrawSlider(canvas, theme, LightingProperty.ShadowOpacity);
        DrawSlider(canvas, theme, LightingProperty.ShadowSoftness);
        Label(canvas, T("lighting.editor.rgb-srgb-0-255-strength-relative", "RGB: sRGB 0–255 • strength: relative"), 12, new(972, 588, 282, 19), theme.Muted);
        Label(canvas, T("lighting.editor.drag-sliders-or-click-values-and-type", "Drag sliders or click values and type."), 12, new(972, 610, 282, 19), theme.Muted);
    }

    private void DrawNumeric(IUiCanvas canvas, UiTheme theme, LightingProperty property)
    {
        UiRect bounds = LightingEditorLayout.Numeric(property);
        bool editing = EditingProperty == property;
        canvas.Fill(bounds, editing ? new UiColor(35, 66, 87) : InputColor);
        canvas.Line(bounds.X, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1, editing ? AccentColor : new UiColor(67, 77, 89), 1);
        string value = PropertyText(property);
        Label(canvas, value + (editing ? "|" : ""), 14, new(bounds.X + 5, bounds.Y + 4, bounds.Width - 10, bounds.Height - 5), editing && TextSelected ? ErrorColor : theme.Foreground);
    }

    private void DrawSlider(IUiCanvas canvas, UiTheme theme, LightingProperty property)
    {
        UiRect bounds = LightingEditorLayout.Slider(property);
        string name = LightingPropertyLabel(property);
        UiColor color = property switch
        {
            LightingProperty.Red => AxisColors[0],
            LightingProperty.Green => AxisColors[1],
            LightingProperty.Blue => AxisColors[2],
            _ => AccentColor
        };
        Label(canvas, name, 13, new(972, bounds.Y + 4, 76, 22), theme.Foreground);
        (float min, float max) = PropertyRange(property);
        float ratio = Math.Clamp((PropertyValue(property) - min) / Math.Max(0.0001f, max - min), 0, 1);
        canvas.Fill(new(bounds.X, bounds.Y + 8, bounds.Width, 9), InputColor);
        if (property is LightingProperty.Red or LightingProperty.Green or LightingProperty.Blue)
        {
            for (int index = 0; index < 24; index++)
            {
                float value = index / 23f;
                canvas.Fill(new(bounds.X + bounds.Width * index / 24, bounds.Y + 8, bounds.Width / 24 + 1, 9), new((byte)(color.R * value), (byte)(color.G * value), (byte)(color.B * value)));
            }
        }
        else
        {
            canvas.Fill(new(bounds.X, bounds.Y + 8, bounds.Width * ratio, 9), color);
        }
        canvas.Fill(new(bounds.X + bounds.Width * ratio - 3, bounds.Y + 3, 6, 19), theme.Foreground);
        DrawNumeric(canvas, theme, property);
    }

    private string LightingPropertyLabel(LightingProperty property) => property switch
        {
            LightingProperty.Red => T("lighting.editor.red", "Red"),
            LightingProperty.Green => T("lighting.editor.green", "Green"),
            LightingProperty.Blue => T("lighting.editor.blue", "Blue"),
            LightingProperty.Intensity => T("lighting.editor.intensity", "Intensity"),
            LightingProperty.Range => T("lighting.editor.range", "Range"),
            LightingProperty.InnerCone => T("lighting.editor.inner", "Inner °"),
            LightingProperty.OuterCone => T("lighting.editor.outer", "Outer °"),
            LightingProperty.ShadowOpacity => T("lighting.editor.opacity", "Opacity"),
            LightingProperty.ShadowSoftness => T("lighting.editor.softness", "Softness"),
            _ => property.ToString()
        };

    private void DrawSceneGuides(IUiCanvas canvas, UiTheme theme)
    {
        if (!IsDraggingLight)
        {
            DrawInspectionWalkmesh(canvas);
        }
        if ((!IsDraggingLight || ActiveTool == LightingTransformTool.Orbit) && project(Pivot) is { } pivotScreen)
        {
            canvas.Line(pivotScreen.X - 11, pivotScreen.Y, pivotScreen.X + 11, pivotScreen.Y, AccentColor, 2);
            canvas.Line(pivotScreen.X, pivotScreen.Y - 11, pivotScreen.X, pivotScreen.Y + 11, AccentColor, 2);
            Label(canvas, T("lighting.editor.scene-pivot", "scene pivot"), 13, new(pivotScreen.X + 13, pivotScreen.Y + 3, 110, 22), AccentColor);
        }
        foreach (FieldLight light in Draft.Lights)
        {
            bool selected = light.Id == SelectedId;
            if (IsDraggingLight && !selected)
            {
                continue;
            }
            UiColor color = light.Enabled ? LightColor(light) : new UiColor(120, 120, 120);
            if (light.IsSunlight)
            {
                if (selected)
                {
                    DrawSunlightDirection(canvas, light.Direction, color);
                }
                continue;
            }
            if (project(light.Position) is not { } marker)
            {
                continue;
            }
            float radius = selected ? 10 : 7;
            canvas.Line(marker.X, marker.Y - radius, marker.X + radius, marker.Y, color, selected ? 3 : 2);
            canvas.Line(marker.X + radius, marker.Y, marker.X, marker.Y + radius, color, selected ? 3 : 2);
            canvas.Line(marker.X, marker.Y + radius, marker.X - radius, marker.Y, color, selected ? 3 : 2);
            canvas.Line(marker.X - radius, marker.Y, marker.X, marker.Y - radius, color, selected ? 3 : 2);
            Label(canvas, light.Name, 13, new(marker.X + 14, marker.Y - 18, 180, 22), color);
            if (selected)
            {
                DrawBeam(canvas, light, color);
            }
        }
        LightingGizmoSegment? hover = transform is null ? HitGizmo(pointer) : null;
        foreach (LightingGizmoSegment segment in GizmoSegments())
        {
            UiColor color = AxisColors[(int)segment.Axis - 1];
            bool highlighted = ActiveAxis == segment.Axis || hover?.Axis == segment.Axis;
            canvas.Line(segment.Start.X, segment.Start.Y, segment.End.X, segment.End.Y, highlighted ? new UiColor(255, 237, 150) : color, highlighted ? 4 : 2);
            if (segment.Tool == LightingTransformTool.Translate)
            {
                canvas.Fill(new(segment.End.X - 4, segment.End.Y - 4, 8, 8), color);
                Label(canvas, segment.Axis.ToString(), 16, new(segment.End.X + 6, segment.End.Y - 10, 24, 24), color);
            }
        }
    }

    private void DrawSunlightDirection(IUiCanvas canvas, Vector3 direction, UiColor color)
    {
        Vector3 offset = direction * actorScale;
        if (project(Pivot - offset * 1.5f) is not { } start || project(Pivot + offset) is not { } end || Vector2.DistanceSquared(start, end) < 1)
        {
            return;
        }
        Vector2 backward = Vector2.Normalize(start - end) * 12;
        Vector2 wing = new Vector2(-backward.Y, backward.X) * 0.45f;
        Vector2 left = end + backward + wing;
        Vector2 right = end + backward - wing;
        canvas.Line(start.X, start.Y, end.X, end.Y, color, 2);
        canvas.Line(left.X, left.Y, end.X, end.Y, color, 2);
        canvas.Line(right.X, right.Y, end.X, end.Y, color, 2);
    }

    private void DrawBeam(IUiCanvas canvas, FieldLight light, UiColor color)
    {
        DrawWorldLine(canvas, light.Position, light.Position + light.Direction * light.Range, color, 1);
        foreach (float angle in new[] { light.InnerConeDegrees, light.OuterConeDegrees })
        {
            float radians = angle * MathF.PI / 180;
            Vector3 center = light.Position + light.Direction * light.Range * MathF.Cos(radians);
            float radius = light.Range * MathF.Sin(radians);
            int index = 0;
            foreach ((Vector3 start, Vector3 end) in LightingEditorGeometry.Ring(center, light.Direction, radius))
            {
                DrawWorldLine(canvas, start, end, color, 1);
                if (index++ % 12 == 0)
                {
                    DrawWorldLine(canvas, light.Position, start, color, 1);
                }
            }
        }
        if (project(light.Position + light.Direction * light.Range) is { } endPoint)
        {
            Label(canvas, F("lighting.editor.range-0-0", "Range {0:0.##}", light.Range), 12, new(endPoint.X + 6, endPoint.Y, 140, 20), color);
        }
    }

    private void DrawWorldLine(IUiCanvas canvas, Vector3 start, Vector3 end, UiColor color, float width)
    {
        if (project(start) is { } first && project(end) is { } second)
        {
            canvas.Line(first.X, first.Y, second.X, second.Y, color, width);
        }
    }

    private void DrawShortcutDialog(IUiCanvas canvas, UiTheme theme)
    {
        canvas.Fill(new(0, 0, DesignWidth, DesignHeight), new UiColor(0, 0, 0, 165));
        Panel(canvas, new(350, 92, 572, 560));
        Label(canvas, T("lighting.editor.lighting-shortcuts", "LIGHTING SHORTCUTS"), 20, new(372, 108, 520, 28), theme.Foreground);
        Label(canvas, CapturingShortcut is { } capture ? F("lighting.editor.press-a-chord-for-0", "Press a chord for {0}", ShortcutLabel(capture)) : T("lighting.editor.click-an-action-to-rebind-changes-are", "Click an action to rebind. Changes are saved in user preferences."), 13, new(372, 138, 520, 20), AccentColor);
        LightingEditorCommand[] commands = Enum.GetValues<LightingEditorCommand>();
        for (int index = 0; index < commands.Length; index++)
        {
            LightingEditorCommand command = commands[index];
            UiRect bounds = LightingEditorLayout.ShortcutRow(index);
            Button(canvas, theme, bounds, ShortcutLabel(command), CapturingShortcut == command);
            Label(canvas, DescribeShortcut(command), 13, new(bounds.Right - 155, bounds.Y + 5, 150, 22), ErrorColor);
            if (command is not (LightingEditorCommand.OpenEditor or LightingEditorCommand.ToggleVisibility))
            {
                Button(canvas, theme, LightingEditorLayout.ShortcutClear(index), T("lighting.editor.clear", "Clear"));
            }
        }
        Button(canvas, theme, LightingEditorLayout.Defaults, T("lighting.editor.restore-defaults", "Restore defaults"));
        Button(canvas, theme, LightingEditorLayout.SettingsClose, CapturingShortcut is null ? T("lighting.editor.done", "Done") : T("lighting.editor.cancel-capture", "Cancel capture"));
    }

    private void DrawDiscardDialog(IUiCanvas canvas, UiTheme theme)
    {
        canvas.Fill(new(0, 0, DesignWidth, DesignHeight), new UiColor(0, 0, 0, 170));
        Panel(canvas, new(382, 270, 515, 172));
        canvas.Text(T("lighting.editor.discard-unsaved-lighting-changes", "Discard unsaved lighting changes?"), 21, new(432, 291, 412, 46), theme.Foreground);
        canvas.Text(T("lighting.editor.previous-saves-remain-closing-this-scene-editor", "Previous saves remain. Closing this scene editor keeps authoring enabled."), 14, new(432, 337, 412, 34), theme.Muted);
        Button(canvas, theme, LightingEditorLayout.SaveAndExit, T("mods.workspace.save-exit", "Save and exit"));
        Button(canvas, theme, LightingEditorLayout.Discard, T("lighting.editor.discard-changes", "Discard changes"));
        Button(canvas, theme, LightingEditorLayout.Continue, T("lighting.editor.continue-editing", "Continue editing"), true);
    }

    private void DrawColorPicker(IUiCanvas canvas, UiTheme theme)
    {
        Panel(canvas, new(600, 202, 330, 230));
        Label(canvas, T("lighting.editor.light-color", "Light color"), 19, new(618, 218, 296, 28), theme.Foreground);
        for (int index = 0; index < ColorPalette.Length; index++)
        {
            canvas.Fill(LightingEditorLayout.ColorChoice(index), ColorPalette[index]);
        }
        Label(canvas, T("lighting.editor.use-rgb-sliders-values-for-any-custom", "Use RGB sliders / values for any custom color."), 12, new(618, 362, 296, 20), theme.Muted);
        Button(canvas, theme, LightingEditorLayout.ColorClose, T("lighting.editor.close-picker", "Close picker"));
    }

    private static UiColor LightColor(FieldLight light)
    {
        return new((byte)Math.Clamp(light.Color.X * 255, 0, 255), (byte)Math.Clamp(light.Color.Y * 255, 0, 255), (byte)Math.Clamp(light.Color.Z * 255, 0, 255));
    }

    private static void Panel(IUiCanvas canvas, UiRect bounds)
    {
        canvas.Fill(bounds, PanelColor);
        canvas.Line(bounds.X, bounds.Y, bounds.Right, bounds.Y, new UiColor(67, 83, 102), 1);
    }

    private static void Button(IUiCanvas canvas, UiTheme theme, UiRect bounds, string label, bool selected = false, bool enabled = true)
    {
        canvas.Fill(bounds, selected ? new UiColor(35, 94, 120) : new UiColor(45, 54, 67));
        Label(canvas, label, 13, new(bounds.X + 8, bounds.Y + 6, bounds.Width - 16, bounds.Height - 6), enabled ? theme.Foreground : theme.Muted);
    }

    private static void Label(IUiCanvas canvas, string text, float size, UiRect bounds, UiColor color)
    {
        canvas.PushClip(bounds);
        try
        {
            canvas.Text(text, size, bounds, color);
        }
        finally
        {
            canvas.PopClip();
        }
    }
}
