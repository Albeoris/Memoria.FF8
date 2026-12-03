using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed record Ff7WorldCameraView(int Heading, int Pitch, int Distance, int GroundHeight, int Roll, int Focal);
public sealed record Ff7WorldVisual(int Model, Vector3 Position, int Direction, int Animation, int Frame, int Flags)
{
    public long PresentationEpoch { get; init; }
    public long PresentationAnimationEpoch { get; init; }
    public int? GroundHeight { get; init; }
    public int Terrain { get; init; }
    public int NativeAnimation { get; init; }
    public int Elevation { get; init; }
    public int? RiderModel { get; init; }

    public Ff7FieldPoseBlend? AnimationBlend { get; init; }
    public float TiltX { get; init; }
    public float TiltY { get; init; }
    public float TiltZ { get; init; }

    public Ff7WorldVisual? CreateRider()
    {
        if (RiderModel is not int rider)
        {
            return null;
        }
        if (rider is < 0 or > 2)
        {
            throw new NotSupportedException("A mounted world rider requires its original human model descriptor.");
        }
        return this with { Model = rider, Animation = Animation == 0 ? 2 : 3, RiderModel = null };
    }
}
public sealed record Ff7WorldRenderFrame(int ControlledModel, bool Initialized, int MainState, int ViewMode, int RadarMode, int WorldMapState, uint Counter, int CloudPhase, Ff7WorldCameraView Camera, IReadOnlyList<Ff7WorldVisual> Models, IReadOnlyList<Ff7WorldSkyZone> SkyZones)
{
    public int? ResourceArea { get; init; }
    public int ChocoboTint { get; init; }
    public bool MeteorVisible { get; init; }
    public IReadOnlyList<Ff7WorldEffectVisual> Effects { get; init; } = [];
    public int HighwindPropellerFrame { get; init; }
    public Ff7FieldPoseBlend? HighwindPropellerBlend { get; init; }
    public IReadOnlyList<Ff7WorldMarshSegment> MarshSegments { get; init; } = [];
    public IReadOnlyList<Ff7WorldSnowLayer> SnowLayers { get; init; } = [];
    public Ff7WorldBridgeDeformation? BridgeDeformation { get; init; }
    public int HeightSmoothVelocity { get; init; }
    public int CurvatureThreshold { get; init; } = 5000;
    public int? SubmarineTint { get; init; }
    public Ff7WorldBubbleVisual? ApproachBubble { get; init; }
    public int ShakeX { get; init; }
    public int ShakeY { get; init; }
}

/// <summary>Composes original world resource adapters into the common triangle backend without advancing simulation.</summary>
public sealed class Ff7WorldPresentation
{
    private readonly Ff7Installation installation;
    private readonly Ff7WorldResources resources;
    private readonly IFf7ActorAppearance? appearance;
    private readonly Ff7WorldCameraProjection camera;
    private readonly Ff7WorldTerrainAdapter terrain;
    private readonly Ff7WorldTextureAnimationResources? textureCycles;
    private readonly Ff7WorldVisibility visibility;
    private readonly Ff7WorldEnvironmentResources? environment;
    private readonly Ff7WorldEnvironmentAdapter? environmentRenderer;
    private readonly Ff7WorldBridgeGeometry bridges;
    private readonly Ff7WorldFootShadowAdapter? shadows;
    private Ff7WorldApproachBubbleAdapter? approachBubbleRenderer;
    private Ff7WorldEffectsAdapter? effectsRenderer;
    private Ff7WorldMarshAdapter? marshRenderer;
    private Ff7WorldSnowAdapter? snowRenderer;
    private readonly Dictionary<(int Block, int Mesh, int Bridge), LoadedWorldMesh> meshes = [];
    private readonly Dictionary<(int Model, int? Tint, int? Area), Ff7WorldModelAdapter?> models = [];

    public Ff7WorldPresentation(Ff7Installation installation, Ff7WorldResources resources, IFf7ActorAppearance? appearance = null)
    {
        this.installation = installation;
        this.resources = resources;
        this.appearance = appearance;
        Ff7WorldPresentationData data = Ff7PcExecutableData.LoadWorldPresentation(installation, resources);
        Ff7WorldTextureResources textures = new(installation, resources);
        camera = new(data);
        visibility = new(data);
        bridges = new(Ff7PcExecutableData.LoadWorldBridges(installation), new Ff7WorldMath(data));
        terrain = new(textures, resources.World == 2);
        environment = Ff7WorldEnvironmentResources.Load(installation, resources);
        environmentRenderer = new(environment, data, resources.World == 0 ? PcTexture.Read(resources.ReadRequired("midlmap2.tex")) : null);
        if (resources.World == 0)
        {
            textureCycles = new(installation, resources, textures.Descriptors);
        }
        if (resources.World != 2)
        {
            shadows = new(environment.Shadow, new Ff7WorldMath(data));
        }
    }

