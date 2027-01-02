using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string Ice3Directory = "ff7/data/battle/magic/brizag/";
    private Ff7BattleEffectModel? ice3Spire;
    private Ff7BattleEffectModel? ice3Crystal;
    private Ff7BattleIce3Geometry? ice3Geometry;

    private void DrawIce3Model(ITriangleRenderer renderer, Ff7BattlePrimaryIce3ModelDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Resource switch
        {
            0 => ice3Spire ??= Ff7BattleEffectModel.Read(MagicArchive(), Ice3Directory, "brizag_1.rsd", vertexScale: 25),
            1 => ice3Crystal ??= Ff7BattleEffectModel.Read(MagicArchive(), Ice3Directory, "brizag_2.rsd", vertexScale: 50),
            6 => ice3AreaSpire ??= Ff7BattleEffectModel.Read(MagicArchive(), Ice3AreaDirectory, "brizag_1.rsd", vertexScale: 25),
            7 => ice3Ring ??= Ff7BattleEffectModel.Read(MagicArchive(), Ice3AreaDirectory, "sonic.rsd", vertexScale: 100),
            _ => throw new InvalidDataException("FFVII Ice3 has an unknown model.")
        };
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawIce3Shards(ITriangleRenderer renderer, Ff7BattlePrimaryIce3ShardsDraw draw, CameraView view)
    {
        Ff7BattleIce3Geometry geometry = ice3Geometry ??= Ff7PcExecutableData.LoadBattleIce3Geometry(EffectInstallation());
        if (draw.Seeds.Length != geometry.Faces.Length * (draw.Multiple ? 2 : 1))
        {
            throw new InvalidDataException("FFVII Ice3 shard seeds do not match the selected crystal.");
        }
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        float scale = draw.Scale / 4096f;
        for (int i = 0; i < geometry.Faces.Length; i++)
        {
            Ff7BattleIce3Face face = geometry.Faces[i];
            Vector3 center = draw.Position.Position;
            Matrix4x4 transform;
            Vector3 local;
            int fade;
            if (draw.Multiple)
            {
                int frame = draw.Frame;
                Vector3 speed = QuakeFloor(face.Normal * ((280 + draw.Seeds[i * 2] % 120) / 4096f));
                Vector3 drag = QuakeFloor(face.Normal * ((9 + draw.Seeds[i * 2 + 1] % 12) / 4096f));
                local = speed * frame - drag * (frame * (frame - 1) / 2);
                transform = Matrix4x4.CreateScale(scale);
                fade = Math.Max(0, frame - 6) * 512;
            }
            else
            {
                int elapsed = Math.Max(0, draw.Frame - Math.Max(5, face.Delay));
                if (elapsed > 10)
                {
                    continue;
                }
                int seed = draw.Seeds[i];
                center += QuakeFloor(face.Center * scale);
                center.Y -= Math.Max(0, elapsed - 1) * (face.Delay + 12) * ((seed & 3) + 2);
                local = -face.Center;
                transform = FragmentRotation(seed, elapsed, draw.Scale, 12, geometry.QuarterSine.AsSpan());
                fade = Math.Max(0, elapsed - 3) * 585;
            }
            if (fade >= 4096)
            {
                continue;
            }
            CameraSpaceVertex Vertex(Ff7BattleIce3Corner corner)
            {
                Vector3 world = center + Vector3.Transform(corner.Position + local, transform);
                return new(view.Transform(world), Vector2.Zero, new(Ice3Color(corner.Color, fade) / 255, 1));
            }
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);
        }
    }

    private void DrawIce3Cloud(ITriangleRenderer renderer, Ff7BattlePrimaryIce3CloudDraw draw, CameraView view)
    {
        if (draw.Fade >= 4096)
        {
            return;
        }
        Ff7BattleIce3Geometry geometry = ice3Geometry ??= Ff7PcExecutableData.LoadBattleIce3Geometry(EffectInstallation());
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        Matrix4x4 step = draw.Step.Matrix;
        Vector3 outside = new(draw.Radius, 0, 0);
        Vector3 inside = new(draw.Radius - 2 * draw.Thickness, -draw.HalfHeight, 0);
        Vector3 bottom = new(draw.Radius - draw.Thickness, draw.HalfHeight, 0);
        Vector3 outerBase = Ice3Color(geometry.Colors[draw.Gradient], draw.Fade);
        Vector3 outerPeak = Ice3Color(geometry.Colors[draw.Gradient + 1], draw.Fade);
        Vector3 innerBase = Ice3Color(geometry.Colors[draw.Gradient + 2], draw.Fade);
        Vector3 innerPeak = Ice3Color(geometry.Colors[draw.Gradient + 3], draw.Fade);
        Vector3 outerColor = outerBase;
        Vector3 innerColor = innerBase;
        for (int i = 0; i < draw.Segments; i++)
        {
            int fraction = Math.Min(4096, (Math.Min(i + 1, draw.Segments - i) << 12) / (draw.Segments / 2));
            Vector3 nextOuter = Ice3Color(outerBase, fraction, outerPeak);
            Vector3 nextInner = Ice3Color(innerBase, fraction, innerPeak);
            CameraSpaceVertex a = Vertex(outside, outerColor);
            CameraSpaceVertex b = Vertex(inside, innerColor);
            CameraSpaceVertex c = Vertex(bottom, outerColor);
            outside = Rotate(outside);
            inside = Rotate(inside);
            bottom = Rotate(bottom);
            CameraSpaceVertex d = Vertex(outside, nextOuter);
            CameraSpaceVertex e = Vertex(inside, nextInner);
            CameraSpaceVertex f = Vertex(bottom, nextOuter);
            CameraSpaceTriangleSubmission.Draw(renderer, a, d, b, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, d, e, b, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, e, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, e, f, c, view.Width, view.Height, view.Focal, material);
            outerColor = nextOuter;
            innerColor = nextInner;
        }

        CameraSpaceVertex Vertex(Vector3 point, Vector3 color) => new(view.Transform(Vector3.Transform(point, transform)), Vector2.Zero, new(color / 255, 1));

        Vector3 Rotate(Vector3 point)
        {
            Vector3 next = Vector3.Transform(point, step);
            return new((int)next.X, (int)next.Y, (int)next.Z);
        }
    }

    private static Vector3 Ice3Color(Vector3 original, int fraction, Vector3 target = default)
    {
        Vector3 result = original + (target - original) * (fraction / 4096f);
        return new(MathF.Round(result.X), MathF.Round(result.Y), MathF.Round(result.Z));
    }
}
