using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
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
    private const float AimHeight = 324;
    private readonly Dictionary<int, UnityModel> models = [];
    private readonly Dictionary<int, UnityAnimationClip> clips = [];
    private readonly Dictionary<UnityTexture2D, PixelImage> textures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, Vector3> positions = [];
    private readonly HashSet<int> moving = [];
    private FieldResources? loaded;
    private PixelImage? atlas;
    private int previousFrame = -1;

    public void Draw(ITriangleRenderer target, Ff9Session session, int width = 640, int height = 448)
    {
        ValidateSize(width, height);
        target.Begin(width, height, new Vector4(0, 0, 0, 1));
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
        ValidateSize(width, height);
        if (!ReferenceEquals(session.Field, loaded))
        {
            LoadField(session.Field);
        }

        if (session.Field.Background is not { } scene || atlas == null)
        {
            return;
        }

        FieldState state = session.State;
        if ((uint)state.Camera >= scene.Cameras.Count)
        {
            throw new InvalidDataException($"Missing camera {state.Camera} on field {state.Map}.");
        }

        TrackMovement(state);
        FieldCamera camera = scene.Cameras[state.Camera];
        Vector2 focus = new((camera.MinX + camera.MaxX) * 0.5f, (camera.MinY + camera.MaxY) * 0.5f);
        if (state.Actors.TryGetValue(session.Machine.ControlId, out FieldActor? player) && player.Model >= 0 && camera.TryProject(player.Position - Vector3.UnitY * AimHeight, out Vector3 projected))
        {
            focus = new Vector2(projected.X, projected.Y);
        }

        Vector2 center = Vector2.Clamp(focus, new Vector2(camera.MinX, camera.MinY), new Vector2(camera.MaxX, camera.MaxY));
        float scale = Math.Min(width / ViewWidth, height / ViewHeight);
        View view = new(camera, center, new Vector2(width * 0.5f, height * 0.5f), scale);
        PrepareTiles(scene, state, focus, view);
        DrawTiles(target, view, atlas, transparent: false);
        DrawActors(target, state, scene, view);
        DrawTiles(target, view, atlas, transparent: true);
        DrawBorders(target, view);
    }

    private static void ValidateSize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
    }

    private void LoadField(FieldResources field)
    {
        PixelImage? next = null;
        if (field.Background is { } scene && field.BackgroundId is { } id)
        {
            next = Decode(resources.ReadAtlas(id));
            PrepareAtlas(scene, next);
        }

        atlas = next;
        loaded = field;
        models.Clear();
        textures.Clear();
        clips.Clear();
        positions.Clear();
        moving.Clear();
        previousFrame = -1;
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

    private static PixelImage Decode(UnityTexture2D image)
    {
        Rgba32[] pixels = MemoryMarshal.Cast<byte, Rgba32>(image.DecodeRgba32().AsSpan()).ToArray();
        return new PixelImage(image.Width, image.Height, pixels);
    }

    private static Vector4 Shade(int[]? components)
    {
        return components is [int r, int g, int b] ? new Vector4(r / 128f, g / 128f, b / 128f, 1) : Vector4.One;
    }

    private static float Depth(float value)
    {
        return Math.Clamp(value / 65536, 0, 1);
    }

    private readonly record struct View(FieldCamera Camera, Vector2 Center, Vector2 OutputCenter, float Scale)
    {
        public Vector2 HalfSize => new(ViewWidth * Scale * 0.5f, ViewHeight * Scale * 0.5f);
        public Vector4 Clip => new(OutputCenter - HalfSize, OutputCenter.X + HalfSize.X, OutputCenter.Y + HalfSize.Y);
        public Vector2 Principal => Screen(new Vector2(Camera.Width * 0.5f + Camera.CenterX, Camera.Height * 0.5f + Camera.CenterY));

        public Vector2 Screen(Vector2 logical)
        {
            return OutputCenter + (logical - Center) * Scale;
        }
    }
}
