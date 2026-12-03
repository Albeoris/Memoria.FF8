using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7WorldPresentationModel(int Model, Vector3 Position, int Direction, int Animation, int Frame, int Flags)
{
    public int NativeAnimation { get; init; }
    public int GroundHeight { get; init; }
    public int Terrain { get; init; }
    public int Elevation { get; init; }
    public int? RiderModel { get; init; }
    public long PositionEpoch { get; init; }
    public long AnimationEpoch { get; init; }
    public Vector3 Tilt { get; init; }
}

public readonly record struct Ff7WorldPresentationMarshSegment(int Index, Vector3 Position, int Direction);
public readonly record struct Ff7WorldPresentationEffect(long Id, Vector3 Position, int Sprite, int Angle, bool GroundAligned, int Width, int Height, Vector4 Color);

/// <summary>Detached values consumed by one committed render sample of the original FFVII world.</summary>
public sealed record Ff7WorldPresentationSample(int ControlledModel, bool Initialized, int MainState, int ViewMode, int RadarMode, int WorldMapState, uint Counter, int CloudPhase, Ff7WorldCameraState Camera)
{
    public required ImmutableArray<Ff7WorldPresentationModel> Models { get; init; }
    public required ImmutableArray<Ff7WorldSkyZone> SkyZones { get; init; }
    public ImmutableArray<Ff7WorldPresentationEffect> Effects { get; init; } = [];
    public ImmutableArray<Ff7WorldPresentationMarshSegment> MarshSegments { get; init; } = [];
    public ImmutableArray<Ff7WorldSnowLayerState> SnowLayers { get; init; } = [];
    public Ff7WorldBridgeDeformation? BridgeDeformation { get; init; }
    public int? ResourceArea { get; init; }
    public int ChocoboTint { get; init; }
    public int? SubmarineTint { get; init; }
    public bool MeteorVisible { get; init; }
    public int HighwindPropellerFrame { get; init; }
    public int HeightSmoothVelocity { get; init; }
    public int CurvatureThreshold { get; init; }
    public Ff7WorldApproachBubble? ApproachBubble { get; init; }
    public int ShakeX { get; init; }
    public int ShakeY { get; init; }

    public static Ff7WorldPresentationSample FromProcess(Ff7WorldProcess state, int? area = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        HashSet<int> detached = state.Vm.Models.Where(model => model.Detached).Select(model => model.Model).ToHashSet();
        Ff7WorldEntity? controlled = state.Entities.SingleOrDefault(entity => entity.Model == state.ControlledModel);
        return new(state.ControlledModel, state.Initialized, state.MainState, state.ViewMode, state.RadarMode, state.WorldMapState, state.PresentationCounter, state.Sky?.CloudPhase ?? 0, state.Camera ?? new())
        {
            Models = ReadModels(state.Entities, state.Chocobo, detached.Contains),
            SkyZones = ReadSkyZones(state.Lights),
            Effects = ReadEffects(state.Effects),
            MarshSegments = ReadMarsh(state.Marsh, controlled),
            SnowLayers = ReadSnow(state.Snow),
            BridgeDeformation = state.Input?.Bridge?.Deformation,
            ResourceArea = area,
            ChocoboTint = state.ChocoboTint,
            SubmarineTint = state.SubmarineTint,
            MeteorVisible = state.MeteorVisible,
            HighwindPropellerFrame = PropellerFrame(state.Vehicle),
            HeightSmoothVelocity = state.Input?.HeightSmoothVelocity ?? 0,
            CurvatureThreshold = Curvature(state.Vehicle),
            ApproachBubble = state.ApproachBubble,
            ShakeX = state.ScreenShake?.X ?? 0,
            ShakeY = state.ScreenShake?.Y ?? 0
        };
    }

    internal static ImmutableArray<Ff7WorldPresentationModel> ReadModels(IEnumerable<Ff7WorldEntity> entities, Ff7WorldChocoboState? chocobo, Func<int, bool> isDetached)
    {
        ImmutableArray<Ff7WorldPresentationModel>.Builder result = ImmutableArray.CreateBuilder<Ff7WorldPresentationModel>();
        foreach (Ff7WorldEntity entity in entities)
        {
            if (isDetached(entity.Model) || entity.Model == chocobo?.RiderModel)
            {
                continue;
            }

            int? rider = chocobo is { } mounted && mounted.Model == entity.Model ? mounted.RiderModel : null;
            if (rider.HasValue && entity.AttachedModel is int attached && attached != rider)
            {
                throw new InvalidDataException("The mounted Chocobo and retained rider attachment disagree.");
            }
            result.Add(new(entity.Model, new(entity.X, entity.Y, entity.Z), (entity.Direction + entity.TurnOffset) & 4095, entity.PoseAnimation, entity.PoseFrame, entity.Flags)
            {
                GroundHeight = entity.GroundHeight,
                Terrain = entity.Terrain,
                NativeAnimation = entity.Animation,
                Elevation = entity.Elevation,
                RiderModel = rider,
                PositionEpoch = entity.PresentationEpoch,
                AnimationEpoch = entity.PresentationAnimationEpoch,
                Tilt = new(entity.TiltX, entity.TiltY, entity.TiltZ)
            });
        }
        return result.ToImmutable();
    }

