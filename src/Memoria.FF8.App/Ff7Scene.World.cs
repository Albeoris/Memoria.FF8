using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7WorldRuntime? worldPresentationOwner;
    private Ff7WorldResources? worldModelResources;
    private Ff7WorldPresentation? worldPresentation;
    private readonly Ff7WorldRenderInterpolation worldInterpolation = new();
    private readonly CommittedPresentationHistory<(Ff7WorldRuntime Owner, long Tick, long RestoreEpoch, long CameraEpoch), Ff7WorldRenderFrame> worldHistory = new(
        (first, second) => first == second,
        (first, second) => ReferenceEquals(first.Owner, second.Owner) && first.RestoreEpoch == second.RestoreEpoch && first.CameraEpoch == second.CameraEpoch && second.Tick == first.Tick + 1,
        Ff7WorldRenderInterpolation.Continuous);

    private static (Ff7WorldRuntime Owner, long Tick, long RestoreEpoch, long CameraEpoch) WorldHistoryState(Ff7WorldRuntime world)
    {
        return (world, world.PresentationTick, world.PresentationRestoreEpoch, world.PresentationCameraEpoch);
    }

    private void CommitWorldPresentation(Ff7WorldRuntime world)
    {
        worldHistory.Commit(WorldHistoryState(world), () => WorldRenderFrame(world.CapturePresentation()));
    }

    private void ResetWorldPresentation()
    {
        worldPresentationOwner = null;
        worldModelResources = null;
        worldPresentation = null;
        worldHistory.Reset();
        worldInterpolation.Reset();
    }

    internal static Ff7WorldRenderFrame WorldRenderFrame(Ff7WorldProcess state, int? resourceArea = null)
    {
        return WorldRenderFrame(Ff7WorldPresentationSample.FromProcess(state, resourceArea));
    }

    internal static Ff7WorldRenderFrame WorldRenderFrame(Ff7WorldPresentationSample state)
    {
        Ff7WorldCameraState camera = state.Camera;
        return new(state.ControlledModel, state.Initialized, state.MainState, state.ViewMode, state.RadarMode, state.WorldMapState, state.Counter, state.CloudPhase,
            new(camera.Heading, camera.Pitch, camera.Distance, camera.GroundHeight, camera.Roll, camera.Focal),
            [.. state.Models.Select(entity => new Ff7WorldVisual(entity.Model, entity.Position, entity.Direction, entity.Animation, entity.Frame, entity.Flags)
            {
                GroundHeight = entity.GroundHeight,
                Terrain = entity.Terrain,
                NativeAnimation = entity.NativeAnimation,
                Elevation = entity.Elevation,
                RiderModel = entity.RiderModel,
                PresentationEpoch = entity.PositionEpoch,
                PresentationAnimationEpoch = entity.AnimationEpoch,
                TiltX = entity.Tilt.X,
                TiltY = entity.Tilt.Y,
                TiltZ = entity.Tilt.Z
            })], state.SkyZones)
        {
            BridgeDeformation = state.BridgeDeformation,
            ResourceArea = state.ResourceArea,
            ChocoboTint = state.ChocoboTint,
            MeteorVisible = state.MeteorVisible,
            MarshSegments = [.. state.MarshSegments.Select(segment => new Ff7WorldMarshSegment(segment.Index, segment.Position, segment.Direction))],
            SnowLayers = [.. state.SnowLayers.Select(layer => new Ff7WorldSnowLayer(layer.Layer, layer.DisplayedBrightness, layer.DisplayedU, layer.DisplayedV))],
            HighwindPropellerFrame = state.HighwindPropellerFrame,
            Effects = [.. state.Effects.Select(particle => new Ff7WorldEffectVisual(particle.Id, particle.Position, particle.Sprite, particle.Angle, particle.GroundAligned, particle.Width, particle.Height, particle.Color))],
            CurvatureThreshold = state.CurvatureThreshold,
            HeightSmoothVelocity = state.HeightSmoothVelocity,
            ApproachBubble = state.ApproachBubble is { } bubble ? new(new(bubble.X, bubble.Y, bubble.Z), bubble.Age) : null,
            SubmarineTint = state.SubmarineTint,
            ShakeX = state.ShakeX,
            ShakeY = state.ShakeY
        };
    }

    private void RenderWorld(Ff7WorldRuntime world, Rectangle bounds)
    {
        Ff7WorldResources models = world.ModelResources;
        if (!ReferenceEquals(worldPresentationOwner, world) || !ReferenceEquals(worldModelResources, models))
        {
            worldPresentation = new(installation, models, FieldAppearance);
            worldModelResources = models;
            worldPresentationOwner = world;
        }
        float fraction = PresentationFraction(PresentationPreferences.WorldFps);
        var (previous, current) = worldHistory.Sample(WorldHistoryState(world), fraction, () => WorldRenderFrame(world.CapturePresentation()));
        Ff7WorldRenderFrame frame = worldInterpolation.Sample(previous, current, fraction);
        worldPresentation!.Render(triangles, bounds.Width, bounds.Height, frame);
    }
}

