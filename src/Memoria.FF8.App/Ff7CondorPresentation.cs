using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal readonly record struct Ff7CondorView(int Left, int Top, int Width, int Height, int MapLeft, int MapTop, float Scale)
{
    internal static Ff7CondorView Battlefield(Ff7CondorFrame frame) => new(0, 18, 320, 204, frame.MapX, frame.MapY, 1);
    internal static Ff7CondorView Overview => new(109, 18, 102, 204, 0, 0, 204f / 1024);
    internal static Ff7CondorView Inset(Ff7CondorFrame frame) => new(frame.CursorX - frame.MapX < 160 ? 267 : 5, 23, 48, 60, 0, 384, 48f / 512);
    internal Vector2 Project(float x, float y) => new(Left + (x - MapLeft) * Scale, Top + (y - MapTop) * Scale);

    internal Vector2 AimPoint(Ff7CondorUnitState unit, int range)
    {
        (int x, int y) = Ff7CondorProjectile.ProjectTarget(unit, range);
        return Project(x, y);
    }
}

internal sealed class Ff7CondorPresentation
{
    private readonly TriangleMaterial[] map = new TriangleMaterial[8];
    private readonly TriangleMaterial explosion;
    private readonly Dictionary<int, PcPolygonModel[]> models = [];
    private readonly Dictionary<int, PcPolygonModel> projectiles = [];

    internal Ff7CondorResources Resources { get; }

