using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Renders editor source resources without running field callbacks or restoring a gameplay state.</summary>
internal sealed class FieldEditorLayoutPreview
{
    private readonly FieldAssets field;
    private readonly Dictionary<int, int> backgroundStates;
    private readonly FieldEditorActor[] actors;
    private readonly FieldEditorModel[] models;
    private readonly FieldEditorTriangle[] triangles;
    private readonly Dictionary<int, FieldEditorActor> actorPreviews = [];
    private readonly HashSet<int> playingActors = [];
    private FieldEditorDecorationPreview? decoration;
    private IReadOnlyDictionary<FieldBackgroundKey, bool>? decorationVisibility;

    public FieldEditorLayoutPreview(FieldAssets field)
    {
        this.field = field;
        backgroundStates = field.Background.Where(tile => tile.AnimationId != 255).GroupBy(tile => tile.AnimationId).ToDictionary(group => group.Key, group => group.First().AnimationState);
        JsmProgram program = JsmProgram.Read(field.Jsm, field.ScriptActors.Count);
        var authored = field.ScriptActors.ToDictionary(binding => binding.ObjectId);
        actors = program.NativeActorObjects.Select(ReadActor).OfType<FieldEditorActor>().ToArray();
        models = field.Models.Select((model, index) => new FieldEditorModel(index, model.Name, model.Animations.Select(animation => animation.Frames.Count).ToArray())).ToArray();
        triangles = field.Walkmesh.Triangles.Select((triangle, index) => new FieldEditorTriangle(index, new(triangle.A.X, triangle.A.Y, triangle.A.Z), new(triangle.B.X, triangle.B.Y, triangle.B.Z), new(triangle.C.X, triangle.C.Y, triangle.C.Z), false) { Neighbors = [triangle.NeighborA, triangle.NeighborB, triangle.NeighborC] }).ToArray();

        FieldEditorActor? ReadActor(int objectId)
        {
            if (CatalogPreviewPresentation.ReadActorSetup(program, objectId) is not { ModelId: int model } setup || (uint)model >= field.Models.Count || (uint)setup.Animation >= field.Models[model].Animations.Count || field.Models[model].Animations[setup.Animation].Frames.Count == 0)
            {
                return null;
            }
            var binding = authored.GetValueOrDefault(objectId);
            return new(objectId, model, setup.Animation, 0, new(setup.Position.X, setup.Position.Y, setup.Position.Z), setup.Direction, -1, true, setup.Visible)
            {
                Package = binding?.Package,
                Name = binding?.Name,
                DisplayName = binding?.DisplayName
            };
        }
    }

    public FieldRenderer? Renderer { get; private set; }
    public int FieldId => this.field.Id;
    public string FieldName => this.field.Name;

    internal static string? ReadReason(int selectedField, int currentField, SceneKind scene, TimeSpan wait, string? error)
    {
        if (error is not null)
        {
            return error;
        }
        if (scene != SceneKind.Field || currentField != selectedField)
        {
            return "The default entry leaves the selected field.";
        }
        return wait >= TimeSpan.FromSeconds(4) ? "The default entry has not produced an inspectable field frame." : null;
    }

    public byte[] Render(int width, int height)
    {
        if (Renderer is null || Renderer.OutputWidth != width || Renderer.OutputHeight != height)
        {
            Renderer = new(field, width, height) { CaptureEditorPicking = true };
        }
        IEnumerable<ActorVisual> visuals = decoration is { Isolate: true } ? [] : ReadActors().Select(actor => new ActorVisual(actor.ObjectId, actor.ModelId, actor.Position.X, actor.Position.Y, actor.Position.Z, actor.Direction, actor.AnimationId, actor.AnimationFrame, actor.Visible, PolygonColor: EventEngine.NativeFieldActorInitialPolygonColor, GroundShadowEnabled: false));
        return Renderer.Render(backgroundStates, visuals, TimeSpan.Zero, backgroundVisibility: decorationVisibility);
    }