internal sealed class Ff7WorldRenderInterpolation
{
    private Ff7WorldRenderFrame? endpoint;
    private readonly Dictionary<int, Ff7WorldVisual> modelsById = [];
    private readonly Dictionary<long, Ff7WorldEffectVisual> effectsById = [];
    private readonly Dictionary<int, Ff7WorldMarshSegment> segmentsById = [];
    private readonly Dictionary<int, Ff7WorldSnowLayer> snowById = [];

    public void Reset()
    {
        endpoint = null;
        modelsById.Clear();
        effectsById.Clear();
        segmentsById.Clear();
        snowById.Clear();
    }

    private void Prepare(Ff7WorldRenderFrame previous)
    {
        if (ReferenceEquals(previous, endpoint))
        {
            return;
        }
        Reset();
        Index(previous.Models, modelsById, static model => model.Model);
        Index(previous.Effects, effectsById, static effect => effect.Id);
        Index(previous.MarshSegments, segmentsById, static segment => segment.Index);
        Index(previous.SnowLayers, snowById, static layer => layer.Layer);
        endpoint = previous;
    }

    private static void Index<TId, TRow>(IReadOnlyList<TRow> rows, Dictionary<TId, TRow> index, Func<TRow, TId> id) where TId : notnull
    {
        for (int position = 0; position < rows.Count; position++)
        {
            TRow row = rows[position];
            index.Add(id(row), row);
        }
    }

    private static IReadOnlyList<TRow> SampleRows<TId, TRow>(IReadOnlyList<TRow> current, Dictionary<TId, TRow> previous, Func<TRow, TId> id, Func<TRow, TRow, float, TRow> sample, float fraction) where TId : notnull
    {
        if (current.Count == 0 || previous.Count == 0)
        {
            return current;
        }
        TRow[] output = new TRow[current.Count];
        for (int position = 0; position < output.Length; position++)
        {
            TRow row = current[position];
            output[position] = previous.TryGetValue(id(row), out TRow? before) ? sample(before, row, fraction) : row;
        }
        return output;
    }

    public static bool Continuous(Ff7WorldRenderFrame previous, Ff7WorldRenderFrame current)
    {
        return previous.Initialized && current.Initialized && previous.ControlledModel == current.ControlledModel && previous.ViewMode == current.ViewMode && previous.WorldMapState == current.WorldMapState && previous.ResourceArea == current.ResourceArea && previous.Models.SingleOrDefault(model => model.Model == previous.ControlledModel) is { } before && current.Models.SingleOrDefault(model => model.Model == current.ControlledModel) is { } after && Compatible(before, after);
    }

    public static Ff7WorldRenderFrame Interpolate(Ff7WorldRenderFrame previous, Ff7WorldRenderFrame current, float fraction)
    {
        return new Ff7WorldRenderInterpolation().Sample(previous, current, fraction);
    }

    public Ff7WorldRenderFrame Sample(Ff7WorldRenderFrame? previous, Ff7WorldRenderFrame current, float fraction)
    {
        if (!float.IsFinite(fraction))
        {
            throw new ArgumentOutOfRangeException(nameof(fraction));
        }
        fraction = Math.Clamp(fraction, 0, 1);
        if (previous is null || fraction == 1)
        {
            return current;
        }
        Prepare(previous);
        IReadOnlyList<Ff7WorldVisual> models = SampleRows(current.Models, modelsById, static model => model.Model, static (old, model, alpha) => Compatible(old, model) ? InterpolateModel(old, model, alpha) : model, fraction);
        Ff7WorldCameraView first = previous.Camera;
        Ff7WorldCameraView second = current.Camera;
        Ff7WorldCameraView camera = new(
            InterpolateAngle(first.Heading, second.Heading, fraction),
            Lerp(first.Pitch, second.Pitch, fraction),
            Lerp(first.Distance, second.Distance, fraction),
            Lerp(first.GroundHeight, second.GroundHeight, fraction),
            InterpolateAngle(first.Roll, second.Roll, fraction),
            Lerp(first.Focal, second.Focal, fraction));
        IReadOnlyList<Ff7WorldEffectVisual> effects = SampleRows(current.Effects, effectsById, static effect => effect.Id, static (old, effect, alpha) => old.GroundAligned == effect.GroundAligned ? effect with { Position = System.Numerics.Vector3.Lerp(old.Position, effect.Position, alpha), Angle = InterpolateAngle(old.Angle, effect.Angle, alpha), Color = System.Numerics.Vector4.Lerp(old.Color, effect.Color, alpha), Width = old.Sprite == effect.Sprite ? old.Width + (effect.Width - old.Width) * alpha : effect.Width, Height = old.Sprite == effect.Sprite ? old.Height + (effect.Height - old.Height) * alpha : effect.Height } : effect, fraction);
        IReadOnlyList<Ff7WorldMarshSegment> segments = SampleRows(current.MarshSegments, segmentsById, static segment => segment.Index, static (old, segment, alpha) => segment with { Position = System.Numerics.Vector3.Lerp(old.Position, segment.Position, alpha), Direction = InterpolateTilt(old.Direction, segment.Direction, alpha) }, fraction);
        IReadOnlyList<Ff7WorldSnowLayer> layers = SampleRows(current.SnowLayers, snowById, static layer => layer.Layer, static (old, layer, alpha) => layer with { Brightness = old.Brightness + (layer.Brightness - old.Brightness) * alpha, U = InterpolateWrapping(old.U, layer.U, 256, alpha), V = InterpolateWrapping(old.V, layer.V, 256, alpha) }, fraction);
        Memoria.FF7.Resources.Ff7WorldBridgeDeformation? bridge = current.BridgeDeformation is { } after && previous.BridgeDeformation is { } before && before.Index == after.Index ? after with { Tilt = Lerp(before.Tilt, after.Tilt, fraction) } : current.BridgeDeformation;
        return current with { Camera = camera, Models = models, Effects = effects, MarshSegments = segments, SnowLayers = layers, BridgeDeformation = bridge, CloudPhase = InterpolatePeriodic(previous.CloudPhase, current.CloudPhase, 256, fraction), ShakeX = Lerp(previous.ShakeX, current.ShakeX, fraction), ShakeY = Lerp(previous.ShakeY, current.ShakeY, fraction), CurvatureThreshold = Lerp(previous.CurvatureThreshold, current.CurvatureThreshold, fraction), HighwindPropellerBlend = new(previous.HighwindPropellerFrame, current.HighwindPropellerFrame, fraction) };
    }

