using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string TitanDirectory = "ff7/data/battle/summon/taitan/";
    private Ff7BattleTitanTerrain? titanTerrain;
    private Ff7BattleEffectModel? titanCrater;
    private Ff7BattleBillboardRenderer? titanDust;
    private Ff7BattleBillboardRenderer? titanSmoke;
    private PixelImage? titanPage;
    private Ff7BattleSummonSpace titanSpace;
    private bool titanSecondPage;

    private void PrepareTitanCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                if (draw is not Ff7BattlePrimaryTitanDraw { Resource: 0 or 3 } terrain)
                {
                    continue;
                }
                bool second = terrain.Resource == 3 || terrain.Frame >= 98;
                Ff7BattleSummonSpace space = terrain.Space;
                if (titanPage is null || titanSpace != space || titanSecondPage != second)
                {
                    float sign = space.Sign;
                    Vector3 origin = second ? new(sign * 500, -9000, sign * (4000 - space.TargetZ)) : new(0, -10000, -sign * space.TargetZ);
                    titanPage = CaptureArenaPage(renderer, origin, new(sign, 0, 0), new(0, 0, sign), depth: 1, width: 192);
                    titanSpace = space;
                    titanSecondPage = second;
                }
                return;
            }
        }
        titanPage = null;
    }

    private void DrawTitan(ITriangleRenderer renderer, Ff7BattlePrimaryTitanDraw draw, CameraView view)
    {
        Ff7BattleTitanTerrain terrain = titanTerrain ??= Ff7PcExecutableData.LoadBattleTitan(EffectInstallation());
        if (draw.Particle is { } particle)
        {
            DrawTitanParticle(renderer, draw, view, terrain, particle);
            return;
        }
        int frame = draw.Frame;
        if (frame is 3 or 98)
        {
            return;
        }
        Matrix4x4 world = Matrix4x4.CreateScale(draw.Space.Sign, 1, draw.Space.Sign);
        world.Translation = new(0, 0, draw.Space.TargetZ);
        if (frame < 79)
        {
            DrawTitanSurface(renderer, draw, view, terrain.Ground, world, frame - 19, terrain);
            if (frame >= 19)
            {
                titanCrater ??= Ff7BattleEffectModel.Read(MagicArchive(), TitanDirectory, "ground_3.rsd", vertexScale: 200);
                DrawModel(renderer, titanCrater.Mesh, titanCrater.Textures, world, view, BeginEffectMaterial(), effectBlendMode: 1);
            }
            return;
        }
        Matrix4x4 floor = Matrix4x4.CreateTranslation(0, 0, 5000) * world;
        if (frame < 179)
        {
            int pitch = Ff7BattlePrimaryEffects.TitanPitch(Math.Min(frame, 163));
            Matrix4x4 tilted = Ff7BattlePrimaryTitanDraw.Rotation(new((short)pitch, 0, 0)) * floor;
            DrawTitanSurface(renderer, draw, view, terrain.Slab, tilted, frame - 164, terrain);
        }
        DrawTitanSurface(renderer, draw, view, terrain.Pit, floor, -1, terrain);
    }

    private void DrawTitanParticle(ITriangleRenderer renderer, Ff7BattlePrimaryTitanDraw draw, CameraView view, Ff7BattleTitanTerrain terrain, Ff7BattlePrimaryTitanParticle particle)
    {
        int age = particle.Age;
        int sign = particle.Space.Sign;
        float scale = particle.Scale / 4096f;
        Vector3 position;
        switch (particle.Resource)
        {
            case 1:
            {
                Vector3 local = particle.Index < 0 ? new(particle.X, 0, particle.Z) : terrain.Pit.Vertices[particle.Index] + new Vector3(0, 0, 5000);
                position = draw.Space.World(local);
                titanDust ??= LoadSharedHitmarkBillboard(TitanDirectory + "kemu_1.s", 8, TriangleBlend.AlphaAdd);
                titanDust.Draw(renderer, age, OffsetTowardCamera(view.Transform(position), -128), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
                break;
            }
            case 2:
            {
                Vector3 vertex = terrain.Pit.Vertices[particle.Index];
                Vector3 delta = new(vertex.X + particle.X, 0, -vertex.Z - particle.Z);
                position = draw.Space.World(delta * 0.75f + new Vector3(0, 0, 5000));
                if (delta.LengthSquared() == 0)
                {
                    return;
                }
                Vector3 outward = Vector3.Normalize(delta) * sign;
                Vector3 down = Vector3.TransformNormal(Vector3.UnitY, Ff7BattlePrimaryTitanDraw.Rotation(new((short)particle.Pitch, 0, 0)));
                down = view.TransformDirection(Vector3.UnitY * down.Y + outward * down.Z);
                Vector3 right = new(-down.Y, down.X, 0);
                if (right.LengthSquared() == 0)
                {
                    return;
                }
                titanSmoke ??= LoadBillboard(TitanDirectory + "smoke_1.s", ["titan.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
                titanSmoke.Draw(renderer, age, view.Transform(position), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255, axes: new(Vector3.Normalize(right), Vector3.Normalize(down)));
                break;
            }
            case 3:
            {
                Vector3 vertex = terrain.Slab.Vertices[particle.Index];
                Vector3 start = Vector3.Transform(vertex, Ff7BattlePrimaryTitanDraw.Rotation(new((short)particle.Pitch, 0, 0)));
                position = draw.Space.World(new Vector3((int)start.X, (int)start.Y, (int)start.Z + 5000));
                int y = (int)position.Y;
                int speed = 0;
                for (int i = 0; i <= age; i++)
                {
                    y += speed;
                    if (y > 0)
                    {
                        y = -y;
                        speed = -speed >> 2;
                    }
                    speed += 20;
                }
                short Spin(int initial, int step) => (short)((initial + step * (age + 1)) << 4);
                BattleRotationWords r = particle.Rotation;
                BattleRotationWords step = particle.Spin;
                Matrix4x4 transform = Ff7BattlePrimaryTitanDraw.Rotation(new(Spin(r.X, step.X), Spin(r.Y, step.Y), Spin(r.Z, step.Z)), particle.Scale);
                transform.Translation = position with { Y = y };
                DrawTitanSurface(renderer, draw, view, terrain.Stone, transform, -1, terrain);
                break;
            }
        }
    }

    private void DrawTitanSurface(ITriangleRenderer renderer, Ff7BattlePrimaryTitanDraw draw, CameraView view, Ff7BattleTitanMesh mesh, Matrix4x4 world, int elapsed, Ff7BattleTitanTerrain terrain)
    {
        bool ground = ReferenceEquals(mesh, terrain.Ground);
        bool pit = ReferenceEquals(mesh, terrain.Pit);
        int frame = draw.Frame;
        int morph = Math.Clamp(frame - 4, 0, 10);
        int raised = 1280 * morph - 74 * morph * (morph - 1);
        Span<Vector3> vertices = stackalloc Vector3[mesh.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = mesh.Vertices[i];
            if (ground && raised != 0)
            {
                Vector3 target = terrain.Raised[i];
                Vector3 point = p + (target - p) * (raised / 4096f);
                p = new((int)point.X, (int)point.Y, (int)point.Z);
            }
            vertices[i] = p;
        }

        PixelImage? page = pit ? null : titanPage ?? throw new InvalidOperationException("FFVII Titan is missing a terrain capture.");
        TriangleMaterial solid = new(page, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        TriangleMaterial fading = new(page, TriangleBlend.Alpha, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp) { TextureSelectsAlpha = false };
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            ref readonly Ff7BattleTitanFace face = ref mesh.Faces.ItemRef(i);
            Vector3 a = vertices[face.A.Index];
            Vector3 b = vertices[face.B.Index];
            Vector3 c = vertices[face.C.Index];
            Vector3 d = face.Quad ? vertices[face.D.Index] : default;
            int fade = 0;
            Matrix4x4 transform = world;
            if (elapsed >= 0)
            {
                int ticks = ground ? Math.Max(0, elapsed - i % 4) : elapsed + 1;
                fade = ground ? ticks > 0 ? 99 * (ticks + 1) : 0 : ticks * 273;
                if (fade >= 4096)
                {
                    continue;
                }
                Ff7BattleTitanFragment fragment = draw.Fragments[(ground ? 0 : 171) + i];
                Vector3 mean = (a + b + c + d) / (face.Quad ? 4 : 3);
                Vector3 center = new((int)mean.X, (int)mean.Y, (int)mean.Z);
                Vector3 offset = ground ? TitanBlastOffset(center, face.Velocity, ticks) : TitanFallingOffset(a, fragment.Speed, ticks, face.Quad);
                Matrix4x4 spin = Ff7BattlePrimaryTitanDraw.Rotation(new((short)(fragment.X * ticks), (short)(fragment.Y * ticks), (short)(fragment.Z * ticks)));
                transform = Matrix4x4.CreateTranslation(-center) * spin * Matrix4x4.CreateTranslation(center + offset) * world;
            }
            else if (ReferenceEquals(mesh, terrain.Stone) && frame >= 10)
            {
                fade = 2048 + (frame - 10) * 2048 / 5;
            }

            float alpha = fade < 2048 ? 1f : (4096 - fade) / 2048f;
            TriangleMaterial material = fade < 2048 ? solid : fading;
            CameraSpaceVertex va = Vertex(a, face.A);
            CameraSpaceVertex vb = Vertex(b, face.B);
            CameraSpaceVertex vc = Vertex(c, face.C);
            if (elapsed < 0 && Vector3.Dot(Vector3.Cross(vb.Position - va.Position, vc.Position - va.Position), va.Position) >= 0)
            {
                continue;
            }
            CameraSpaceTriangleSubmission.Draw(renderer, va, vb, vc, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, vb, Vertex(d, face.D), vc, view.Width, view.Height, view.Focal, material);
            }

            CameraSpaceVertex Vertex(Vector3 point, Ff7BattleTitanCorner corner)
            {
                return new(view.Transform(Vector3.Transform(point, transform)), corner.Uv, new(corner.Color, alpha));
            }
        }
    }

    private static Vector3 TitanBlastOffset(Vector3 center, Vector3 velocity, int ticks)
    {
        Vector3 position = center;
        for (int i = 0; i <= ticks; i++)
        {
            if (position.Y > 0)
            {
                position.Y = 0;
                velocity.X = 0;
                velocity.Y = 0;
            }
            if (i < ticks)
            {
                position += velocity;
                velocity.Y += 50;
            }
        }
        return position - center;
    }

    private static Vector3 TitanFallingOffset(Vector3 start, byte speed, int ticks, bool quad)
    {
        int shift = quad ? 4 : 5;
        int x = (int)start.X >> shift;
        int y = speed;
        int z = (int)start.Z >> shift;
        Vector3 offset = default;
        for (int i = 0; i < ticks; i++)
        {
            offset += new Vector3(x, y, z);
            x = x * 15 >> 4;
            y = y * 15 >> 4;
            z = z * 15 >> 4;
        }
        return offset;
    }
}
