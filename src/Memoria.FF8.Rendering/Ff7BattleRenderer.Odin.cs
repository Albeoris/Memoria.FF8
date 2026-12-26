using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string OdinDirectory = "ff7/data/battle/summon/odin2/";
    private Ff7BattleBillboardRenderer? odinSky;
    private Ff7BattleBillboardRenderer? odinMoon;
    private Ff7BattleBillboardRenderer? odinCloud;
    private Ff7BattleBillboardRenderer? odinDust;
    private Ff7BattleEffectModel? odinCliff;
    private ImmutableArray<Ff7BattleOdinFace> odinBlade;
    private PixelImage? odinCapture;
    private Ff7BattleBraverPoint? odinFocus;
    private int odinTarget;

    private void PrepareOdinCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary, Ff7BattleRenderFrame frame, CameraView view)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryOdinDraw { Resource: 8 } draw)
                {
                    continue;
                }
                if (odinCapture is not null && odinTarget == draw.Target && ReferenceEquals(odinFocus, draw.Position))
                {
                    return;
                }
                for (int j = 0; j < frame.Actors.Count; j++)
                {
                    Ff7BattleActorVisual actor = frame.Actors[j];
                    if (actor.Slot != draw.Target)
                    {
                        continue;
                    }
                    Vector3 origin = view.Transform(draw.Position.Position);
                    if (origin.Z <= 0)
                    {
                        break;
                    }
                    Vector2 shift = view.ProjectionShift + new Vector2(-origin.X, origin.Y) / origin.Z;
                    CameraView captureView = view with { Width = 256, Height = 256, Focal = 2 * view.NativeFocal, ProjectionShift = shift };
                    renderer.Begin(256, 256, Vector4.Zero, 0);
                    try
                    {
                        Ff7BattleActorModelModifiers modifiers = actor.ModelModifiers ?? new();
                        DrawActor(renderer, actor with { ModelModifiers = modifiers with { Visible = true } }, captureView, false);
                        if (renderer is not IFramebufferCaptureRenderer capture || !capture.TryCaptureArgb(out uint[] pixels) || pixels.Length != 256 * 256)
                        {
                            throw new NotSupportedException("Odin requires a readable actor framebuffer.");
                        }
                        PixelImage image = new(256, 256);
                        for (int k = 0; k < pixels.Length; k++)
                        {
                            uint pixel = pixels[k];
                            image.Pixels[k] = new((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel, (byte)(pixel >> 24));
                        }
                        odinCapture = image;
                        odinTarget = draw.Target;
                        odinFocus = draw.Position;
                    }
                    finally
                    {
                        renderer.End();
                    }
                    return;
                }
            }
        }
        odinCapture = null;
        odinFocus = null;
    }

    private void DrawOdin(ITriangleRenderer renderer, Ff7BattlePrimaryOdinDraw draw, CameraView view)
    {
        Vector3 position = view.Transform(draw.Position.Position);
        switch (draw.Resource)
        {
            case 0:
            {
                odinCliff ??= Ff7BattleEffectModel.Read(MagicArchive(), OdinDirectory, "iwa.rsd", vertexScale: 200);
                Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * Matrix4x4.CreateRotationY(draw.Yaw * (MathF.Tau / 4096));
                transform.Translation = draw.Position.Position;
                DrawModel(renderer, odinCliff.Mesh, odinCliff.Textures, transform, view, BeginEffectMaterial());
                break;
            }
            case 1:
            {
                odinSky ??= LoadBillboard("sky_2.s", ["sky_2.tex"], 1, _ => 0);
                position.X += 1024 - draw.Frame * 16;
                for (int i = -1; i <= 1; i++)
                {
                    odinSky.Draw(renderer, 0, position + new Vector3(i * 4096, 0, 0), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 128f);
                }
                break;
            }
            case 2:
                odinMoon ??= LoadBillboard("moon_1.s", ["moon_1.tex"], 1, _ => 0, TriangleBlend.Add);
                odinMoon.Draw(renderer, 0, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
                break;
            case 3:
            {
                odinCloud ??= LoadBillboard("kiri_2.s", ["kiri_2.tex"], 1, _ => 0, TriangleBlend.Add);
                position.X += -3072 + draw.Frame * 8;
                for (int i = 0; i < 3; i++)
                {
                    odinCloud.Draw(renderer, 0, position + new Vector3(i * 2048, 0, 0), view.Width, view.Height, view.Focal, brightness: draw.Weight / 128f, verticalScale: 0.5f);
                }
                break;
            }
            case 4:
                odinDust ??= LoadSharedHitmarkBillboard(OdinDirectory + "smoke.s", 8, TriangleBlend.AlphaAdd);
                odinDust.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
                break;
            case 5 or 6:
                DrawOdinBlade(renderer, draw, view);
                break;
            case 7:
                DrawOdinArc(renderer, draw, view);
                break;
            case 8:
                DrawOdinTarget(renderer, draw, view, position);
                break;
        }
    }

    private void DrawOdinBlade(ITriangleRenderer renderer, Ff7BattlePrimaryOdinDraw draw, CameraView view)
    {
        if (odinBlade.IsDefault)
        {
            odinBlade = Ff7PcExecutableData.LoadBattleOdinBlade(EffectInstallation());
        }
        Matrix4x4 world = draw.Blade!.Basis.Matrix;
        world.Translation = draw.Blade.Origin.Position;
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        float weight = (4096 - draw.Weight) / 4096f;
        foreach (var face in odinBlade)
        {
            CameraSpaceVertex a = Corner(face.A);
            CameraSpaceVertex b = Corner(face.B);
            CameraSpaceVertex c = Corner(face.C);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.D is { } d)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Corner(d), c, view.Width, view.Height, view.Focal, material);
            }
        }

        CameraSpaceVertex Corner(Ff7BattleOdinCorner corner)
        {
            Vector3 position = Vector3.Transform(corner.Position, world);
            return new(view.Transform(position), default, new Vector4(corner.Color * weight, 1));
        }
    }

    private static void DrawOdinArc(ITriangleRenderer renderer, Ff7BattlePrimaryOdinDraw draw, CameraView view)
    {
        (Vector3 a, Vector3 b) = Endpoints(draw.Previous!);
        (Vector3 c, Vector3 d) = Endpoints(draw.Blade!);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector3 color = new Vector3(0, 128, 255) / 255;
        Vector3 left = a;
        Vector3 right = b;
        for (int step = 1; step <= 4; step++)
        {
            Vector3 from = Vector3.Lerp(a, c, step / 4f);
            Vector3 to = Vector3.Lerp(b, d, step / 4f);
            Vector3 axis = to - from;
            if (axis.LengthSquared() > 0)
            {
                to = from + Vector3.Normalize(axis) * 1400;
            }
            int segment = 4 * (draw.Weight - 1) + step;
            int fade = Math.Min(4 * draw.Frame, 36 - segment);
            Vector4 start = new(color * ((35 - fade) / 36f), 1);
            Vector4 end = new(color * ((36 - fade) / 36f), 1);
            CameraSpaceVertex v0 = new(view.Transform(left), default, start);
            CameraSpaceVertex v1 = new(view.Transform(right), default, start);
            CameraSpaceVertex v2 = new(view.Transform(from), default, end);
            CameraSpaceVertex v3 = new(view.Transform(to), default, end);
            CameraSpaceTriangleSubmission.Draw(renderer, v0, v1, v2, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, v1, v3, v2, view.Width, view.Height, view.Focal, material);
            left = from;
            right = to;
        }

        static (Vector3, Vector3) Endpoints(Ff7BattleOdinBlade blade)
        {
            Matrix4x4 world = blade.Basis.Matrix;
            world.Translation = blade.Origin.Position;
            return (Vector3.Transform(new Vector3(0, -100, -500), world), Vector3.Transform(new Vector3(0, -1500, -500), world));
        }
    }

    private void DrawOdinTarget(ITriangleRenderer renderer, Ff7BattlePrimaryOdinDraw draw, CameraView view, Vector3 position)
    {
        if (odinCapture is null || position.Z <= 0 || draw.Frame == 0)
        {
            return;
        }
        Vector2 center = CameraSpaceTriangleSubmission.Project(new(position, default), view.Width, view.Height, view.Focal).Position;
        float scale = view.Focal / view.NativeFocal;
        int offset = 0;
        int speed = 8;
        for (int i = 0; i < draw.Frame; i++)
        {
            offset += speed;
            speed = speed * 4080 >> 12;
        }
        Vector4 tint = new(new Vector3((8 - Math.Max(6, draw.Frame)) / 2f), 1);
        TriangleMaterial material = new(odinCapture, TriangleBlend.Replace, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
        for (int half = 0; half < 2; half++)
        {
            int shift = half == 0 ? offset : -offset;
            int top = (half - 1) * 64;
            TriangleVertex a = Corner(-64, 0);
            TriangleVertex b = Corner(64, 0);
            TriangleVertex c = Corner(-64, 64);
            TriangleVertex d = Corner(64, 64);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);

            TriangleVertex Corner(int x, int y)
            {
                return new(center + new Vector2(x + shift, top + y) * scale, 0, 1, new((x + 64) / 128f, (64 + top + y) / 128f), tint);
            }
        }
    }
}
