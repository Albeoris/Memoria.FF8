using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleSummonAnimation? deathAnimation;
    private Ff7BattleBillboardRenderer? deathSmoke;

    private void DrawDeathMagic(ITriangleRenderer renderer, Ff7BattlePrimaryDeathMagicDraw draw, CameraView view)
    {
        if (draw.Brightness != 0)
        {
            deathSmoke ??= LoadEffectSmoke("ff7/data/battle/magic/deth/", TriangleBlend.Subtract);
            deathSmoke.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f);
            return;
        }
        deathAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "deathdat");
        DrawEffectActor(renderer, view, deathAnimation, draw.Position, draw.Yaw, draw.Frame, draw.FadeOut);
        int age = draw.Frame + 2;
        int start = draw.Group ? 25 : 24;
        int first = start + Math.Max(0, age - 30);
        int last = Math.Min(30, age);
        if (first < last)
        {
            DrawScytheTrail(renderer, view, draw, deathAnimation, first, last, age);
        }
    }

    private Ff7BattleBillboardRenderer LoadEffectSmoke(string directory, TriangleBlend blend)
    {
        LgpArchive archive = MagicArchive();
        PcTexture texture = ReadMagicTexture(archive, directory + "smoke.tex");
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(archive, directory + "smoke_1.s"));
        if (frames.Count != 12 || texture.Palettes.Count != 1)
        {
            throw new InvalidDataException("FFVII battle smoke requires twelve frames and one texture palette.");
        }
        return new(frames, [texture], _ => 0, blend, paletteOverride: 0);
    }

    private static void DrawScytheTrail(ITriangleRenderer renderer, CameraView view, Ff7BattlePrimaryDeathMagicDraw draw, Ff7BattleSummonAnimation animation, int first, int last, int age)
    {
        // The temporary actor stays fixed. Recover previous samples from the clip so a restored
        // or skipped presentation frame has exactly the same sweep.
        Matrix4x4 world = BattleRigidPose.WorldTransform(draw.Position.Position, draw.Yaw * (MathF.Tau / 4096), null);
        Span<Matrix4x4> transforms = stackalloc Matrix4x4[animation.Model.Bones.Count];
        int samples = last - (draw.Group ? 25 : 24) + 1;
        Vector3 color = draw.Group ? new(120, 26, 26) : new(104, 40, 40);
        Vector4 previousColor = new(16f / 255, 0, 0, 1);
        Vector3 origin = draw.Position.Position;
        Vector3 previousBase = default;
        Vector3 previousTip = default;
        for (int tick = first; tick <= last; tick++)
        {
            BattleClipFrame frame = animation.Frame(animation.Sequence.Clips[0], tick - 2 - animation.Sequence.HiddenFrames);
            BattleRigidPose.WriteTransforms(animation.Model, frame, world, transforms, null);
            Matrix4x4 scythe = transforms[5];
            Vector3 currentBase = Truncate(scythe.Translation);
            Vector3 currentTip;
            if (draw.Group)
            {
                Vector3 radial = currentBase - origin;
                radial.Y = 0;
                int advances = Math.Max(0, age - tick - 1);
                Vector3 direction = radial == Vector3.Zero ? default : Vector3.Normalize(radial);
                currentBase = RadialPoint(origin, direction, 300, 800, advances);
                currentTip = RadialPoint(origin, direction, 4400, 1600, advances);
            }
            else
            {
                currentTip = Truncate(Vector3.Transform(new Vector3(0, 50, -470), scythe));
            }
            Vector4 nextColor = TrailColor(new(16f / 255, 0, 0, 1), new(color / 255, 1), 4096 / samples * (tick - first));
            if (tick != first)
            {
                if (draw.Group)
                {
                    DrawRadialTrail(renderer, view, origin, previousBase, previousTip, currentBase, currentTip, previousColor, nextColor);
                }
                else
                {
                    DrawScytheQuad(renderer, view, currentBase, currentTip, previousBase, previousTip, nextColor, previousColor);
                }
            }
            previousBase = currentBase;
            previousTip = currentTip;
            previousColor = nextColor;
        }

        static Vector3 Truncate(Vector3 point)
        {
            return new((short)point.X, (short)point.Y, (short)point.Z);
        }

        static Vector3 RadialPoint(Vector3 origin, Vector3 direction, int radius, int step, int advances)
        {
            Vector3 offset = Project(direction, radius);
            for (int i = 0; i < advances && offset != Vector3.Zero; i++)
            {
                offset += Project(Vector3.Normalize(offset), step);
            }
            offset.Y = -700;
            return origin + offset;

            static Vector3 Project(Vector3 direction, int distance)
            {
                return new((int)(direction.X * 4096) * distance >> 12, 0, (int)(direction.Z * 4096) * distance >> 12);
            }
        }
    }

    private static void DrawRadialTrail(ITriangleRenderer renderer, CameraView view, Vector3 origin, Vector3 start, Vector3 tip, Vector3 nextStart, Vector3 nextTip, Vector4 color, Vector4 nextColor)
    {
        float angle = MathF.Atan2(start.X - origin.X, start.Z - origin.Z);
        float turn = MathF.IEEERemainder(MathF.Atan2(nextStart.X - origin.X, nextStart.Z - origin.Z) - angle, MathF.Tau);
        int steps = Math.Max(1, (int)(MathF.Abs(turn) * (32 / MathF.Tau)));
        int innerStep = RadiusStep(start, nextStart);
        int outerStep = RadiusStep(tip, nextTip);
        Vector3 previousBase = start;
        Vector3 previousTip = tip;
        Vector4 previousColor = color;
        for (int i = 1; i <= steps; i++)
        {
            float rotation = MathF.CopySign(MathF.Tau / 32 * i, turn);
            Vector3 currentBase = i == steps ? nextStart : Rotate(start, innerStep * i, rotation);
            Vector3 currentTip = i == steps ? nextTip : Rotate(tip, outerStep * i, rotation);
            Vector4 currentColor = TrailColor(color, nextColor, 4096 / (steps + 1) * i);
            Vector3 a = previousBase;
            Vector3 b = currentBase;
            for (int index = 1; index <= 8; index++)
            {
                Vector3 c = Point(previousBase, previousTip, index);
                Vector3 d = Point(currentBase, currentTip, index);
                DrawScytheQuad(renderer, view, d, b, c, a, currentColor, previousColor);
                a = c;
                b = d;
            }
            previousBase = currentBase;
            previousTip = currentTip;
            previousColor = currentColor;
        }

        int RadiusStep(Vector3 from, Vector3 to)
        {
            Vector2 startRadius = new(from.X - origin.X, from.Z - origin.Z);
            Vector2 endRadius = new(to.X - origin.X, to.Z - origin.Z);
            return ((int)startRadius.Length() - (int)endRadius.Length()) / steps;
        }

        Vector3 Rotate(Vector3 point, int delta, float rotation)
        {
            Vector3 offset = point - origin;
            offset.Y = 0;
            Vector3 direction = Vector3.Normalize(offset);
            offset.X -= (int)(direction.X * 4096) * delta >> 12;
            offset.Z -= (int)(direction.Z * 4096) * delta >> 12;
            Vector3 rotated = Vector3.Transform(offset, Matrix4x4.CreateRotationY(rotation));
            return new(origin.X + (int)rotated.X, point.Y, origin.Z + (int)rotated.Z);
        }

        static Vector3 Point(Vector3 start, Vector3 end, int index)
        {
            return new((short)((int)(start.X * (8 - index) + end.X * index) >> 3), (short)start.Y, (short)((int)(start.Z * (8 - index) + end.Z * index) >> 3));
        }
    }

    private static void DrawScytheQuad(ITriangleRenderer renderer, CameraView view, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector4 current, Vector4 previous)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceVertex va = new(view.Transform(a), Vector2.Zero, current);
        CameraSpaceVertex vb = new(view.Transform(b), Vector2.Zero, current);
        CameraSpaceVertex vc = new(view.Transform(c), Vector2.Zero, previous);
        CameraSpaceVertex vd = new(view.Transform(d), Vector2.Zero, previous);
        CameraSpaceTriangleSubmission.Draw(renderer, va, vb, vc, view.Width, view.Height, view.Focal, material);
        CameraSpaceTriangleSubmission.Draw(renderer, vb, vd, vc, view.Width, view.Height, view.Focal, material);
    }

    private static Vector4 TrailColor(Vector4 start, Vector4 end, int fraction)
    {
        Vector4 color = Vector4.Lerp(start, end, fraction / 4096f) * 255;
        return new(MathF.Round(color.X) / 255, MathF.Round(color.Y) / 255, MathF.Round(color.Z) / 255, 1);
    }
}