    private static bool Compatible(Ff7WorldVisual previous, Ff7WorldVisual current)
    {
        const int VisibilityFlags = 2 | 8;
        return previous.PresentationEpoch == current.PresentationEpoch && previous.RiderModel == current.RiderModel && (previous.Flags & VisibilityFlags) == (current.Flags & VisibilityFlags);
    }

    private static Ff7WorldVisual InterpolateModel(Ff7WorldVisual previous, Ff7WorldVisual current, float fraction)
    {
        return current with
        {
            Position = new System.Numerics.Vector3(
                Ff7WorldRuntime.InterpolateWorldCoordinate((int)previous.Position.X, (int)current.Position.X, 0x48000, fraction),
                previous.Position.Y + (current.Position.Y - previous.Position.Y) * fraction,
                Ff7WorldRuntime.InterpolateWorldCoordinate((int)previous.Position.Z, (int)current.Position.Z, 0x38000, fraction)),
            Direction = InterpolateAngle(previous.Direction, current.Direction, fraction),
            TiltX = current.Model == 6 ? InterpolateTilt(previous.TiltX, current.TiltX, fraction) : previous.TiltX + (current.TiltX - previous.TiltX) * fraction,
            TiltY = InterpolateTilt(previous.TiltY, current.TiltY, fraction),
            TiltZ = InterpolateTilt(previous.TiltZ, current.TiltZ, fraction),
            Elevation = Lerp(previous.Elevation, current.Elevation, fraction),
            GroundHeight = previous.GroundHeight is int before && current.GroundHeight is int after ? Lerp(before, after, fraction) : current.GroundHeight,
            AnimationBlend = previous.Animation == current.Animation && previous.PresentationAnimationEpoch == current.PresentationAnimationEpoch ? new(previous.Frame, current.Frame, fraction) : null
        };
    }

    private static int Lerp(int previous, int current, float fraction)
    {
        return (int)MathF.Round(previous + (current - previous) * fraction);
    }

    private static float InterpolateTilt(float previous, float current, float fraction)
    {
        return InterpolateWrapping(previous, current, 4096, fraction);
    }

    private static float InterpolateWrapping(float previous, float current, float period, float fraction)
    {
        float difference = (current - previous) % period;
        if (difference > period / 2)
        {
            difference -= period;
        }
        else if (difference < -period / 2)
        {
            difference += period;
        }
        return previous + difference * fraction;
    }

    private static int InterpolateAngle(int previous, int current, float fraction)
    {
        int difference = current - previous;
        if (difference > 2048)
        {
            difference -= 4096;
        }
        else if (difference < -2048)
        {
            difference += 4096;
        }
        return Lerp(previous, previous + difference, fraction) & 4095;
    }

    private static int InterpolatePeriodic(int previous, int current, int period, float fraction)
    {
        int difference = (current - previous) % period;
        if (difference > period / 2)
        {
            difference -= period;
        }
        else if (difference < -period / 2)
        {
            difference += period;
        }
        int value = Lerp(previous, previous + difference, fraction) % period;
        return value < 0 ? value + period : value;
    }
}
