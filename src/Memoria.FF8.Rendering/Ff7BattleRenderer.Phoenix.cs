using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string PhoenixDirectory = "ff7/data/battle/summon/fenic/";
    private Ff7BattleEffectModel?[]? phoenixModels;
    private Ff7BattleBillboardRenderer? phoenixGlow;
    private Ff7BattleBillboardRenderer? phoenixSpark;
    private Ff7BattleBillboardRenderer? phoenixFlare;
    private PixelImage? phoenixGround;
    private Ff7BattleSummonSpace phoenixGroundSpace;

    private Ff7BattlePrimaryPhoenixGroundDraw? PreparePhoenixCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryPhoenixGroundDraw ground)
                {
                    continue;
                }
                if (phoenixGround is null || phoenixGroundSpace != ground.Space)
                {
                    int sign = ground.Space.Sign;
                    Vector3 origin = ground.Space.World(new Vector3(0, -12288, 0));
                    phoenixGround = CaptureArenaPage(renderer, origin, new(sign, 0, 0), new(0, 0, sign), height: 192, depth: 1, width: 192);
                    phoenixGroundSpace = ground.Space;
                }
                return ground;
            }
        }
        phoenixGround = null;
        return null;
    }

    private void DrawPhoenix(ITriangleRenderer renderer, Ff7BattlePrimaryPhoenixGroundDraw draw, CameraView view)
    {
        if (draw.Age < 10)
        {
            return;
        }
        PixelImage texture = phoenixGround ?? throw new InvalidOperationException("FFVII Phoenix requires a terrain capture.");
        Span<int> heights = stackalloc int[33];
        for (int ring = 0; ring < heights.Length; ring++)
        {
            heights[ring] = draw.RingHeight(ring);
        }
        DrawSummonRings(renderer, view, texture, draw.Space, heights, 24, 0);
    }

    private Ff7BattleEffectModel PhoenixModel(int resource)
    {
        phoenixModels ??= new Ff7BattleEffectModel?[6];
        string name = resource switch
        {
            0 => "fire_1.rsd",
            1 => "fire_2.rsd",
            2 => "shine_1.rsd",
            3 => "rainbow.rsd",
            4 => "flame1.rsd",
            5 => "flame2.rsd",
            _ => throw new InvalidDataException("Unknown Phoenix model.")
        };
        return phoenixModels[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), PhoenixDirectory, name, vertexScale: 200);
    }

    private void DrawPhoenix(ITriangleRenderer renderer, Ff7BattlePrimaryPhoenixDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        float scale = draw.Scale / 4096f;
        if (draw.Resource >= 6)
        {
            var sprite = draw.Resource switch
            {
                6 => phoenixGlow ??= LoadBillboard(PhoenixDirectory + "tama_1.s", [PhoenixDirectory + "tama_1.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
                7 => phoenixSpark ??= LoadBillboard(PhoenixDirectory + "kira_1.s", ["kira_1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
                8 => phoenixFlare ??= LoadBillboard("tama_2.s", ["tama_2.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
                _ => throw new InvalidDataException("Unknown Phoenix sprite.")
            };
            if (draw.Particles is not { } particles)
            {
                sprite.Draw(renderer, 0, view.Transform(position), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
                return;
            }
            foreach (var particle in particles)
            {
                if (particle.Size == 0)
                {
                    continue;
                }
                var point = draw.Resource == 8 ? particle.FlamePosition() : particle.Point;
                var world = draw.Space.World(point);
                int frame = draw.Resource == 7 ? particle.Age : 0;
                float brightness = draw.Resource == 6 ? particle.Intensity / 128f : 1;
                sprite.Draw(renderer, frame, view.Transform(new(world.X, world.Y, world.Z)), view.Width, view.Height, view.Focal, particle.Size / 4096f, brightness: brightness, opacity: 128f / 255);
            }
            return;
        }
        var model = PhoenixModel(draw.Resource);
        byte weight = Ff7BattleStageFade.Alpha((short)draw.Fade);
        var transform = Matrix4x4.CreateScale(scale);
        if (draw.Basis is null)
        {
            Vector3 center = OffsetTowardCamera(view.Transform(position), draw.DepthOffset);
            DrawCameraEffectModel(renderer, view, model, transform, center, weight, 1, cull: false);
            return;
        }
        transform *= draw.Basis.Matrix;
        transform.Translation = position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), effectBlendMode: 1);
    }

    private static void DrawPhoenix(ITriangleRenderer renderer, Ff7BattlePrimaryPhoenixRibbonDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        foreach (var ribbon in draw.Ribbons)
        {
            int width = ribbon.HalfWidth(draw.Rays);
            if (width <= 0)
            {
                continue;
            }
            var p = ribbon.Point;
            var point = draw.Space.World(new Vector3(p.X, p.Y, p.Z));
            var rotation = ribbon.Basis(draw.Rays).Matrix;
            if (draw.Rays)
            {
                var anchor = view.Transform(point);
                if (anchor.Z <= 0)
                {
                    continue;
                }
                anchor *= 8 * view.NativeFocal / anchor.Z;
                Vector4 tint = new(16f / 255, 16f / 255, 0, 1);
                Vector3 a = Vector3.Transform(new Vector3(-width, -3000, 0), rotation);
                Vector3 b = Vector3.Transform(new Vector3(width, -3000, 0), rotation);
                CameraSpaceVertex left = new(anchor + new Vector3(a.X, -a.Y, 0), default, tint);
                CameraSpaceVertex right = new(anchor + new Vector3(b.X, -b.Y, 0), default, tint);
                CameraSpaceTriangleSubmission.Draw(renderer, left, right, new(anchor, default, Vector4.One), view.Width, view.Height, view.Focal, material);
                continue;
            }
            Vector4 strip = new(128f / 255, 128f / 255, 64f / 255, 1);
            CameraSpaceVertex Vertex(int x, int y)
            {
                var local = new Vector3(p.X, p.Y, p.Z) + Vector3.Transform(new Vector3(x, y, 0), rotation);
                return new(view.Transform(draw.Space.World(local)), default, strip);
            }
            var c = Vertex(-width, 0);
            var d = Vertex(width, 0);
            for (int segment = 1; segment <= 8; segment++)
            {
                var a = Vertex(-width, -1000 * segment);
                var b = Vertex(width, -1000 * segment);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
                c = a;
                d = b;
            }
        }
    }
}
