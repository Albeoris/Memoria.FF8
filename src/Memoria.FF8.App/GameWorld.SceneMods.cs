using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private readonly Func<FieldSceneMods>? readSceneMods;
    private FieldSceneMods? appliedSceneMods;
    private FieldAssets? appliedSceneField;
    private ModCatalogSnapshot? appliedPreparedLayerCatalog;
    private bool hasPreparedLayers;
    private bool preparedLayerCatalogHasEntries;
    private FieldAssets? presentationField;
    private FieldSceneImports? sceneImports;
    private IReadOnlyDictionary<int, (int Source, int Visual)> actorVisualModels = new Dictionary<int, (int, int)>();
    private readonly Dictionary<BackgroundTile, (bool Visible, string Package)> modBackgrounds = [];
    private readonly Dictionary<BackgroundTile, bool> modBackgroundVisibility = [];
    private readonly Dictionary<int, (FieldActorPatch Patch, int ModelId, string Package)> modActors = [];

    private void RefreshSceneMods()
    {
        assets.TrimFieldCacheAfterCatalogChange();
        FieldSceneMods current = readSceneMods?.Invoke() ?? FieldSceneMods.Empty;
        if (Field is null)
        {
            return;
        }
        RefreshMovementMod(current);
        GameResourceHost? host = modelOverrides as GameResourceHost;
        ModCatalogSnapshot? layerCatalog = host?.Mods.Catalog ?? (modelOverrides as GameResourceHost.ModelPublication)?.Catalog;
        bool catalogChanged = !ReferenceEquals(layerCatalog, appliedPreparedLayerCatalog);
        if (catalogChanged)
        {
            appliedPreparedLayerCatalog = layerCatalog;
            preparedLayerCatalogHasEntries = layerCatalog?.Files.Any(file => DemasterFieldLayers.IsPayload(file.Format, file.RelativePath)) == true;
        }
        if (ReferenceEquals(current, appliedSceneMods) && ReferenceEquals(Field, appliedSceneField) && (!catalogChanged || !preparedLayerCatalogHasEntries && !hasPreparedLayers && actorVisualModels.Count == 0))
        {
            if (renderer is null || renderer.OutputWidth != renderWidth || renderer.OutputHeight != renderHeight)
            {
                renderer = CreateFieldRenderer(presentationField ?? Field, renderWidth, renderHeight);
            }
            RevalidateDebugAnimations();
            return;
        }
        FieldSceneImports imports = new(assets);
        try
        {
            ApplySceneMods(current, layerCatalog, host is null ? null : host.Mods.ReportResourceRejection, imports);
        }
        finally
        {
            if (!ReferenceEquals(sceneImports, imports))
            {
                imports.Dispose();
            }
        }
    }

    private void ApplySceneMods(FieldSceneMods current, ModCatalogSnapshot? layerCatalog, Action<ModDiagnostic>? reportDiagnostic, FieldSceneImports imports)
    {
        FieldAssets field = Field!;
        ResetFieldPresentation();
        Dictionary<BackgroundTile, (bool Visible, string Package)> backgrounds = [];
        Dictionary<int, (FieldActorPatch Patch, int ModelId, string Package)> actors = [];
        List<FieldModel> models = field.Models.ToList();
        Dictionary<(int Field, int Model, int? Enemy), int> importedModels = [];
        foreach (OwnedFieldScenePatch owned in current.Patches.Where(item => item.Patch.FieldId == field.Id || item.Patch.FieldName.Equals(field.Name, StringComparison.OrdinalIgnoreCase)))
        {
            FieldScenePatch patch = owned.Patch;
            if (patch.FieldId != field.Id || !patch.FieldName.Equals(field.Name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{owned.PackageId}: fieldId and fieldName must identify the same installed field.");
            }
            foreach (FieldBackgroundPatch background in patch.Backgrounds)
            {
                FieldBackgroundKey key = new(background.Layer, background.ModuleId, background.State);
                BackgroundTile[] selected = field.Background.Where(background.Matches).ToArray();
                if (selected.Length == 0)
                {
                    throw new InvalidDataException($"{owned.PackageId}: {field.Name} has no background {key}.");
                }
                foreach (BackgroundTile tile in selected)
                {
                    backgrounds.TryAdd(tile, (background.Visible, owned.PackageId));
                }
            }
            foreach (FieldActorPatch actor in patch.Actors)
            {
                if (!Events.Actors.Any(item => item.ObjectId == actor.ObjectId))
                {
                    throw new InvalidDataException($"{owned.PackageId}: {field.Name} has no object {actor.ObjectId}.");
                }
                if (actor.When is { } condition && !field.Background.Any(tile => tile.AnimationId == condition.ModuleId && tile.AnimationState == condition.State))
                {
                    throw new InvalidDataException($"{owned.PackageId}: {field.Name} has no background state {condition.ModuleId}:{condition.State}.");
                }
                int modelId = actor.Model.ModelId;
                if (actor.Model.FieldId == field.Id && actor.BattleEnemyId is null)
                {
                    field.GetAnimationFrameCount(modelId, actor.AnimationId);
                }
                else
                {
                    var source = (actor.Model.FieldId, actor.Model.ModelId, Enemy: actor.BattleEnemyId);
                    if (!importedModels.TryGetValue(source, out modelId))
                    {
                        modelId = models.Count;
                        FieldModel donor = imports.Load(source.FieldId, source.ModelId);
                        models.Add(source.Enemy is int enemy ? ModelExchange.ToFieldBattlePresentation(BattleResources.LoadEnemy(enemy), donor) : donor);
                        importedModels.Add(source, modelId);
                    }
                    if ((uint)actor.AnimationId >= models[modelId].Animations.Count)
                    {
                        throw new InvalidDataException($"Field {source.FieldId}: missing model {source.ModelId}, animation {actor.AnimationId}.");
                    }
                }
                actors.TryAdd(actor.ObjectId, (actor, modelId, owned.PackageId));
            }
        }
        IReadOnlyList<BackgroundTile> presentationTiles = field.Background;
        var renderedVisibility = new Dictionary<BackgroundTile, bool>();
        if (preparedLayerCatalogHasEntries)
        {
            var layers = DemasterFieldLayers.Resolve(layerCatalog!, field, assets.Resources.Source.Language, reportDiagnostic);
            if (layers.Count != 0)
            {
                BackgroundTile[] tiles = field.Background.ToArray();
                foreach ((int index, var replacement) in layers)
                {
                    BackgroundTile original = tiles[index];
                    BackgroundTile painted = original with { Image = replacement.Image, Texture = null, IndexedSource = null, PreparedColorLayer = true };
                    tiles[index] = painted;
                    if (backgrounds.TryGetValue(original, out var visibility))
                    {
                        renderedVisibility.Add(painted, visibility.Visible);
                    }
                }
                presentationTiles = Array.AsReadOnly(tiles);
            }
        }
        Dictionary<int, (int Source, int Visual)> scriptVisuals = [];
        foreach (var actor in field.ScriptActors.Where(actor => actor.VisualSourceSlot.HasValue))
        {
            int source = actor.VisualSourceSlot!.Value;
            if ((uint)source >= field.Models.Count)
            {
                throw new InvalidDataException($"Actor '{actor.Name}' has no gameplay model {source}.");
            }
            byte[] geometry = assets.Resources.ReadPublishedEncoded(FieldActorVisualAsset.Key(field.Name, actor.ObjectId)) ?? throw new InvalidDataException($"Actor '{actor.Name}' is missing its published visual model.");
            byte[]? springs = assets.Resources.ReadPublishedEncoded(FieldActorVisualAsset.Key(field.Name, actor.ObjectId, true));
            scriptVisuals.Add(actor.ObjectId, (source, models.Count));
            models.Add(FieldActorVisualAsset.Bind(field.Models[source], geometry, springs));
        }
        FieldAssets next = field with { Models = Array.AsReadOnly(models.ToArray()), Background = presentationTiles };
        FieldRenderer nextRenderer = CreateFieldRenderer(next, renderWidth, renderHeight);
        modBackgrounds.Clear();
        modBackgroundVisibility.Clear();
        foreach (var pair in backgrounds)
        {
            modBackgrounds.Add(pair.Key, pair.Value);
            modBackgroundVisibility.Add(pair.Key, pair.Value.Visible);
        }
        foreach ((BackgroundTile tile, bool visible) in renderedVisibility)
        {
            modBackgroundVisibility.TryAdd(tile, visible);
        }
        modActors.Clear();
        foreach (var pair in actors)
        {
            modActors.Add(pair.Key, pair.Value);
        }
        actorVisualModels = scriptVisuals;
        presentationField = next;
        renderer = nextRenderer;
        appliedSceneMods = current;
        appliedSceneField = field;
        hasPreparedLayers = !ReferenceEquals(presentationTiles, field.Background);
        FieldSceneImports? previousImports = sceneImports;
        sceneImports = imports;
        previousImports?.Dispose();
        RevalidateDebugAnimations();
    }

    private sealed class FieldSceneImports(GameAssets assets) : IDisposable
    {
        private readonly List<IDisposable> leases = [];

        public FieldModel Load(int fieldId, int modelId)
        {
            leases.Add(assets.PinFieldModel(fieldId, modelId, out FieldModel model));
            return model;
        }

        public void Dispose()
        {
            foreach (IDisposable lease in leases)
            {
                lease.Dispose();
            }
            leases.Clear();
        }
    }

    private void RefreshMovementMod(FieldSceneMods mods)
    {
        Events.PlayerInputDirectionOffset = 0;
        foreach (OwnedFieldScenePatch owned in mods.Patches)
        {
            FieldScenePatch patch = owned.Patch;
            if (patch.FieldId != Field!.Id || !patch.FieldName.Equals(Field.Name, StringComparison.OrdinalIgnoreCase) || patch.Movement is not { } movement)
            {
                continue;
            }
            if (movement.CameraIndex is int cameraIndex && cameraIndex != Events.Scene.CameraIndex)
            {
                continue;
            }
            Events.PlayerInputDirectionOffset = unchecked((byte)(int)MathF.Round(movement.RotationDegrees * 256 / 360));
            return;
        }
    }

    private static FieldBackgroundKey Key(BackgroundTile tile) => new(tile.Layer, tile.AnimationId, tile.AnimationState);

    private bool IsActorPatchActive(FieldActorPatch patch, string package)
    {
        if (patch.When is { } background && Events.BackgroundStates.GetValueOrDefault(background.ModuleId, -1) != background.State)
        {
            return false;
        }
        if (patch.WhenVariable is not { } expected)
        {
            return true;
        }
        if (!FieldScriptVariableState.TryGetPackage(package, out string slug))
        {
            return false;
        }
        FieldScriptBinding? binding = Field?.ScriptBindings?.Bindings.FirstOrDefault(value => value.Scope == FieldScriptVariableScope.Global && value.Package == slug && value.Name == expected.Name);
        return binding is not null && FieldScriptVariableState.Read(session.State.FieldScriptGlobals, binding) == expected.EqualsValue;
    }

    private bool IsPatchedPresentation(ActorState actor) => modActors.TryGetValue(actor.ObjectId, out var mod) && IsActorPatchActive(mod.Patch, mod.Package);

    private int ScriptActorVisualModel(ActorState actor) => actorVisualModels.TryGetValue(actor.ObjectId, out var model) && actor.RenderModelId == model.Source ? model.Visual : actor.RenderModelId;

    private int PresentationModelId(ActorState actor) => IsPatchedPresentation(actor) ? modActors[actor.ObjectId].ModelId : ScriptActorVisualModel(actor);

    private int PresentationAnimationId(ActorState actor) => IsPatchedPresentation(actor) ? modActors[actor.ObjectId].Patch.AnimationId : actor.AnimationId;

    private void RevalidateDebugAnimations()
    {
        if (session.State.DebugView is not { } view || presentationField is null)
        {
            return;
        }
        Dictionary<int, DebugActorView>? actors = null;
        foreach (var pair in view.Actors)
        {
            DebugActorView debug = pair.Value;
            if (debug.AnimationId is null && debug.Frame is null && !debug.Playing)
            {
                continue;
            }
            var actor = Events.Actors.SingleOrDefault(actor => actor.ObjectId == pair.Key);
            int modelId = debug.ModelId ?? (actor is null ? -1 : PresentationModelId(actor));
            int animationId = debug.AnimationId ?? (actor is null ? -1 : PresentationAnimationId(actor));
            bool valid = (uint)modelId < presentationField.Models.Count && (uint)animationId < presentationField.Models[modelId].Animations.Count;
            int count = valid ? presentationField.GetAnimationFrameCount(modelId, animationId) : 0;
            if (!valid || debug.Frame >= count)
            {
                actors ??= new(view.Actors);
                actors[pair.Key] = debug with { AnimationId = null, Frame = null, Playing = false };
            }
        }
        if (actors is not null)
        {
            session.SetDebugView(view with { Actors = actors });
        }
    }

    private IReadOnlyDictionary<FieldBackgroundKey, bool>? SceneBackgroundVisibility()
    {
        return DecorationVisibility() ?? (inspectionBackgrounds.Count == 0 ? null : inspectionBackgrounds);
    }
}