    internal Ff7CondorPresentation(Ff7Installation installation, Ff7CondorResources resources)
    {
        Resources = resources;
        using LgpArchive archive = Ff7CondorResources.Open(installation);
        explosion = new(Ff7TextureDecoder.Decode(archive.ReadTexture(Find("eft00.tex")), useColorKey: true), TriangleBlend.Alpha, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
        for (int tile = 0; tile < map.Length; tile++)
        {
            PcTexture texture = archive.ReadTexture(Find($"map{tile}.tex"));
            map[tile] = new(Ff7TextureDecoder.Decode(texture), DepthWrite: false, Sampler: TriangleSampler.PointClamp);
        }

        // Motion records index the contiguous block of meshes belonging to each unit.
        models.Add(1, Frames("aj", 25));
        models.Add(2, Frames("bi", 23));
        models.Add(3, Frames("cf", 26));
        models.Add(4, Frames("df", 13));
        models.Add(5, Frames("ds", 16));
        models.Add(6, Frames("ei", 16));
        models.Add(7, Frames("ey", 15));
        models.Add(8, Frames("fn", 19));
        models.Add(12, Frames("gn", 28));
        models.Add(13, Frames("hp", 20));
        models.Add(16, Frames("il", 16));
        models.Add(17, Frames("jb", 19));
        models.Add(18, Frames("ju", 15));
        models.Add(19, Frames("kj", 13));
        projectiles.Add(4, Model("le"));
        projectiles.Add(5, Model("la"));
        projectiles.Add(6, Model("lb"));
        projectiles.Add(7, Model("lc"));
        projectiles.Add(8, Model("ld"));
        projectiles.Add(11, Model("gi"));
        projectiles.Add(19, Model("lf"));

        LgpEntry Find(string name)
        {
            IReadOnlyList<LgpEntry> matches = archive.Find(name);
            return matches.Count == 1 ? matches[0] : throw new InvalidDataException($"The Condor archive requires a unique {name} resource.");
        }

        PcPolygonModel Model(string name)
        {
            PcPolygonModel model = PcPolygonModel.Read(archive.ReadEntry(Find(name + ".p")));
            if (model.VertexColors.Count != model.Vertices.Count || model.Groups.Count == 0 || model.Groups.Any(group => group.TexturesUsed != 0))
            {
                throw new InvalidDataException($"The Condor model {name} needs vertex-colored polygon groups.");
            }
            return model;
        }

        PcPolygonModel[] Frames(string first, int count)
        {
            int start = (first[0] - 'a') * 26 + first[1] - 'a';
            PcPolygonModel[] frames = new PcPolygonModel[count];
            for (int index = 0; index < count; index++)
            {
                int number = start + index;
                frames[index] = Model($"{(char)('a' + number / 26)}{(char)('a' + number % 26)}");
            }
            return frames;
        }
    }

    internal void Render(ITriangleRenderer renderer, Ff7CondorFrame frame, int width, int height)
    {
        Vector2 scale = new(width / 320f, height / 240f);
        Ff7CondorView battlefield = Ff7CondorView.Battlefield(frame);
        renderer.Begin(width, height, new(0.02f, 0.035f, 0.08f, 1));
        try
        {
            if (frame.Menu == Ff7CondorMenu.Overview)
            {
                DrawMap(Ff7CondorView.Overview, 1);
                return;
            }

            DrawMap(battlefield, frame.Alpha / 128f);
            if (frame.Menu == Ff7CondorMenu.Recruit)
            {
                PcPolygonModel preview = models[frame.Choices[frame.MenuSelection].Type][0];
                DrawModel(preview, battlefield.Project(frame.CursorX, frame.CursorY), frame.CursorY, 0, false);
            }
            foreach (Ff7CondorUnitState unit in frame.Allies)
            {
                DrawUnit(unit);
            }
            foreach (Ff7CondorUnitState unit in frame.Enemies)
            {
                DrawUnit(unit);
            }
            foreach (Ff7CondorProjectile missile in frame.Projectiles)
            {
                Vector2 point = battlefield.Project(missile.X + missile.FractionX / 256f, missile.Y + missile.FractionY / 256f);
                if (missile.Explosion >= 0)
                {
                    int sprite = Math.Min(7, missile.Explosion / 8);
                    Vector2 uv = new(sprite % 4 * 0.25f, sprite / 4 * 0.125f);
                    TrianglePrimitives.Quad(renderer, (point - new Vector2(32, 24)) * scale, new Vector2(64, 32) * scale, 0, Vector4.One, explosion, uv + new Vector2(0.25f, 0.125f), uv);
                }
                else
                {
                    int direction = (int)(MathF.Atan2(-missile.VelocityX, missile.VelocityY) * (4096 / MathF.Tau));
                    point.Y += missile.Elevation;
                    DrawModel(projectiles[missile.Type], point, missile.Y, direction, false);
                }
            }
            if (ShowInset(frame))
            {
                DrawMap(Ff7CondorView.Inset(frame), 0.8f);
            }
        }
        finally
        {
            renderer.End();
        }

        void DrawMap(Ff7CondorView view, float brightness)
        {
            Vector4 color = new(brightness, brightness, brightness, 1);
            Vector4 clip = new(view.Left * scale.X, view.Top * scale.Y, (view.Left + view.Width) * scale.X, (view.Top + view.Height) * scale.Y);
            for (int tile = 0; tile < map.Length; tile++)
            {
                Vector2 top = view.Project(tile % 2 * 256, tile / 2 * 256);
                float size = 256 * view.Scale;
                if (top.X + size <= view.Left || top.Y + size <= view.Top || top.X >= view.Left + view.Width || top.Y >= view.Top + view.Height)
                {
                    continue;
                }
                TriangleMaterial material = map[tile] with { ClipRectangle = clip, DepthComparison = TriangleDepthComparison.Always };
                TrianglePrimitives.Quad(renderer, top * scale, scale * size, 1, color, material, Vector2.One);
            }
        }

        void DrawUnit(Ff7CondorUnitState unit)
        {
            PcPolygonModel[] set = models[unit.Type];
            Ff7CondorMotion motion = Resources.ReadMotion(unit.Type, unit.Motion);
            long elapsed = motion.Loop || unit.MotionFrames == 0 ? frame.Tick + unit.Tint : Math.Max(0, motion.Duration - unit.MotionFrames);
            int index = motion.ModelAt(elapsed);
            if ((uint)index >= set.Length)
            {
                throw new InvalidDataException("A Condor animation pose lies outside its unit model block.");
            }
            Vector2 origin = battlefield.Project(unit.X + unit.FractionX / 256f, unit.Y + unit.FractionY / 256f);
            DrawModel(set[index], origin, unit.Y, unit.Direction, unit.Motion == 3);
            int weapon = (unit.Type, index) switch
            {
                (1, >= 7 and <= 13) or (3, >= 10 and <= 17) => index + 8,
                (2, >= 10 and <= 15) or (12, >= 8 and <= 13) => index + 7,
                _ => -1
            };
            if (weapon >= 0)
            {
                DrawModel(set[weapon], origin, unit.Y, unit.Direction, false);
            }
        }

        void DrawModel(PcPolygonModel model, Vector2 origin, int y, int direction, bool hit)
        {
            if (origin.X is < -48 or > 368 || origin.Y is < -30 or > 270)
            {
                return;
            }
            // TODO(TD-036): Match the original perspective camera and per-unit animation origins.
            Matrix4x4 rotation = Matrix4x4.CreateRotationY(direction * (MathF.Tau / 4096));
            TriangleMaterial solid = new(null);
            foreach (PcModelGroup group in model.Groups)
            {
                for (int index = group.PolygonStart; index < group.PolygonStart + group.PolygonCount; index++)
                {
                    PcModelPolygon face = model.Polygons[index];
                    renderer.Draw(Vertex(group.VertexStart + face.A), Vertex(group.VertexStart + face.B), Vertex(group.VertexStart + face.C), solid);
                }
            }

            TriangleVertex Vertex(int index)
            {
                Vector3 point = Vector3.Transform(model.Vertices[index], rotation);
                Vector2 projected = origin + new Vector2(point.X, 0.8f * point.Y - 0.6f * point.Z) * 0.6f;
                float depth = (1536 - y + 0.6f * point.Y + 0.8f * point.Z) / 2048;
                uint argb = model.VertexColors[index];
                Vector4 color = new((byte)(argb >> 16) / 255f, (byte)(argb >> 8) / 255f, (byte)argb / 255f, 1);
                if (hit)
                {
                    color = Vector4.Lerp(color, new(1, 0.45f, 0.25f, 1), 0.5f);
                }
                return new(projected * scale, depth, 1, default, color);
            }
        }
    }

    internal static bool ShowInset(Ff7CondorFrame frame) => frame.Phase is Ff7CondorPhase.Deployment or Ff7CondorPhase.Combat && frame.Menu is Ff7CondorMenu.None or Ff7CondorMenu.Pause or Ff7CondorMenu.Target;
}