    private LoadedWorldMesh ReadMesh(Ff7WorldChunkPlacement placement, Ff7WorldBridgeDefinition? bridge)
    {
        var key = (placement.BlockIndex, placement.MeshIndex, bridge?.Index ?? -1);
        if (!meshes.TryGetValue(key, out LoadedWorldMesh? mesh))
        {
            mesh = new(resources.Map.ReadMesh(placement.BlockIndex, placement.MeshIndex));
            meshes.Add(key, mesh);
        }
        return mesh;
    }

    internal float ReadFarDepth(IReadOnlyList<Ff7WorldChunkPlacement> nativeChunks, Ff7WorldView view, out int visitedVertices)
    {
        visitedVertices = 0;
        if (view.Width * 3L <= view.Height * 4L)
        {
            return 1;
        }

        // The native visibility routine selects at most a 5 by 5 grid of chunks.
        Span<float> upperBounds = stackalloc float[nativeChunks.Count];
        int first = -1;
        float highestBound = 1;
        LoadedWorldMesh? firstMesh = null;
        for (int index = 0; index < nativeChunks.Count; index++)
        {
            Ff7WorldChunkPlacement placement = nativeChunks[index];
            LoadedWorldMesh mesh = ReadDepthMesh(placement);
            float upper = mesh.UpperDepth(placement.Origin, view.NativeView);
            if (float.IsNaN(upper))
            {
                // The viewport validator rejects an invalid projection before extending.
                return upper;
            }
            upperBounds[index] = upper;
            if (upper > highestBound)
            {
                first = index;
                highestBound = upper;
                firstMesh = mesh;
            }
        }
        if (firstMesh is null)
        {
            return 1;
        }

        // A tight first sample lets nearer chunks retire against the exact depth.
        visitedVertices = firstMesh.Mesh.Vertices.Count;
        float farDepth = firstMesh.ReadFarDepth(nativeChunks[first].Origin, view.NativeView, 1);
        for (int index = 0; index < nativeChunks.Count; index++)
        {
            if (index != first && upperBounds[index] > farDepth)
            {
                Ff7WorldChunkPlacement placement = nativeChunks[index];
                LoadedWorldMesh mesh = ReadDepthMesh(placement);
                visitedVertices += mesh.Mesh.Vertices.Count;
                farDepth = mesh.ReadFarDepth(placement.Origin, view.NativeView, farDepth);
            }
        }
        return farDepth;
    }

    private LoadedWorldMesh ReadDepthMesh(Ff7WorldChunkPlacement placement)
    {
        return ReadMesh(placement, resources.World == 2 ? null : bridges.Definition(placement.ChunkX, placement.ChunkZ));
    }

    private sealed class LoadedWorldMesh(PcWorldMesh mesh)
    {
        private (Vector3 Minimum, Vector3 Maximum)? depthBounds;

        public PcWorldMesh Mesh { get; } = mesh;

        public float UpperDepth(Vector3 origin, Matrix4x4 view)
        {
            if (Mesh.Vertices.Count == 0)
            {
                return float.NegativeInfinity;
            }
            if (depthBounds is not { } bounds)
            {
                Vector3 minimum = Mesh.Vertices[0];
                Vector3 maximum = minimum;
                for (int index = 1; index < Mesh.Vertices.Count; index++)
                {
                    Vector3 vertex = Mesh.Vertices[index];
                    minimum = Vector3.Min(minimum, vertex);
                    maximum = Vector3.Max(maximum, vertex);
                }
                bounds = (minimum, maximum);
                depthBounds = bounds;
            }
            // Camera depth is monotone in each coordinate, with the sign of
            // the corresponding Z coefficient. Use exactly the same origin
            // addition and transform as for a real vertex, including rounding.
            Vector3 corner = new(view.M13 < 0 ? bounds.Minimum.X : bounds.Maximum.X,
                view.M23 < 0 ? bounds.Minimum.Y : bounds.Maximum.Y,
                view.M33 < 0 ? bounds.Minimum.Z : bounds.Maximum.Z);
            return Vector3.Transform(corner + origin, view).Z;
        }

        public float ReadFarDepth(Vector3 origin, Matrix4x4 view, float lowerBound)
        {
            float far = lowerBound;
            IReadOnlyList<Vector3> vertices = Mesh.Vertices;
            for (int index = 0; index < vertices.Count; index++)
            {
                far = MathF.Max(far, Vector3.Transform(vertices[index] + origin, view).Z);
            }
            return far;
        }
    }

