using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using PixelBounds = Memoria.FF8.Runtime.PixelBounds;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

/// <summary>Submits an FFIX field camera, its sprite atlas and animated skins to the host triangle backend.</summary>
public sealed partial class Ff9FieldRenderer(Ff9Resources resources)
{
    private const float ViewWidth = 320;
    private const float ViewHeight = 224;
    public PixelBounds ContentBounds { get; private set; }
    private readonly Ff9ModelTextures textures = new(resources);
    private readonly Dictionary<int, Vector3> positions = [];
    private readonly HashSet<int> moving = [];
    private FieldResources? loaded;
    private PixelImage? atlas;
    private TriangleSampler atlasSampler;
    private int previousFrame = -1;

    public Vector2? PromptAnchor(Ff9Session session, int width, int height)
    {
        return ActorAnchor(session, session.Machine.ControlId, width, height);
    }

    public Vector2? ActorAnchor(Ff9Session session, int speaker, int width, int height, Vector3? dialogOffset = null)
    {
        FieldState state = session.State;
        if (session.Field.Background is not { } scene || !state.Actors.TryGetValue(speaker, out FieldActor? actor) || actor.Model < 0 || (actor.Flags & 1) == 0)
        {
            return null;
        }
        float eye = actor.EyeHeight > 0 ? actor.EyeHeight : state.AimHeight;
        Vector3 offset = dialogOffset is { } adjustment
            ? adjustment + Vector3.UnitY * (MathF.Floor(-eye * actor.Scale.Y / 64) + 50)
            : -Vector3.UnitY * eye;
        return Project(session, scene, actor.Position + offset, width, height);
    }

    public Vector2? PlayerPosition(Ff9Session session, int width, int height)
    {
        FieldState state = session.State;
        if (session.Field.Background is not { } scene || !state.Actors.TryGetValue(250, out FieldActor? actor))
        {
            return null;
        }
        return Project(session, scene, actor.Position, width, height);
    }

    private Vector2? Project(Ff9Session session, FieldBackground background, Vector3 position, int width, int height)
    {
        View view = displayedMovie is { } movie && session.State.Movie is { Playing: true, Ended: false } active && ReferenceEquals(movie.Source, active)
            ? movie.Fit(width, height)
            : FieldView(background.Cameras[session.State.Camera], session.State, session.CurrentView(), width, height);
        if (!view.Camera.TryProject(position, out Vector3 projected))
        {
            return null;
        }
        return view.Screen(new Vector2(projected.X, projected.Y));
    }

    private static View FieldView(FieldCamera camera, FieldState state, FieldCameraView viewport, int width, int height)
    {
        float scale = Math.Min(width / ViewWidth, height / ViewHeight);
        Vector2 output = new(width * 0.5f, height * 0.5f);
        if (width <= ViewWidth * scale)
        {
            return new View(camera, viewport.Center, output, scale);
        }

        // IX stores the limits of the native camera centre. Include the two half screens
        // it can see, respecting scripted viewport changes and the actual image edges.
        CameraBounds bounds = state.Viewports.GetValueOrDefault(state.Camera, new CameraBounds(camera.MinX, camera.MaxX, camera.MinY, camera.MaxY));
        float left = Math.Max(0, bounds.MinX - ViewWidth / 2);
        float right = Math.Min(camera.Width, bounds.MaxX + ViewWidth / 2);
        if (right <= left)
        {
            return new View(camera, viewport.Center, output, scale);
        }
        FieldViewport placement = FieldViewport.Place(width, output.X + (left - viewport.Center.X) * scale, (right - left) * scale);
        Vector2 center = viewport.Center - new Vector2(placement.Shift / scale, 0);
        return new View(camera, center, output, scale) { HalfSize = new Vector2((placement.Right - placement.Left) * 0.5f, output.Y) };
    }

    public void Draw(ITriangleRenderer target, Ff9Session session, int width = 640, int height = 448)
    {
        ValidateSize(width, height);
        target.Begin(width, height, new Vector4(session.State.ClearColor / 255, 1));
        try
        {
            DrawScene(target, session, width, height);
        }
        finally
        {
            target.End();
        }
    }

