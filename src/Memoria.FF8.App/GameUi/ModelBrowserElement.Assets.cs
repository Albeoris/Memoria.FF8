using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed partial class ModelBrowserWorkspace
{
    private const int AssetPageSize = 7;

    private UiElement Assets()
    {
        UiGrid body = Columns([1.05f, 1.45f, 0.96f]);
        UiStack rows = Stack();
        UiGrid tabs = Grid([1, 1]);
        tabs.Children.Add(Button("model-assets-objects", controller.ImportSelection ? controller.SystemText("model.import.geometry-springs", "Geometry & springs") : Text("inspector.ui.modelbrowserelement.assets.drawassets.objects", "Objects"), () => controller.SetAssetTab(false), value: !controller.ClipsTab ? "›" : ""));
        string clipsLabel = controller.VisualEditor is null ? Text("inspector.ui.modelbrowserelement.assets.drawassets.clips", "Clips") : Text("model.visual.actions", "Actions");
        tabs.Children.Add(Button("model-assets-clips", clipsLabel, () => controller.SetAssetTab(true), value: controller.ClipsTab ? "›" : "", column: 1));
        rows.Children.Add(tabs);
        rows.Children.Add(Button("model-asset-search", Text("inspector.ui.modelbrowserelement.assets.drawassets.search.assets", "Search assets (* / ?)"), () => controller.SetSearchFocused(!controller.SearchFocused), value: controller.AssetSearch));
        rows.Children.Add(Label(controller.DiscoveryStatus, 16));

        IReadOnlyList<ModelBrowserAssetRow> assets = controller.VisibleAssets;
        int first = controller.AssetIndex / AssetPageSize * AssetPageSize;
        for (int index = first; index < Math.Min(first + AssetPageSize, assets.Count); index++)
        {
            int target = index;
            ModelBrowserAssetRow row = assets[index];
            UiGrid asset = Grid([8, 1]);
            UiElement item = Button($"model-asset-{index}", row.DisplayName, () => controller.SelectAssetRow(target, true));
            asset.Children.Add(item);
            asset.Children.Add(Button($"model-asset-mark-{index}", controller.SelectedAssets.Contains(row.Id) ? "✓" : "□", () => controller.ToggleAsset(row.Id), enabled: row.Supported, column: 1));
            rows.Children.Add(asset);
            if (index == controller.AssetIndex && !controller.PreviewFocused)
            {
                selectedListRow = item;
            }
        }
        UiGrid paging = Grid([1, 1]);
        paging.Children.Add(Button("model-asset-previous", Text("textures.page.previous", "Previous page"), () => controller.SelectAssetRow(controller.AssetIndex - AssetPageSize, true), enabled: first > 0));
        paging.Children.Add(Button("model-asset-next", Text("textures.page.next", "Next page"), () => controller.SelectAssetRow(controller.AssetIndex + AssetPageSize, true), enabled: first + AssetPageSize < assets.Count, column: 1));
        rows.Children.Add(paging);

        ModelBrowserAssetRow? active = assets.ElementAtOrDefault(controller.AssetIndex);
        if (active is not null)
        {
            rows.Children.Add(Button("model-mark-group", controller.FormatSystemText("debug.models.mark-group", "Group: {0}", active.DisplayGroup), () => controller.ToggleGroup(active.Group), value: new[] { "", "−", "✓" }[controller.GroupSelection(active.Group)]));
            rows.Children.Add(Label(active.DisplayDetail, 16));
        }
        rows.Children.Add(Button("model-mark-all", Text("inspector.ui.modelbrowserelement.assets.drawassets.select.all", "Select all"), () => controller.SelectAssets(visibleOnly: false)));
        rows.Children.Add(Button("model-mark-visible", Text("inspector.ui.modelbrowserelement.assets.drawassets.select.visible", "Select visible"), () => controller.SelectAssets(visibleOnly: true)));
        rows.Children.Add(Button("model-clear-marked", Text("inspector.ui.modelbrowserelement.assets.drawassets.clear.all", "Clear all"), () => controller.SelectAssets(visibleOnly: false, clear: true)));
        listScroll = Scroll(rows, offset => listOffset = offset);
        body.Children.Add(Panel(listScroll));

        UiElement surface = Preview(viewer: true);
        surface.GridColumn = 1;
        body.Children.Add(surface);

        UiStack controls = Stack();
        if (controller.VisualEditor is { } editor)
        {
            AddVisualMapping(controls, editor);
        }
        else if (controller.ImportSelection && controller.EditImportedVisual is { } editBinding)
        {
            controls.Children.Add(Button("model-visual-edit", Text("model.visual.binding", "Model binding"), editBinding));
        }
        controls.Children.Add(Label(controller.SelectionSummary, 17));
        AddScope(controls);
        AddPlaybackControls(controls);
        AddCameraControls(controls);
        AddContext(controls);
        commandsScroll = Scroll(controls, offset => commandOffset = offset);
        body.Children.Add(Panel(commandsScroll, column: 2));
        return body;
    }

    private void AddPlaybackControls(UiStack controls)
    {
        if (controller.FieldActionCount > 0)
        {
            controls.Children.Add(Label(controller.FieldActionDescription, 16));
            UiGrid actions = Grid([1, 1]);
            actions.Children.Add(Button("model-action-previous", Text("model.preview.previous-action", "Previous action"), () => controller.StepFieldAction(-1), enabled: controller.FieldActionCount > 1));
            actions.Children.Add(Button("model-action-next", Text("model.preview.next-action", "Next action"), () => controller.StepFieldAction(1), enabled: controller.FieldActionCount > 1, column: 1));
            controls.Children.Add(actions);
            if (controller.FieldPreviewHasSprings)
            {
                controls.Children.Add(Button("model-preview-springs", controller.FieldPreviewSpringsEnabled ? Text("model.preview.springs-on", "Spring Bones: on") : Text("model.preview.springs-off", "Spring Bones: off"), controller.ToggleFieldPreviewSprings));
            }
        }
        if (controller.ClipDuration > 0)
        {
            controls.Children.Add(new PlaybackPosition(controller) { Id = "model-clip-time", Height = Math.Max(20, 32 * controller.TextScale) });
        }
        controls.Children.Add(Button("model-toggle-playback", controller.Playing ? Text("inspector.ui.modelbrowserelement.assets.drawassets.pause", "Pause") : Text("inspector.ui.modelbrowserelement.assets.drawassets.play", "Play"), controller.TogglePlayback));
        controls.Children.Add(Button("model-frame-back", Text("model.playback.previous-frame", "< frame"), () => controller.StepFrame(-1)));
        controls.Children.Add(Button("model-frame-forward", Text("model.playback.next-frame", "frame >"), () => controller.StepFrame(1)));
        controls.Children.Add(Button("model-toggle-loop", controller.Loop ? Text("inspector.ui.modelbrowserelement.assets.drawassets.loop.on", "Loop: on") : Text("inspector.ui.modelbrowserelement.assets.drawassets.loop.off", "Loop: off"), controller.ToggleLoop));
        controls.Children.Add(Button("model-cycle-speed", Text("debug.models.clip-speed", "Playback speed"), controller.CyclePlaybackSpeed, value: controller.FormatSystemText("model.playback.speed", "{0:0.##}x", controller.PlaybackSpeed)));
    }

    private sealed class PlaybackPosition(ModelBrowserController controller) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            float ratio = controller.ClipDuration > 0 ? Math.Clamp(controller.PlaybackSeconds / controller.ClipDuration, 0, 1) : 0;
            theme.Progress(canvas, new UiRect(Bounds.X + 4, Bounds.Bottom - 6, Math.Max(0, Bounds.Width - 8), 5), ratio, true);
            int frame = (int)MathF.Round(Math.Min(controller.PlaybackSeconds, controller.ClipDuration) / controller.ClipFrameSeconds);
            int frames = (int)MathF.Round(controller.ClipDuration / controller.ClipFrameSeconds) + 1;
            string label = controller.FormatSystemText("debug.models.clip-frame", "Frame {0}/{1}", frame, frames);
            canvas.Text(label, 15 * controller.TextScale, Bounds, theme.Foreground, UiAlignment.Start, UiTextFlow.Wrap);
        }

        public override void Pointer(float x, float y)
        {
            controller.Seek(controller.ClipDuration * Math.Clamp((x - Bounds.X) / Bounds.Width, 0, 1));
        }
    }
}
