using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class FieldActor
{
    internal Vector3? RiderOffset { get; set; }
    public bool? FrontCamera { get; set; }
    public bool CameraVisible { get; set; } = true;
    public int? RenderQueue { get; set; }
    public bool? ShortHair { get; set; }
}

public sealed partial class Ff9Session
{
    private readonly FieldActorPoses carrierPoses = new();
    private (MovieState? Source, MovieBackground? Background) movieProjection;

    /// <summary>The playing movie's camera and occluders, shared by field simulation and presentation.</summary>
    public MovieBackground? PlayingMovieBackground
    {
        get
        {
            if (State.Movie is not { Playing: true, Ended: false } movie)
            {
                movieProjection = default;
                return null;
            }
            if (!ReferenceEquals(movieProjection.Source, movie))
            {
                movieProjection = (movie, resources.ReadMovieBackground(movie.Id));
            }
            return movieProjection.Background;
        }
    }

    private bool? SelectHair(int model)
    {
        int scenario = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Machine.Globals);
        return resources.Party.Appearance.ShortHair(resources.Catalog.Geometry, model, scenario);
    }

    private void UpdateFieldVisibility(FieldBackground background, bool restoring = false)
    {
        carrierPoses.Clear();
        // The movie replaces the field projection and its ordering offset for the late visibility pass.
        FieldCamera camera = PlayingMovieBackground?.Track.CameraAt(State.Movie!.Frame) ?? background.Cameras[State.Camera];
        FieldActorDisplay profile = resources.FieldActors;
        foreach (EventObject item in Machine.Objects)
        {
            if (!State.Actors.TryGetValue(item.Id, out FieldActor? actor) || actor.Model < 0)
            {
                continue;
            }
            actor.RiderOffset = actor.AnimationLeader.HasValue ? profile.RiderOffset(State.Map, item.ScriptId) : null;
            if (restoring)
            {
                RestoreTurnPose(actor);
                if (actor.FrontCamera.HasValue)
                {
                    continue;
                }
            }

            // Renderer selection runs in the event pass. The late camera update
            // supplies the latch for the next event pass, even for hidden meshes.
            bool previous = actor.FrontCamera ?? true;
            Vector3 position = actor.Position;
            if (actor.ParentId is int parent && State.Actors.TryGetValue(parent, out FieldActor? carrier) && carrier.Model >= 0)
            {
                int frame = restoring ? State.Frame : State.Frame + 1;
                FieldActorPose pose = carrierPoses.Resolve(resources, Field, State, parent, frame);
                position = pose.Attachment(actor.ParentBone, actor.ParentOffset).Translation;
            }
            float z = Vector3.Transform(position, camera.WorldToCamera).Z;
            float depth = MathF.ScaleB(z, -background.DepthShift) + camera.DepthOffset;
            actor.FrontCamera = profile.InFront(State.Map, item.ScriptId, depth, previous);
            actor.CameraVisible = restoring ? actor.FrontCamera.Value : previous;
            if (restoring)
            {
                actor.RenderQueue ??= profile.PositionQueue(State.Map, item.Id, actor.Position) ?? profile.InitialQueue(State.Map, item.ScriptId);
            }
        }
    }
}