    internal static ImmutableArray<Ff7WorldSkyZone> ReadSkyZones(IEnumerable<Ff7WorldLight> lights)
    {
        return [.. lights.Select(light => new Ff7WorldSkyZone(light.Index, light.X, light.Z, light.Enabled, light.Radius, light.Radius2, new(light.Red, light.Green, light.Blue), new(light.Red2, light.Green2, light.Blue2)))];
    }

    internal static ImmutableArray<Ff7WorldPresentationEffect> ReadEffects(Ff7WorldEffectsState? effects)
    {
        Ff7WorldEffectParticle[] particles = effects?.DisplayParticles ?? effects?.Particles ?? [];
        if (particles.Length == 0)
        {
            return [];
        }
        byte[] widths = effects!.DisplayWidths ?? effects.Widths;
        byte[] heights = effects.DisplayHeights ?? effects.Heights;
        ImmutableArray<Ff7WorldPresentationEffect>.Builder result = ImmutableArray.CreateBuilder<Ff7WorldPresentationEffect>(particles.Length);
        foreach (Ff7WorldEffectParticle particle in particles)
        {
            uint color = particle.Color;
            result.Add(new(particle.Id, new(particle.X, particle.Y, particle.Z), particle.Sprite, particle.Angle, particle.GroundAligned, widths[particle.Sprite], heights[particle.Sprite], new((color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f, (color & 255) / 255f, (color >> 24) / 255f)));
        }
        return result.MoveToImmutable();
    }

    internal static ImmutableArray<Ff7WorldPresentationMarshSegment> ReadMarsh(Ff7WorldMarsh marsh, Ff7WorldEntity? controlled)
    {
        if (!marsh.Initialized || marsh.Points is not { Length: 48 } points || controlled is not { X: >= 0x30000 and < 0x40000, Z: >= 0x1C000 and < 0x2C000 })
        {
            return [];
        }
        ImmutableArray<Ff7WorldPresentationMarshSegment>.Builder result = ImmutableArray.CreateBuilder<Ff7WorldPresentationMarshSegment>(12);
        for (int index = 0; index < 12; index++)
        {
            Ff7WorldMarshPoint point = points[(marsh.Head + 3 + index * 4) % 48];
            result.Add(new(index, new(point.X + 0x34000, unchecked((short)point.Height), point.Z + 0x20000), point.Direction & 4095));
        }
        return result.MoveToImmutable();
    }

    internal static ImmutableArray<Ff7WorldSnowLayerState> ReadSnow(Ff7WorldSnowState? snow)
    {
        return [.. (snow?.Layers ?? []).Where(layer => layer.Displayed)];
    }

    internal static int PropellerFrame(Ff7WorldVehicleState? vehicle) => vehicle?.HighwindPropellerPoseFrame ?? vehicle?.HighwindPropellerFrame ?? 0;
    internal static int Curvature(Ff7WorldVehicleState? vehicle) => 5000 - ((vehicle?.FlightProgress ?? 0) * 2500 >> 8);
}

public sealed partial class Ff7WorldRuntime
{
    public int PresentationFadeAlpha => fadeDisplayedAlpha;
    public bool PresentationWhiteFade => whiteFadeDisplayed;
    public Ff7Dialogue? PresentationDialogue => dialogue;
    public Ff7Window? PresentationWindow => window;

    public Ff7WorldPresentationSample CapturePresentation()
    {
        EnsureHealthy();
        return new(controlledModel, initialized, mainState, viewMode, radarMode, worldMapState, presentationCounter, sky?.CloudPhase ?? 0, camera)
        {
            Models = Ff7WorldPresentationSample.ReadModels(entities.Values.OrderBy(entity => entity.Model), chocobo, Machine.IsModelDetached),
            SkyZones = Ff7WorldPresentationSample.ReadSkyZones(lights.Values.OrderBy(light => light.Index)),
            Effects = Ff7WorldPresentationSample.ReadEffects(effects),
            MarshSegments = Ff7WorldPresentationSample.ReadMarsh(marsh, entities.GetValueOrDefault(controlledModel)),
            SnowLayers = Ff7WorldPresentationSample.ReadSnow(snow),
            BridgeDeformation = input.Bridge?.Deformation,
            ResourceArea = PresentationArea,
            ChocoboTint = chocoboTint,
            SubmarineTint = submarineTint,
            MeteorVisible = meteorVisible,
            HighwindPropellerFrame = Ff7WorldPresentationSample.PropellerFrame(vehicle),
            HeightSmoothVelocity = input.HeightSmoothVelocity,
            CurvatureThreshold = Ff7WorldPresentationSample.Curvature(vehicle),
            ApproachBubble = approachBubble,
            ShakeX = screenShake?.X ?? 0,
            ShakeY = screenShake?.Y ?? 0
        };
    }
}
