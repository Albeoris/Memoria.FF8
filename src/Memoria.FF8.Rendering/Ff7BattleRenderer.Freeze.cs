using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FreezeDirectory = "ff7/data/battle/magic/freeze/";
    private Ff7BattleBillboardRenderer? freezeSnow;
    private Ff7BattleBillboardRenderer? freezeMist;
    private Ff7BattleEffectModel? freezeCrystal;
    private Ff7BattleEffectModel? freezeBase;
    private Ff7BattleEffectModel? freezeBreeze;
    private Ff7BattleEffectModel? freezeRing;
    private Ff7BattleEffectModel? freezeLight;
    private Vector3[]? freezeLightPositions;

    private void DrawFreezeSprite(ITriangleRenderer renderer, Ff7BattlePrimaryFreezeSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            0 => freezeSnow ??= LoadBillboard(FreezeDirectory + "snow_1.s", ["freeze02.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            6 => freezeMist ??= LoadBillboard(FreezeDirectory + "smoke_1.s", ["freeze02.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("FFVII Freeze has an unknown billboard.")
        };
        Vector3 anchor = SpriteAnchor(draw.X, draw.Y, draw.Z, 0, view);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }

    private void DrawFreezeMesh(ITriangleRenderer renderer, Ff7BattlePrimaryFreezeMeshDraw draw, CameraView view)
    {
        if (draw.Resource == 8)
        {
            freezeLight ??= Ff7BattleEffectModel.Read(MagicArchive(), FreezeDirectory, "light_1.rsd", vertexScale: 400);
            Vector3 point = view.Transform(draw.Position.Position);
            if (point.Z > 0)
            {
                float projection = view.NativeFocal / point.Z;
                Vector3 anchor = new((int)(point.X * projection) * 32, (int)(point.Y * projection) * 32, view.NativeFocal * 32);
                DrawBillboardLight(renderer, view, freezeLight, ref freezeLightPositions, anchor, draw.Scale / 4096f, draw.Weight);
            }
            return;
        }
        Ff7BattleEffectModel model = draw.Resource switch
        {
            1 or 2 => freezeCrystal ??= Ff7BattleEffectModel.Read(MagicArchive(), FreezeDirectory, "ice_1.rsd", vertexScale: 400),
            3 or 4 => freezeBase ??= Ff7BattleEffectModel.Read(MagicArchive(), FreezeDirectory, "icebase.rsd", vertexScale: 400),
            5 => freezeBreeze ??= Ff7BattleEffectModel.Read(MagicArchive(), FreezeDirectory, "breeze_1.rsd", vertexScale: 400),
            7 => freezeRing ??= Ff7BattleEffectModel.Read(MagicArchive(), FreezeDirectory, "ring_2.rsd", vertexScale: 400),
            _ => throw new InvalidDataException("FFVII Freeze has an unknown model.")
        };
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f, draw.VerticalScale / 4096f, draw.Scale / 4096f) * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource is 1 or 3 ? 4 : 1);
    }
}
