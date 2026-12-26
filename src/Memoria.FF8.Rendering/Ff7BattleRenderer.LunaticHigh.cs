using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string LunaticHighDirectory = "ff7/data/battle/limit2/lunatic/";
    private Ff7BattleBillboardRenderer? lunaticHighSmoke;
    private Ff7BattleEffectModel? lunaticHighOuter;
    private Ff7BattleEffectModel? lunaticHighInner;

    private void DrawLunaticHigh(ITriangleRenderer renderer, Ff7BattlePrimaryLunaticHighDraw draw, CameraView view)
    {
        if (draw.Resource == 0)
        {
            lunaticHighSmoke ??= LoadBillboard(LunaticHighDirectory + "smoke_1.s", [LunaticHighDirectory + "smoke_1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            foreach (Ff7BattleLunaticSmoke smoke in draw.Smoke)
            {
                if (smoke.Scale > 0)
                {
                    Ff7BattleParticlePoint point = smoke.Position;
                    Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, smoke.Scale >> 3, view);
                    lunaticHighSmoke.Draw(renderer, smoke.Frame, anchor, view.Width, view.Height, view.Focal, smoke.Scale / 4096f, opacity: 128f / 255);
                }
            }
            return;
        }
        if (draw.Weight == 0)
        {
            return;
        }
        Ff7BattleEffectModel model = draw.Resource == 1
            ? lunaticHighOuter ??= Ff7BattleEffectModel.Read(MagicArchive(), LunaticHighDirectory, "power_1.rsd", 50)
            : lunaticHighInner ??= Ff7BattleEffectModel.Read(MagicArchive(), LunaticHighDirectory, "power_2.rsd", 25);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f);
        transform.Translation = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), nativeUvOffset: (ushort)((draw.Frame & 1) << 7), effectBlendMode: 1);
    }
}
