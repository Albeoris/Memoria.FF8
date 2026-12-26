using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string WaterballDirectory = "ff7/data/battle/special/mizufuki/";
    private readonly Ff7BattleBillboardRenderer?[] waterballSprites = new Ff7BattleBillboardRenderer?[10];
    private Ff7BattleEffectModel? waterballBase;
    private PcTexture[]? waterballDrops;

    private void DrawWaterball(ITriangleRenderer renderer, Ff7BattlePrimaryWaterballDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        if (draw.Resource == 0)
        {
            waterballBase ??= Ff7BattleEffectModel.Read(MagicArchive(), WaterballDirectory, "nemoto.rsd", vertexScale: 25);
            Matrix4x4 basis = draw.Basis!.Matrix;
            basis.Translation = draw.Position.Position;
            DrawModel(renderer, waterballBase.Mesh, waterballBase.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }

        Ff7BattleBillboardRenderer sprite = waterballSprites[draw.Resource] ??= draw.Resource switch
        {
            1 => LoadBillboard(WaterballDirectory + "hassya.s", ["doku03.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            2 => WaterballDrop("doku1.s", 12),
            3 => LoadBillboard("doku2.s", [WaterballDirectory + "doku01.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            4 => LoadBillboard(WaterballDirectory + "baku1.s", [WaterballDirectory + "doku02.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            5 => LoadSharedHitmarkBillboard(WaterballDirectory + "jo_c05.s", 8),
            7 => WaterballDrop("snow2.s", 1),
            9 => WaterballDrop("tama.s", 1),
            _ => throw new InvalidDataException("Unknown FFVII Waterball layer.")
        };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Weight, 0, draw.Resource == 5 ? 1 : 128f / 255);
    }

    private Ff7BattleBillboardRenderer WaterballDrop(string name, int frames)
    {
        LgpArchive archive = MagicArchive();
        waterballDrops ??= [ReadMagicTexture(archive, WaterballDirectory + "doku00.tex")];
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, WaterballDirectory + name)), waterballDrops, _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != frames)
        {
            throw new InvalidDataException("FFVII Waterball differs from its native callback duration.");
        }
        return sprite;
    }
}