    public void Render(ITriangleRenderer renderer, int width, int height, Ff7WorldRenderFrame frame)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        IWorldTerrainRenderer hardware = renderer as IWorldTerrainRenderer ?? throw new NotSupportedException("FFVII world presentation requires retained terrain rendering.");
        ArgumentNullException.ThrowIfNull(frame);
        renderer.Begin(width, height, environment?.ClearColor ?? new Vector4(0, 0, 0, 1), 0);
        try
        {
            Ff7WorldVisual? controlled = frame.Models.SingleOrDefault(model => model.Model == frame.ControlledModel);
            if (controlled is null)
            {
                if (frame.Initialized)
                {
                    throw new InvalidDataException("FFVII world presentation has no native controlled model.");
                }
                return;
            }
            Vector3 focus = controlled.Position;
            Ff7WorldCameraView nativeCamera = frame.Camera;
            Ff7WorldView view = camera.Create(focus, nativeCamera.Heading, nativeCamera.Pitch, nativeCamera.Distance, nativeCamera.GroundHeight, nativeCamera.Roll, nativeCamera.Focal, width, height, frame.ViewMode, frame.ShakeX, frame.ShakeY);
            bool underwater = resources.World == 2;
            if (resources.World == 0 && environment is not null && environmentRenderer is not null)
            {
                Ff7WorldSkyColors colors = environment.SkyColorsAt(focus, frame.SkyZones);
                environmentRenderer.DrawSky(renderer, view, focus, nativeCamera.Heading, nativeCamera.Distance, nativeCamera.GroundHeight, nativeCamera.Roll, frame.MainState >= 1, frame.CloudPhase, colors.Upper, colors.Lower, frame.MeteorVisible, frame.CurvatureThreshold);
            }
            int TextureFrame(int texture) => textureCycles?.Frame(texture, frame.Counter) ?? 0;
            int curvatureThreshold = underwater ? int.MaxValue : frame.CurvatureThreshold;
            IReadOnlyList<Ff7WorldChunkPlacement> nativeChunks = visibility.RequiredChunks((int)focus.X, (int)focus.Z, nativeCamera.Heading, frame.WorldMapState, underwater, resources.World == 3);
            float farDepth = ReadFarDepth(nativeChunks, view, out _);
            foreach (Ff7WorldChunkPlacement placement in Ff7WorldViewportChunks.Extend(nativeChunks, focus, view, farDepth, frame.WorldMapState, underwater, resources.World == 3))
            {
                Ff7WorldBridgeDefinition? bridge = underwater ? null : bridges.Definition(placement.ChunkX, placement.ChunkZ);
                PcWorldMesh mesh = ReadMesh(placement, bridge).Mesh;
                terrain.DrawRetained(hardware, mesh, placement.Origin, view, TextureFrame, curvatureThreshold, bridge, bridges.RotationAxis(bridge, frame.BridgeDeformation));
            }
            if (frame.MarshSegments.Count != 0)
            {
                marshRenderer ??= new(PcTexture.Read(resources.ReadRequired("midg.tex")), Ff7PcExecutableData.LoadWorldPresentation(installation, resources));
                marshRenderer.Draw(renderer, view, focus, nativeCamera.GroundHeight, curvatureThreshold, nativeChunks, frame.MarshSegments);
            }
            List<(Ff7WorldVisual Entity, Vector3 Position, int Curvature, Ff7WorldModelAdapter Model)> visible = [];
            foreach (Ff7WorldVisual entity in frame.Models)
            {
                if (Ff7WorldVisibility.VisiblePosition(focus, entity.Position, entity.Flags, nativeChunks) is not Vector3 position)
                {
                    continue;
                }
                int? tint = underwater && entity.Model == 13 ? frame.SubmarineTint : entity.Model == 19 ? frame.ChocoboTint : null;
                var key = (entity.Model, tint, frame.ResourceArea);
                if (!models.TryGetValue(key, out Ff7WorldModelAdapter? model))
                {
                    model = Ff7PcExecutableData.TryLoadWorldCharacterDescriptor(installation, entity.Model, out Ff7WorldCharacterDescriptor? descriptor, resources.World, tint, frame.ResourceArea) ? new(descriptor!, descriptor!.Load(resources)) : null;
                    models.Add(key, model);
                }
                if (model is null)
                {
                    continue;
                }
                int curvature = entity.Model == frame.ControlledModel ? 0 : Ff7WorldFootShadowAdapter.Curvature(position, view, nativeCamera.GroundHeight, curvatureThreshold);
                visible.Add((entity, position, curvature, model));
                shadows?.Draw(renderer, entity, position, curvature, view, nativeCamera.Roll, entity.Model == frame.ControlledModel, frame.HeightSmoothVelocity);
            }
            foreach ((Ff7WorldVisual entity, Vector3 position, int curvature, Ff7WorldModelAdapter model) in visible)
            {
                int storyCharacter = entity.Model switch { 0 => 0, 1 => 2, 2 => 8, _ => -1 };
                Vector3 bodyPosition = position + new Vector3(0, entity.Elevation - curvature, 0);
                int colorWeight = underwater && entity.Model is 17 or 18 or 26 or 27 or 28 or 30 ? Ff7WorldLighting.UnderwaterModelWeight((int)MathF.Round(Vector3.Transform(bodyPosition, view.NativeView).Z, MidpointRounding.ToEven)) : 255;
                model.DrawWorld(renderer, view, bodyPosition, entity.Direction, entity.Animation, entity.Frame, appearance, storyCharacter, entity.AnimationBlend, new(entity.TiltX, entity.TiltY, entity.TiltZ), entity.Model == 6 ? 4096 : 256, underwater, colorWeight);
                if (entity.CreateRider() is Ff7WorldVisual rider)
                {
                    var riderKey = (rider.Model, (int?)null, frame.ResourceArea);
                    if (!models.TryGetValue(riderKey, out Ff7WorldModelAdapter? riderModel))
                    {
                        Ff7WorldCharacterDescriptor descriptor = Ff7PcExecutableData.LoadWorldCharacterDescriptor(installation, rider.Model, resources.World, resourceArea: frame.ResourceArea);
                        riderModel = new(descriptor, descriptor.Load(resources));
                        models.Add(riderKey, riderModel);
                    }
                    int riderStoryCharacter = rider.Model switch { 0 => 0, 1 => 2, _ => 8 };
                    riderModel!.DrawWorld(renderer, view, bodyPosition, rider.Direction, rider.Animation, rider.Frame, appearance, riderStoryCharacter, rider.AnimationBlend, new(rider.TiltX, rider.TiltY, rider.TiltZ), underwater: underwater, nativeColorWeight: colorWeight);
                }
                if (entity.Model == 3 && frame.ResourceArea is 1 or 2 or 5 or 7)
                {
                    var propellerKey = (9, (int?)null, frame.ResourceArea);
                    if (!models.TryGetValue(propellerKey, out Ff7WorldModelAdapter? propeller))
                    {
                        Ff7WorldCharacterDescriptor descriptor = Ff7PcExecutableData.LoadWorldCharacterDescriptor(installation, 9, resources.World, resourceArea: frame.ResourceArea);
                        propeller = new(descriptor, descriptor.Load(resources));
                        models.Add(propellerKey, propeller);
                    }
                    propeller!.DrawWorld(renderer, view, bodyPosition, entity.Direction, 0, frame.HighwindPropellerFrame, animationBlend: frame.HighwindPropellerBlend, nativeTilt: new(entity.TiltX, entity.TiltY, entity.TiltZ));
                }
            }
            if (frame.ApproachBubble is { } bubble)
            {
                approachBubbleRenderer ??= new(PcTexture.Read(resources.ReadRequired("dfx.tex")));
                approachBubbleRenderer.Draw(renderer, view, focus, bubble);
            }
            if (frame.Effects.Count != 0)
            {
                effectsRenderer ??= new(PcTexture.Read(resources.ReadRequired("dfx.tex")), Ff7PcExecutableData.LoadWorldEffects(installation), Ff7PcExecutableData.LoadWorldPresentation(installation, resources));
                effectsRenderer.Draw(renderer, view, focus, nativeCamera.Roll, curvatureThreshold, frame.Effects);
            }
            if (frame.SnowLayers.Count != 0)
            {
                snowRenderer ??= new(PcTexture.Read(resources.ReadRequired("snow4.tex")), PcTexture.Read(resources.ReadRequired("snow5.tex")));
                snowRenderer.Draw(renderer, width, height, frame.SnowLayers);
            }
            if (resources.World != 3)
            {
                environmentRenderer?.DrawRadar(renderer, width, height, frame.RadarMode, frame.ViewMode, nativeCamera.Heading, frame.Counter, frame.Models.Select(entity => new Ff7WorldRadarMarker(entity.Model, (int)entity.Position.X, (int)entity.Position.Z, entity.Model == frame.ControlledModel)).ToArray(), alternateMap: resources.World == 0 && frame.ResourceArea is >= 1 and <= 8 or 10);
            }
        }
        finally
        {
            renderer.End();
        }
    }
}
