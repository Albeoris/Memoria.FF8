using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? matraMissile;
    private Ff7BattleBillboardRenderer? matraExplosion;
    private Ff7BattleBillboardRenderer? laserExplosion;

    private void DrawHoming(ITriangleRenderer renderer, Ff7BattlePrimaryHomingDraw draw, CameraView view)
    {
        if (draw.Part == Ff7BattleHomingPart.Explosion)
        {
            Ff7BattleBillboardRenderer sprite = draw.Laser
                ? laserExplosion ??= LoadBillboard("reazer.s", ["reazer.tex"], 17, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true)
                : matraExplosion ??= LoadBillboard("matra.s", ["matra_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            Vector3 center = OffsetTowardCamera(view.Transform(new(draw.Position.X, draw.Position.Y, draw.Position.Z)), draw.Scale >> 3);
            sprite.Draw(renderer, draw.Frame, center, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }
        ReadOnlySpan<Ff7BattleHomingVector> trail = draw.Trail.AsSpan();
        if (draw.Part == Ff7BattleHomingPart.Missile)
        {
            Ff7BattleHomingVector direction = Ff7BattleHomingVector.Between(trail[^2], trail[^1], out int squared);
            Ff7BattleHomingVector right = Ff7BattleHomingVector.Align(direction, out Ff7BattleHomingVector up, out Ff7BattleHomingVector forward);
            Ff7BattleHomingVector tip = trail[^1].Move(direction, (int)Math.Sqrt(squared) >> 2);
            Matrix4x4 transform = new(right.X / 4 / 4096f, right.Y / 4 / 4096f, right.Z / 4 / 4096f, 0,
                up.X / 4 / 4096f, up.Y / 4 / 4096f, up.Z / 4 / 4096f, 0,
                forward.X / 4 / 4096f, forward.Y / 4 / 4096f, forward.Z / 4 / 4096f, 0,
                tip.X, tip.Y, tip.Z, 1);
            matraMissile ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/blue/matra/", "matra.rsd", vertexScale: 250);
            DrawModel(renderer, matraMissile.Mesh, matraMissile.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 4);
            return;
        }
        DrawHomingTrail(renderer, view, trail, draw.Laser);
    }

    private static void DrawHomingTrail(ITriangleRenderer renderer, CameraView view, ReadOnlySpan<Ff7BattleHomingVector> trail, bool laser)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Span<CameraSpaceVertex> rings = stackalloc CameraSpaceVertex[8];
        Ff7BattleHomingVector previous = new(trail[0].X - 100, trail[0].Y - 100, trail[0].Z - 100);
        int segments = trail.Length - 1;
        for (int i = 0; i <= segments; i++)
        {
            Ff7BattleHomingVector point = trail[i];
            Ff7BattleHomingVector direction = Ff7BattleHomingVector.Between(previous, point, out int squared);
            Ff7BattleHomingVector right = Ff7BattleHomingVector.Align(direction, out Ff7BattleHomingVector up, out _);
            int factor = 4096 / segments * i;
            int red = laser ? 16 + (88 * factor >> 12) : 12 + (84 * factor >> 12);
            int green = laser ? 40 * factor >> 12 : red;
            Vector4 color = new(red / 255f, green / 255f, green / 255f, 1);
            int start = (i & 1) * 4;
            int radius = i == 0 ? 12 : 48;
            MakeRing(rings.Slice(start, 4), point, right, up, radius, color);
            if (i > 0)
            {
                Connect(rings, start);
            }
            if (laser && i == segments)
            {
                Ff7BattleHomingVector tip = point.Move(direction, (int)Math.Sqrt(squared) >> 2);
                MakeRing(rings.Slice(4 - start, 4), tip, right, up, 26, rings[4 - start].Color.GetValueOrDefault());
                Connect(rings, 4 - start);
            }
            previous = point;
        }

        void MakeRing(Span<CameraSpaceVertex> vertices, Ff7BattleHomingVector center, Ff7BattleHomingVector right, Ff7BattleHomingVector up, int radius, Vector4 color)
        {
            Vector3 anchor = new(center.X, center.Y, center.Z);
            Vector3 vertical = new Vector3(up.X, up.Y, up.Z) * (radius / 4096f);
            Vector3 horizontal = new Vector3(right.X, right.Y, right.Z) * (radius / 4096f);
            vertices[0] = new(view.Transform(anchor - vertical), default, color);
            vertices[1] = new(view.Transform(anchor + horizontal), default, color);
            vertices[2] = new(view.Transform(anchor + vertical), default, color);
            vertices[3] = new(view.Transform(anchor - horizontal), default, color);
        }

        void Connect(ReadOnlySpan<CameraSpaceVertex> vertices, int current)
        {
            int before = 4 - current;
            for (int index = 0; index < 4; index++)
            {
                int next = (index + 1) & 3;
                CameraSpaceTriangleSubmission.Draw(renderer, vertices[current + index], vertices[current + next], vertices[before + index], view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, vertices[current + next], vertices[before + next], vertices[before + index], view.Width, view.Height, view.Focal, material);
            }
        }
    }
}
