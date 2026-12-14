using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    internal bool CaptureEditorPicking { get; init; }
    internal SceneEventState? EditorInitialScene { get; set; }
    internal IReadOnlyList<int>? EditorInitialParty { get; set; }
    internal IReadOnlyList<(int Address, int Width, int Value)>? EditorInitialLocalMemory { get; set; }
    internal FieldEditorNamedVariable[]? EditorInitialNamedMemory { get; set; }
    internal FieldRenderer? EditorFieldRenderer => renderer;
    private DebugSceneView? editorPreviewBaseline;
    private int? editorPreviewField;

    internal FieldEditorScene InspectEditorField()
    {
        FieldAssets field = presentationField ?? Field ?? throw new InvalidOperationException("There is no running field to inspect.");
        var authored = field.ScriptActors.ToDictionary(binding => binding.ObjectId);
        FieldEditorActor[] actors = Events.Actors.Select(actor =>
        {
            ActorVisual visual = CreateVisual(actor, false);
            var binding = authored.GetValueOrDefault(actor.ObjectId);
            return new FieldEditorActor(actor.ObjectId, visual.ModelId, visual.AnimationId, visual.AnimationFrame, new(visual.X, visual.Y, visual.Z), (int)visual.Direction, actor.WalkmeshTriangle, actor.Active, visual.Visible)
            {
                Package = binding?.Package,
                Name = binding?.Name,
                DisplayName = binding?.DisplayName,
                IdleAnimation = actor.NativeBaseAnimationVersion == 1 ? actor.BaseAnimationId : null,
                WalkAnimation = actor.NativeBaseAnimationVersion == 1 ? actor.WalkAnimationId : null,
                RunAnimation = actor.NativeBaseAnimationVersion == 1 ? actor.RunAnimationId : null
            };
        }).ToArray();
        FieldEditorModel[] models = field.Models.Select((model, index) => new FieldEditorModel(index, model.Name, model.Animations.Select(animation => animation.Frames.Count).ToArray())).ToArray();
        FieldEditorTriangle[] triangles = field.Walkmesh.Triangles.Select((triangle, index) => new FieldEditorTriangle(index, Point(triangle.A), Point(triangle.B), Point(triangle.C), Events.Scene.LockedTriangles.Contains(index)) { Neighbors = [triangle.NeighborA, triangle.NeighborB, triangle.NeighborC] }).ToArray();
        FieldEditorNamedVariable[]? named = field.ScriptBindings?.Bindings.Select(binding => new FieldEditorNamedVariable(binding.Package, binding.Name, Events.ReadEditorNamedVariable(binding), binding.Scope == FieldScriptVariableScope.Field)).ToArray();
        return new(field.Id, field.Name, Events.Frame, actors, models, triangles, named)
        {
            LeaderObjectId = NativeFieldPartyBinding.ResolveActor(Events.Scene, Events.Actors, 0)?.ObjectId,
            Decorations = ReadEditorDecorations()
        };

        static FieldEditorPoint Point(Vector3 value) => new(value.X, value.Y, value.Z);
    }

    internal void ApplyEditorPreview(FieldEditorActorPreview preview)
    {
        FieldAssets field = presentationField ?? Field ?? throw new InvalidOperationException("There is no running field to preview.");
        ActorState actor = Events.Actors.SingleOrDefault(value => value.ObjectId == preview.ObjectId) ?? throw new ArgumentException("The selected actor is no longer in this field.");
        DebugSceneView current = session.State.DebugView ?? new(field.Id);
        DebugActorView previous = current.Actors.GetValueOrDefault(actor.ObjectId) ?? new();
        DebugActorView next = previous with
        {
            X = preview.X ?? previous.X,
            Y = preview.Y ?? previous.Y,
            Z = preview.Z ?? previous.Z,
            AnimationId = preview.AnimationId ?? (preview.ModelId is not null ? 0 : previous.AnimationId),
            Frame = preview.Frame ?? (preview.ModelId is not null || preview.AnimationId is not null ? 0 : previous.Frame),
            ModelId = preview.ModelId ?? previous.ModelId,
            Direction = preview.Direction ?? previous.Direction,
            Visible = preview.Visible ?? previous.Visible,
            Playing = preview.Playing ?? previous.Playing
        };
        if (next.ModelId is not null || next.AnimationId is not null || next.Frame is not null || next.Playing)
        {
            int model = next.ModelId ?? PresentationModelId(actor);
            int animation = next.AnimationId ?? PresentationAnimationId(actor);
            int count = field.GetAnimationFrameCount(model, animation);
            if (next.Frame >= count)
            {
                throw new ArgumentException("The selected animation frame is outside the clip.");
            }
        }
        var actors = new Dictionary<int, DebugActorView>(current.Actors) { [actor.ObjectId] = next };
        if (editorPreviewField != field.Id)
        {
            editorPreviewBaseline = session.State.DebugView;
        }
        session.SetDebugView(current with { Actors = actors });
        editorPreviewField = field.Id;
        ResetFieldPresentation();
    }

    internal void ClearEditorPreview()
    {
        if (editorPreviewField is null)
        {
            return;
        }
        if (editorPreviewField == Field?.Id)
        {
            session.SetDebugView(editorPreviewBaseline);
            ResetFieldPresentation();
        }
        editorPreviewBaseline = null;
        editorPreviewField = null;
    }
}
