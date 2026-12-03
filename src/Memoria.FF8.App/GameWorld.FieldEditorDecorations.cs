using Memoria.FF8.Assets;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private FieldEditorDecorationPreview? editorDecoration;
    private FieldAssets? editorDecorationField;
    private IReadOnlyDictionary<FieldBackgroundKey, bool>? editorDecorationVisibility;

    private bool EditorDecorationIsolated => ReferenceEquals(editorDecorationField, Field) && editorDecoration is { Isolate: true };

    private FieldEditorDecoration[] ReadEditorDecorations()
    {
        return Field!.Background.GroupBy(tile => (tile.Layer, tile.AnimationId, tile.AnimationState, tile.Z))
            .OrderBy(group => group.Key.Layer).ThenBy(group => group.Key.AnimationId).ThenBy(group => group.Key.AnimationState).ThenBy(group => group.Key.Z)
            .Select(group => new FieldEditorDecoration(group.Key.Layer, group.Key.AnimationId, group.Key.AnimationState, group.Key.Z, group.Count(),
                group.Any(tile => modBackgrounds.TryGetValue(tile, out var mod) ? mod.Visible : tile.Draw && (tile.AnimationId == 255 || Events.BackgroundStates.GetValueOrDefault(tile.AnimationId, -1) == tile.AnimationState))))
            .ToArray();
    }

    internal void PreviewEditorDecoration(FieldEditorDecorationPreview? preview)
    {
        if (preview is null)
        {
            editorDecoration = null;
            editorDecorationField = null;
            editorDecorationVisibility = null;
            return;
        }
        FieldAssets field = Field ?? throw new InvalidOperationException("No field is loaded for decoration preview.");
        FieldBackgroundKey[] groups = field.Background.Select(tile => new FieldBackgroundKey(tile.Layer, tile.AnimationId, tile.AnimationState)).Distinct().ToArray();
        if (!groups.Any(group => group.ModuleId == preview.ModuleId && group.State == preview.State))
        {
            throw new ArgumentException("The selected module state does not occur in the loaded field.");
        }
        editorDecoration = preview;
        editorDecorationField = field;
        editorDecorationVisibility = groups.Where(group => preview.Isolate || group.ModuleId == preview.ModuleId)
            .ToDictionary(group => group, group => group.ModuleId == preview.ModuleId && group.State == preview.State);
    }

    private IReadOnlyDictionary<FieldBackgroundKey, bool>? DecorationVisibility()
    {
        return ReferenceEquals(editorDecorationField, Field) ? editorDecorationVisibility : null;
    }
}
