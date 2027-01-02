using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string IcicleDropDirectory = "ff7/data/battle/special/turara/";
    private readonly Ff7BattleEffectModel?[] icicleModels = new Ff7BattleEffectModel?[4];
    private readonly Ff7BattleBillboardRenderer?[] icicleDebris = new Ff7BattleBillboardRenderer?[2];
    private Ff7BattleBillboardRenderer? icicleImpact;
    private PcTexture[]? icicleDebrisPage;

    private void DrawIcicleDrop(ITriangleRenderer renderer, Ff7BattlePrimaryIcicleDropDraw draw, CameraView view)
    {
        if (draw.Resource == 4)
        {
            icicleImpact ??= LoadBillboard(IcicleDropDirectory + "baku1.s", ["tsurar03.tex"], 16, _ => 0, TriangleBlend.Add);
            DrawBlastSprite(renderer, view, icicleImpact, draw.Position, draw.Frame, 8192, draw.Weight, 0);
            return;
        }

        Ff7BattleEffectModel model = icicleModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), IcicleDropDirectory, draw.Resource == 3 ? "wa.rsd" : $"turara{draw.Resource + 1}.rsd", vertexScale: 25);
        Matrix4x4 basis = draw.Basis!.Matrix;
        basis.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawIcicleDropDebris(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        int index = draw.Resource - 5;
        Ff7BattleBillboardRenderer sprite = icicleDebris[index] ??= ReadIcicleDebris(index);
        byte brightness = (byte)Math.Min(255, 32 * (20 - draw.Age));
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 4096, brightness, (short)draw.Roll);
    }

    private Ff7BattleBillboardRenderer ReadIcicleDebris(int index)
    {
        LgpArchive archive = MagicArchive();
        icicleDebrisPage ??= [ReadMagicTexture(archive, "tsurar01.tex")];
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, $"cry{index + 1}.s")), icicleDebrisPage, _ => 0, TriangleBlend.Add);
        if (sprite.FrameCount != 1)
        {
            throw new InvalidDataException("FFVII Icicle Drop requires the original single-frame debris.");
        }
        return sprite;
    }
}