    public FieldEditorScene Inspect()
    {
        return new(field.Id, field.Name, 0, ReadActors().ToArray(), models, triangles)
        {
            Decorations = field.Background.GroupBy(tile => (tile.Layer, tile.AnimationId, tile.AnimationState, tile.Z)).OrderBy(group => group.Key.Layer).ThenBy(group => group.Key.AnimationId).ThenBy(group => group.Key.AnimationState).ThenBy(group => group.Key.Z)
                .Select(group => new FieldEditorDecoration(group.Key.Layer, group.Key.AnimationId, group.Key.AnimationState, group.Key.Z, group.Count(), group.Any(tile => tile.Draw && (tile.AnimationId == 255 || backgroundStates.GetValueOrDefault(tile.AnimationId, -1) == tile.AnimationState)))).ToArray()
        };
    }

    public void ApplyActorPreview(FieldEditorActorPreview preview)
    {
        FieldEditorActor actor = actorPreviews.GetValueOrDefault(preview.ObjectId) ?? actors.FirstOrDefault(actor => actor.ObjectId == preview.ObjectId) ?? throw new ArgumentException("The selected actor has no placement in this field layout.");
        int model = preview.ModelId ?? actor.ModelId;
        int animation = preview.AnimationId ?? (preview.ModelId is not null ? 0 : actor.AnimationId);
        float frame = preview.Frame ?? (preview.ModelId is not null || preview.AnimationId is not null ? 0 : actor.AnimationFrame);
        if (frame < 0 || frame >= field.GetAnimationFrameCount(model, animation))
        {
            throw new ArgumentException("The selected animation frame is outside the clip.");
        }
        actorPreviews[preview.ObjectId] = actor with
        {
            ModelId = model,
            AnimationId = animation,
            AnimationFrame = frame,
            Position = new(preview.X ?? actor.Position.X, preview.Y ?? actor.Position.Y, preview.Z ?? actor.Position.Z),
            Direction = preview.Direction is float direction ? (int)direction : actor.Direction,
            Visible = preview.Visible ?? actor.Visible
        };
        if (preview.Playing == true)
        {
            playingActors.Add(preview.ObjectId);
        }
        else if (preview.Playing == false)
        {
            playingActors.Remove(preview.ObjectId);
        }
    }

    public bool AdvanceActorPreviews(TimeSpan elapsed)
    {
        foreach (int id in playingActors)
        {
            FieldEditorActor actor = actorPreviews[id];
            int count = field.GetAnimationFrameCount(actor.ModelId, actor.AnimationId);
            float frame = (float)((actor.AnimationFrame + elapsed.TotalSeconds * 30) % count);
            actorPreviews[id] = actor with { AnimationFrame = frame };
        }
        return playingActors.Count > 0;
    }

    public void ClearActorPreview()
    {
        actorPreviews.Clear();
        playingActors.Clear();
    }

    public void PreviewDecoration(FieldEditorDecorationPreview? preview)
    {
        if (preview is null)
        {
            decoration = null;
            decorationVisibility = null;
            return;
        }
        FieldBackgroundKey[] groups = field.Background.Select(tile => new FieldBackgroundKey(tile.Layer, tile.AnimationId, tile.AnimationState)).Distinct().ToArray();
        if (!groups.Any(group => group.ModuleId == preview.ModuleId && group.State == preview.State))
        {
            throw new ArgumentException("The selected module state does not occur in the loaded field.");
        }
        decoration = preview;
        decorationVisibility = groups.Where(group => preview.Isolate || group.ModuleId == preview.ModuleId).ToDictionary(group => group, group => group.ModuleId == preview.ModuleId && group.State == preview.State);
    }

    private IEnumerable<FieldEditorActor> ReadActors() => actors.Select(actor => actorPreviews.GetValueOrDefault(actor.ObjectId) ?? actor);
}
