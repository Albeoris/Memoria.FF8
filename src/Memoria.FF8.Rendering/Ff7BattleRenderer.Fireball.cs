using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FireballPath = "ff7/data/battle/special/kaen/";
    private const string FireShellPath = "ff7/data/battle/special/kaen2/";
    private const string GasPath = "ff7/data/battle/special/gas/";
    private Ff7BattleEffectModel?[]? fireballModels;
    private Ff7BattleBillboardRenderer?[]? fireballSprites;

    private static (int Index, string Directory) FireballAssets(Ff7BattleBillboardBank bank)
    {
        return bank switch
        {
            Ff7BattleBillboardBank.Fireball => (0, FireballPath),
            Ff7BattleBillboardBank.FireShell => (1, FireShellPath),
            Ff7BattleBillboardBank.Gas => (2, GasPath),
            _ => throw new InvalidDataException("Unknown FFVII projectile resource bank.")
        };
    }

    private void DrawFireballMesh(ITriangleRenderer renderer, Ff7BattlePrimaryFireballMeshDraw draw, CameraView view)
    {
        fireballModels ??= new Ff7BattleEffectModel?[24];
        (int bank, string directory) = FireballAssets(draw.Bank);
        int index = draw.Model + bank * 8;
        Ff7BattleEffectModel model = fireballModels[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, $"soto{draw.Model + 1}.rsd", vertexScale: 25);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
    }

    private void DrawFireballSprite(ITriangleRenderer renderer, Ff7BattlePrimaryFireballSpriteDraw draw, CameraView view)
    {
        int scale = draw.Resource == 12 ? draw.Frame < 4 ? 5120 : 8192 : 4096;
        Ff7BattleBillboardRenderer sprite = FireballSprite(draw.Resource, draw.Bank);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, scale, draw.Brightness, draw.Roll, 128f / 255);
    }

    private void DrawFireballBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        bool shell = draw.Bank == Ff7BattleBillboardBank.FireShell;
        int scale = draw.Resource == (shell ? 8 : 11) ? 8192 : 12288;
        DrawBlastSprite(renderer, view, FireballSprite(draw.Resource, draw.Bank), draw.Position, draw.Frame, scale, 255, 0, 128f / 255);
    }

    private Ff7BattleBillboardRenderer FireballSprite(int resource, Ff7BattleBillboardBank bank)
    {
        fireballSprites ??= new Ff7BattleBillboardRenderer?[15];
        (int offset, string directory) = FireballAssets(bank);
        int index = resource - 8 + offset * 5;
        return fireballSprites[index] ??= LoadFireballSprite(resource, directory, bank);
    }

    private Ff7BattleBillboardRenderer LoadFireballSprite(int resource, string directory, Ff7BattleBillboardBank bank)
    {
        bool gas = bank == Ff7BattleBillboardBank.Gas;
        bool shell = bank == Ff7BattleBillboardBank.FireShell;
        string texture = gas ? "gas02.tex" : directory + "kaen202.tex";
        return (shell, resource) switch
        {
            (_, 9) when gas => LoadSharedHitmarkBillboard(directory + "jo_c05.s", 8, TriangleBlend.AlphaAdd),
            (_, 10) when gas => LoadBillboard(directory + "baku1.s", ["gas03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            (false, 8) or (true, 9) => LoadBillboard(directory + "hikari1.s", [texture], 1, _ => 0, TriangleBlend.AlphaAdd),
            (false, 9) or (true, 10) => LoadBillboard(directory + "hit1.s", [texture], 8, _ => 0, TriangleBlend.AlphaAdd),
            (false, 10) => LoadSharedHitmarkBillboard(directory + "jo_c02.s", 8, TriangleBlend.AlphaAdd),
            (false, 11) or (true, 8) => LoadBillboard(directory + "hassya1.s", [texture], 8, _ => 0, TriangleBlend.AlphaAdd),
            (true, 11) => LoadBillboard(directory + "baku1.s", ["kaen203.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            (_, 12) => LoadBillboard(directory + "hahen.s", [texture], 20, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Fireball sprite.")
        };
    }
}
