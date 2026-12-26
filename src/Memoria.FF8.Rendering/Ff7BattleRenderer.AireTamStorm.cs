using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string AireTamDirectory = "ff7/data/battle/weapon/weapon4/";
    private Ff7BattleBillboardRenderer? aireTamSmoke;
    private Ff7BattleBillboardRenderer? aireTamSpark;
    private Ff7BattleEffectModel?[]? aireTamModels;

    private void DrawAireTamStormParticles(ITriangleRenderer renderer, Ff7BattlePrimaryAireTamStormParticlesDraw draw, CameraView view)
    {
        bool smoke = draw.Group == 0;
        Ff7BattleBillboardRenderer sprite = smoke
            ? aireTamSmoke ??= LoadBillboard(AireTamDirectory + "smoke_1.s", [AireTamDirectory + "smoke_1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd)
            : aireTamSpark ??= LoadBillboard("houden_1.s", ["houden_1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
        foreach (var item in draw.Pool)
        {
            if (item.Scale == 0)
            {
                continue;
            }
            Vector3 position = new(item.X, item.Y, smoke ? item.Z : draw.SourceZ);
            Vector3 anchor = OffsetTowardCamera(view.Transform(position), item.Scale >> 3);
            sprite.Draw(renderer, item.Frame, anchor, view.Width, view.Height, view.Focal, item.Scale / 4096f, opacity: 128f / 255);
        }
    }

    private void DrawAireTamStormModel(ITriangleRenderer renderer, Ff7BattlePrimaryAireTamStormModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        int index = draw.Model == 2 ? 0 : (draw.Model - 3) % 3 + 1;
        aireTamModels ??= new Ff7BattleEffectModel?[4];
        if (aireTamModels[index] is not { } model)
        {
            string descriptor = index == 0 ? "bomb_1.rsd" : $"rock_{index}.rsd";
            aireTamModels[index] = model = Ff7BattleEffectModel.Read(MagicArchive(), AireTamDirectory, descriptor, vertexScale: 50);
        }
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        if (draw.Model is >= 3 and <= 5)
        {
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 4);
        }
        else
        {
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
        }
    }

    private static void DrawAireTamStormStrip(ITriangleRenderer renderer, Ff7BattlePrimaryAireTamStormStripDraw draw, CameraView view)
    {
        Vector4 center = draw.Layer switch
        {
            0 => new(176, 176, 176, 255),
            1 => new(112, 112, 176, 255),
            _ => new(96, 160, 112, 255)
        };
        Vector4 edge = draw.Layer switch
        {
            0 => new(112, 112, 112, 255),
            1 => new(48, 48, 96, 255),
            _ => new(32, 80, 48, 255)
        };
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector3 position = draw.Position.Position;
        int left = draw.Position.X - draw.HalfWidth;
        int right = draw.Position.X + draw.HalfWidth;
        int top = draw.Position.Y - (draw.Layer == 0 ? 400 : 500);
        CameraSpaceVertex Vertex(int x, int y, Vector4 color) => new(view.Transform(new(x, y, position.Z)), Vector2.Zero, color / 255f);
        CameraSpaceVertex a = Vertex(left, draw.Position.Y, center);
        CameraSpaceVertex b = Vertex(right, draw.Position.Y, center);
        CameraSpaceVertex c = Vertex(left, 0, edge);
        CameraSpaceVertex d = Vertex(right, 0, edge);
        CameraSpaceVertex e = Vertex(left, top, new(0, 0, 0, 255));
        CameraSpaceVertex f = Vertex(right, top, new(0, 0, 0, 255));
        CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
        CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
        CameraSpaceTriangleSubmission.Draw(renderer, e, f, a, view.Width, view.Height, view.Focal, material);
        CameraSpaceTriangleSubmission.Draw(renderer, f, b, a, view.Width, view.Height, view.Focal, material);
    }
}
