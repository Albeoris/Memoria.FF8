using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string EmeraldLaserDirectory = "ff7/data/battle/weapon/beam1/";
    private Ff7BattleEffectModel?[]? emeraldLaserModels;
    private Ff7BattleBillboardRenderer? emeraldLaserHit;
    private Ff7BattleBillboardRenderer? emeraldLaserBubble;

    private void DrawEmeraldLaserModel(ITriangleRenderer renderer, Ff7BattlePrimaryEmeraldLaserModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        emeraldLaserModels ??= new Ff7BattleEffectModel?[4];
        bool energy = draw.Model >= 4;
        if (emeraldLaserModels[draw.Model - 2] is not { } model)
        {
            string descriptor = energy ? $"energy{draw.Model - 3}.rsd" : $"beam{draw.Model - 1}.rsd";
            emeraldLaserModels[draw.Model - 2] = model = Ff7BattleEffectModel.Read(MagicArchive(), EmeraldLaserDirectory, descriptor, vertexScale: energy ? 50 : 25);
        }
        Matrix4x4 transform = draw.Basis.Matrix;
        if (energy)
        {
            Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.DepthOffset);
            DrawCameraEffectModel(renderer, view, model, transform, anchor, draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawEmeraldLaserSprite(ITriangleRenderer renderer, Ff7BattlePrimaryEmeraldLaserSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource == 0
            ? emeraldLaserBubble ??= LoadBillboard(EmeraldLaserDirectory + "awa_1.s", [EmeraldLaserDirectory + "awa_1.tex"], 1, _ => 0, TriangleBlend.AlphaAdd)
            : emeraldLaserHit ??= LoadBillboard(EmeraldLaserDirectory + "hit_1.s", [EmeraldLaserDirectory + "hit_1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd, paletteOverride: 0);
        Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.Scale >> 3);
        Vector3? tint = draw.Gold ? new Vector3(255, 224, 64) / 255 : null;
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255, tint: tint);
    }
}