    public void DrawScene(ITriangleRenderer target, Ff9Session session, int width = 640, int height = 448)
    {
        DrawScene(target, session.Field, session.State, session.CurrentView(), width, height);
    }

    public void DrawScene(ITriangleRenderer target, FieldResources field, FieldState state, FieldCameraView viewport, int width = 640, int height = 448)
    {
        ValidateSize(width, height);
        if (!ReferenceEquals(field, loaded))
        {
            LoadField(field);
        }

        displayedMovie = null;
        if (field.Background is not { } scene || atlas == null)
        {
            return;
        }

        if ((uint)state.Camera >= scene.Cameras.Count)
        {
            throw new InvalidDataException($"Missing camera {state.Camera} on field {state.Map}.");
        }

        TrackMovement(state);
        FieldCamera camera = scene.Cameras[state.Camera];
        View view = FieldView(camera, state, viewport, width, height);
        ContentBounds = FieldViewport.Pixels(view.Clip);
        PrepareTiles(scene, state, viewport.Focus, view);
        DrawLayers(target, state, scene, view);
        DrawBorders(target, view);
        DrawRain(target, state, view);
        Ff9ScreenFilter.Draw(target, state.Fade, state.Frame, view.OutputCenter - view.HalfSize, view.HalfSize * 2);
    }

    private static void ValidateSize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
    }

    /// <summary>Release the previous scene's atlas and actor resources, including during travel on the world map.</summary>
    public void Unload()
    {
        if (loaded == null)
        {
            return;
        }
        loaded = null;
        atlas = null;
        lighting = new FieldLighting();
        poses.Clear();
        guests.Clear();
        shadows.Clear();
        tiles.Clear();
        borders.Clear();
        textures.Clear();
        positions.Clear();
        moving.Clear();
        previousFrame = -1;
        effectMap = null;
        effectTextures = null;
        pages.Clear();
        ReleaseMovie();
    }

    private void LoadField(FieldResources field)
    {
        Unload();
        PixelImage? next = null;
        if (field.Background is { } scene && field.BackgroundId is { } id)
        {
            UnityTexture2D texture = resources.ReadAtlas(id);
            next = UnityTextureCache.Decode(texture);
            atlasSampler = texture.Sampler();
            tileSize = resources.FieldTileSize(id);
            PrepareAtlas(scene, next);
        }

        atlas = next;
        lighting = resources.ReadLighting(field);
        loaded = field;
    }

    private void TrackMovement(FieldState state)
    {
        if (previousFrame == state.Frame)
        {
            return;
        }

        moving.Clear();
        foreach ((int id, FieldActor actor) in state.Actors)
        {
            if (previousFrame < state.Frame && positions.TryGetValue(id, out Vector3 last) && last != actor.Position)
            {
                moving.Add(id);
            }

            positions[id] = actor.Position;
        }

        previousFrame = state.Frame;
    }

    private static Vector4 Shade(int[]? components)
    {
        return components is [int r, int g, int b] ? new Vector4(r / 128f, g / 128f, b / 128f, 1) : Vector4.One;
    }

    private static float Depth(float value)
    {
        return Math.Clamp(0.5f + value / 65536, 0, 1);
    }

    private readonly record struct View(FieldCamera Camera, Vector2 Center, Vector2 OutputCenter, float Scale)
    {
        public Vector2 HalfSize { get; init; } = new(ViewWidth * Scale * 0.5f, ViewHeight * Scale * 0.5f);
        public Vector4 Clip => new(OutputCenter - HalfSize, OutputCenter.X + HalfSize.X, OutputCenter.Y + HalfSize.Y);
        public Vector2 Principal => Screen(new Vector2(Camera.Width * 0.5f + Camera.CenterX, Camera.Height * 0.5f + Camera.CenterY));

        public Vector2 Screen(Vector2 logical)
        {
            return OutputCenter + (logical - Center) * Scale;
        }
    }
}
