using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

/// <summary>Projects the installed world surfaces and animated actors into the shared perspective triangle renderer.</summary>
public sealed class Ff9WorldRenderer(Ff9Resources resources)
{
    private readonly UnityTextureCache textures = new();
    private readonly Dictionary<int, UnityModel> models = [];
    private readonly Dictionary<int, UnityAnimationClip> clips = [];
    private WorldResources? loaded;
    private CameraSpaceVertex[] vertices = [];

    public void Draw(ITriangleRenderer target, Ff9Session session, int width = 640, int height = 448)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        target.Begin(width, height, new Vector4(Horizon(session), 1));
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
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        WorldResources world = session.World ?? throw new InvalidOperationException("The selected map has no world geometry.");
        if (!ReferenceEquals(world, loaded))
        {
            textures.Clear();
            models.Clear();
            clips.Clear();
            loaded = world;
        }

        if (session.Machine.ControlId == 0)
        {
            return;
        }
        FieldActor player = session.State.Actors[session.Machine.ControlId];
        Vector3 focus = WorldPosition(player);
        View view = new(focus, width, height, Horizon(session));
        DrawTerrain(target, world, session.State.Frame, view);
        DrawActors(target, session, view);
    }

    private static Vector3 Horizon(Ff9Session session)
    {
        return session.Progress.World?.Scenario is < 5990 or > 11090 ? new Vector3(0.75f, 0.79f, 0.83f) : new Vector3(0.56f, 0.74f, 0.90f);
    }

    private static Vector3 WorldPosition(FieldActor actor)
    {
        return new Vector3(actor.Position.X, -actor.Position.Y, actor.Position.Z) / WorldGrid.FixedPointScale;
    }

    private void DrawTerrain(ITriangleRenderer target, WorldResources world, int frame, View view)
    {
        int first = (int)MathF.Floor((view.Eye.X - view.Radius) / WorldGrid.BlockSize);
        int last = (int)MathF.Floor((view.Eye.X + view.Radius) / WorldGrid.BlockSize);
        int top = (int)MathF.Floor((-view.Eye.Z - view.Radius) / WorldGrid.BlockSize);
        int bottom = (int)MathF.Floor(-view.Eye.Z / WorldGrid.BlockSize);
        for (int row = top; row <= bottom; row++)
        {
            for (int column = first; column <= last; column++)
            {
                Vector3 origin = new(column * WorldGrid.BlockSize, 0, -row * WorldGrid.BlockSize);
                float forward = origin.Z - view.Eye.Z;
                float side = MathF.Abs(origin.X + WorldGrid.BlockSize * 0.5f - view.Eye.X);
                if (side > WorldGrid.BlockSize * 0.5f + (forward + WorldGrid.BlockSize) * view.Width / (2 * view.Focal))
                {
                    continue;
                }

                WorldBlock block = world.Block(Wrap(column, WorldGrid.Columns), Wrap(row, WorldGrid.Rows));
                Matrix4x4 matrix = Matrix4x4.CreateTranslation(origin) * view.Transform;
                foreach (WorldMesh layer in block.FirstForm)
                {
                    WorldMaterial material = world.Material(layer);
                    PixelImage texture = textures.Get(material.TextureAt(frame));
                    Submit(target, view, matrix, layer.Vertices, layer.Uvs, layer.Indices, texture, true);
                }
            }
        }

        static int Wrap(int coordinate, int size) => (coordinate % size + size) % size;
    }

    private void DrawActors(ITriangleRenderer target, Ff9Session session, View view)
    {
        foreach ((int id, FieldActor actor) in session.State.Actors)
        {
            if (actor.Model < 0 || (actor.Flags & 1) == 0)
            {
                continue;
            }

            Vector3 position = WorldPosition(actor);
            position.X -= MathF.Round((position.X - view.Eye.X) / WorldGrid.Width) * WorldGrid.Width;
            position.Z -= MathF.Round((position.Z - view.Eye.Z) / WorldGrid.Depth) * WorldGrid.Depth;
            if (Vector3.DistanceSquared(position, view.Eye) > view.Radius * view.Radius)
            {
                continue;
            }
            if (!models.TryGetValue(actor.Model, out UnityModel? model))
            {
                models.Add(actor.Model, model = resources.ReadModel(actor.Model));
            }

            bool walking = session.Machine.ControlId == id && session.Progress.World!.Moved;
            int clipId = actor.Animation.Clip >= 0 ? actor.Animation.Clip : walking && actor.Walk > 0 ? actor.Walk : actor.Idle;
            UnityAnimationClip? clip = null;
            float seconds = 0;
            if (clipId > 0)
            {
                if (!clips.TryGetValue(clipId, out clip))
                {
                    clips.Add(clipId, clip = resources.ReadAnimation(clipId));
                }
                seconds = actor.Animation.Clip >= 0 ? actor.Animation.Frame / clip.SampleRate : session.State.Frame / (float)Ff9Session.WorldTicksPerSecond;
                if (clip.DurationSeconds > 0)
                {
                    seconds %= clip.DurationSeconds;
                }
            }

            Vector3 scale = new(-actor.Scale.X, -actor.Scale.Y, actor.Scale.Z);
            float heading = (actor.Direction * 16 + actor.WalkRemainder) * MathF.Tau / 4096;
            Matrix4x4 rotation = Matrix4x4.CreateFromYawPitchRoll(heading, actor.Pitch * MathF.Tau / 256, actor.Roll * MathF.Tau / 256);
            Matrix4x4 transform = Matrix4x4.CreateScale(scale / (64 * WorldGrid.FixedPointScale)) * rotation * Matrix4x4.CreateTranslation(position) * view.Transform;
            foreach (UnityModelPart part in model.Pose(clip, seconds))
            {
                string name = model.Nodes[part.NodeIndex].Name;
                if (name.StartsWith("mesh", StringComparison.Ordinal) && int.TryParse(name.AsSpan(4), out int index) && actor.HiddenMeshes.Contains(index))
                {
                    continue;
                }
                Submit(target, view, transform, part.Vertices, part.Uvs, part.Indices, part.Texture == null ? null : textures.Get(part.Texture), false);
            }
        }
    }

    private void Submit(ITriangleRenderer target, View view, Matrix4x4 transform, Vector3[] source, Vector2[] uvs, int[] indices, PixelImage? texture, bool flipV)
    {
        if (vertices.Length < source.Length)
        {
            vertices = new CameraSpaceVertex[source.Length];
        }
        for (int i = 0; i < source.Length; i++)
        {
            Vector2 uv = uvs[i];
            if (flipV)
            {
                uv.Y = 1 - uv.Y;
            }
            vertices[i] = new CameraSpaceVertex(Vector3.Transform(source[i], transform), uv);
        }

        TriangleMaterial material = new(texture, TriangleBlend.Alpha, TriangleDepthComparison.LessEqual, true, 0.3f, TriangleSampler.LinearWrap)
        {
            FogColor = view.Horizon,
            FogStart = view.Radius * 0.35f,
            FogEnd = view.Radius
        };
        Span<CameraSpaceVertex> clipped = stackalloc CameraSpaceVertex[4];
        for (int i = 0; i < indices.Length; i += 3)
        {
            CameraSpaceVertex a = vertices[indices[i]];
            CameraSpaceVertex b = vertices[indices[i + 1]];
            CameraSpaceVertex c = vertices[indices[i + 2]];
            if (a.Position.Z >= view.Radius && b.Position.Z >= view.Radius && c.Position.Z >= view.Radius)
            {
                continue;
            }
            int count = CameraSpaceTriangleSubmission.ClipNear([a, b, c], clipped);
            for (int j = 2; j < count; j++)
            {
                TriangleVertex v0 = view.Project(clipped[0]);
                TriangleVertex v1 = view.Project(clipped[j - 1]);
                TriangleVertex v2 = view.Project(clipped[j]);
                Vector2 min = Vector2.Min(v0.Position, Vector2.Min(v1.Position, v2.Position));
                Vector2 max = Vector2.Max(v0.Position, Vector2.Max(v1.Position, v2.Position));
                if (min.X < view.Width && max.X > 0 && min.Y < view.Height && max.Y > 0)
                {
                    target.Draw(v0, v1, v2, material);
                }
            }
        }
    }

    private readonly struct View
    {
        public readonly Vector3 Eye;
        public readonly Matrix4x4 Transform;
        public readonly int Width;
        public readonly int Height;
        public readonly float Focal;
        public readonly float Radius;
        public readonly Vector3 Horizon;

        public View(Vector3 focus, int width, int height, Vector3 horizon)
        {
            Width = width;
            Height = height;
            Focal = 320f * height / 224;
            Radius = WorldGrid.BlockSize * 2.5f;
            Horizon = horizon;
            Eye = focus + new Vector3(0, 2200, -5000) / WorldGrid.FixedPointScale;
            Vector3 aim = focus + Vector3.UnitY * (1000f / WorldGrid.FixedPointScale);
            Transform = Matrix4x4.CreateLookAtLeftHanded(Eye, aim, Vector3.UnitY);
        }

        public TriangleVertex Project(CameraSpaceVertex source)
        {
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(source, Width, Height, Focal);
            return new TriangleVertex(projected.Position, 1 - projected.ReciprocalZ, projected.ReciprocalZ, source.Uv, Vector4.One);
        }
    }
}
