using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private readonly Dictionary<FieldBackgroundKey, bool> inspectionBackgrounds = [];
    private readonly Dictionary<int, bool> inspectionObjects = [];
    private readonly HashSet<(int Object, int Script)> inspectionDisabledScripts = [];

    public SceneInspectorSnapshot? ReadSceneInspection()
    {
        return ReadSceneInspection(null);
    }

    public SceneInspectorSnapshot? ReadSceneInspection(Func<string, string, object?[], string>? format)
    {
        if (session.State.Scene != SceneKind.Field)
        {
            return null;
        }
        EnsureField();
        RefreshSceneMods();
        if (Field is null)
        {
            return null;
        }
        List<SceneInspectorEntry> entries = [];
        foreach (var group in Field.Background.GroupBy(Key).OrderBy(group => group.Key.Layer).ThenBy(group => group.Key.ModuleId).ThenBy(group => group.Key.State))
        {
            FieldBackgroundKey key = group.Key;
            BackgroundTile[] tiles = group.ToArray();
            bool native = tiles.Any(tile => tile.Draw) && (key.ModuleId == 255 || Events.BackgroundStates.GetValueOrDefault(key.ModuleId, -1) == key.State);
            var patchedTiles = tiles.Where(modBackgrounds.ContainsKey).ToArray();
            bool fromMod = patchedTiles.Length > 0;
            bool inspected = inspectionBackgrounds.TryGetValue(key, out bool overrideVisible);
            bool enabled = inspected ? overrideVisible : tiles.Any(tile => modBackgrounds.TryGetValue(tile, out var mod) ? mod.Visible : tile.Draw && (key.ModuleId == 255 || Events.BackgroundStates.GetValueOrDefault(key.ModuleId, -1) == key.State));
            string name = key.ModuleId == 255
                ? Text("layer-static", "Layer {0} · static · state {1}", key.Layer, key.State)
                : Text("layer-module", "Layer {0} · module {1} · state {2}", key.Layer, key.ModuleId, key.State);
            entries.Add(new(key.ToString(), SceneInspectorKind.Layer, name, enabled,
            [
                Text("address", "Address: {0}", key),
                Text("tile-count", "Tiles: {0} · original layer active: {1}", tiles.Length, State(native)),
                Text("module-state", "Module state: {0}", key.ModuleId == 255 ? Text("static", "static") : Events.BackgroundStates.GetValueOrDefault(key.ModuleId, -1)),
                Text("bounds", "Bounds: ({0}, {1})–({2}, {3})", tiles.Min(tile => tile.X), tiles.Min(tile => tile.Y), tiles.Max(tile => tile.X + tile.Image.Width), tiles.Max(tile => tile.Y + tile.Image.Height)),
                Text("depths", "Depths: {0}", string.Join(", ", tiles.Select(tile => tile.Z).Distinct().Order().Take(12))),
                Text("blend", "Blending: {0}", string.Join(", ", tiles.Select(tile => tile.BlendMode).Distinct())),
                fromMod ? Text("mod-tiles", "Mod: {0} · {1} of {2} tiles", string.Join(", ", patchedTiles.Select(tile => modBackgrounds[tile].Package).Distinct()), patchedTiles.Length, tiles.Length) : Text("no-mod", "Mod: none"),
                Visibility(inspected, overrideVisible)
            ]));
        }
        foreach (ActorState actor in Events.Actors)
        {
            var visual = CreateVisual(actor, false);
            bool patched = modActors.TryGetValue(actor.ObjectId, out var mod);
            string modelName = visual.ModelId >= 0 && visual.ModelId < presentationField!.Models.Count ? presentationField.Models[visual.ModelId].Name : Text("no-model", "no model");
            entries.Add(new($"object:{actor.ObjectId}", SceneInspectorKind.Object, Text("object-model", "Object {0} · {1}", actor.ObjectId, modelName), visual.Visible,
            [
                Text("object-character", "Object: {0} · character: {1}", actor.ObjectId, actor.CharacterId),
                Text("native-state", "Native active: {0}; visible: {1}", State(actor.Active), State(actor.Visible)),
                Text("talk", "Talk enabled: {0}; native model: {1}", State(actor.TalkEnabled), actor.RenderModelId),
                Text("render-model", "Rendered model: {0} · {1}", visual.ModelId, modelName),
                Text("position", "Position: {0:0.##}, {1:0.##}, {2:0.##} · triangle: {3}", actor.X, actor.Y, actor.Z, actor.WalkmeshTriangle),
                Text("direction", "Direction: {0:0.##} · animation: {1} · frame: {2:0.##}", visual.Direction, visual.AnimationId, visual.AnimationFrame),
                patched ? Text("mod-condition", "Mod: {0} · condition active: {1}", mod.Package, State(IsActorPatchActive(mod.Patch, mod.Package))) : Text("no-mod", "Mod: none"),
                Visibility(inspectionObjects.TryGetValue(actor.ObjectId, out bool visible), visible),
                Text("object-effect", "Visibility changes rendering. Events and collision keep running.")
            ]));
        }
        foreach (FieldScriptInspection script in Events.InspectScripts())
        {
            bool enabled = !inspectionDisabledScripts.Contains((script.ObjectId, script.ScriptId));
            string state = script.Status switch
            {
                "Idle" => Text("idle", "Idle"),
                "Running" => Text("running", "Running"),
                _ when script.Status.StartsWith("Waiting: ", StringComparison.Ordinal) => Text("waiting", "Waiting: {0}", script.Status["Waiting: ".Length..]),
                _ => script.Status
            };
            entries.Add(new($"event:{script.ObjectId}:{script.ScriptId}", SceneInspectorKind.Event, Text("object-script", "Object {0} · script {1}", script.ObjectId, script.ScriptId), enabled,
            [
                Text("operations", "Operations: {0}–{1}", script.Start, script.End - 1),
                Text("script-status", "Status: {0} · active fibers: {1}", state, script.RunningCount),
                Text("current-operation", "Current operation: {0}", script.Operation?.ToString() ?? Text("no-operation", "none")),
                enabled ? Text("execution-enabled", "Execution: enabled") : Text("execution-suspended", "Execution: temporarily suspended"),
                Text("suspension", "Suspension preserves instructions, operands and pending requests."),
                Text("script-dependencies", "Other scripts may wait for this event. Existing timers continue when gameplay resumes.")
            ]));
        }
        return new(Field.Id, Field.Name, Events.Frame, entries);

        string Text(string id, string original, params object?[] values) => format?.Invoke("inspector.scene." + id, original, values) ?? SystemTextCatalog.Format(original, original, values);
        string State(bool enabled) => format is null ? enabled.ToString() : enabled ? Text("on", "On") : Text("off", "Off");
        string Visibility(bool overridden, bool visible) => overridden ? Text("visibility", "Temporary visibility: {0}", State(visible)) : Text("visibility-inherited", "Temporary visibility: inherited");
    }

    public void ApplySceneInspection(SceneInspectorCommand command)
    {
        SceneInspectorSnapshot snapshot = ReadSceneInspection() ?? throw new InvalidOperationException("Scene inspection requires an active field.");
        if (command.Reset)
        {
            ClearSceneInspection();
            return;
        }
        SceneInspectorEntry entry = snapshot.Entries.SingleOrDefault(entry => entry.Id == command.EntryId) ?? throw new ArgumentException("The selected scene entry no longer exists.", nameof(command));
        bool enabled = command.Enabled ?? !entry.Enabled;
        string[] parts = entry.Id.Split(':');
        switch (entry.Kind)
        {
            case SceneInspectorKind.Layer:
                inspectionBackgrounds[new(int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]))] = enabled;
                break;
            case SceneInspectorKind.Object:
                int objectId = int.Parse(parts[1]);
                ActorState actor = Events.Actors.Single(actor => actor.ObjectId == objectId);
                // Validate the proposed presentation before publishing an override to the inspector and renderer.
                CreateVisual(actor, true, enabled);
                inspectionObjects[objectId] = enabled;
                break;
            case SceneInspectorKind.Event:
                var key = (int.Parse(parts[1]), int.Parse(parts[2]));
                if (enabled)
                {
                    inspectionDisabledScripts.Remove(key);
                }
                else
                {
                    inspectionDisabledScripts.Add(key);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(command));
        }
    }

    private void ClearSceneInspection()
    {
        inspectionBackgrounds.Clear();
        inspectionObjects.Clear();
        inspectionDisabledScripts.Clear();
    }
}
