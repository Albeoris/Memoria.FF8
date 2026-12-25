using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FascinationDirectory = "ff7/data/battle/special/yuwaku/";
    private Ff7BattleEffectModel?[]? fascinationModels;
    private Ff7BattleBillboardRenderer?[]? fascinationSprites;
    private PcTexture? fascinationSparkPage;

    private void DrawFascination(ITriangleRenderer renderer, Ff7BattlePrimaryFascinationModelDraw draw, CameraView view)
    {
        fascinationModels ??= new Ff7BattleEffectModel?[8];
        Ff7BattleEffectModel model = fascinationModels[draw.Model] ??= LoadFascinationModel(draw.Model);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
    }

    private Ff7BattleEffectModel LoadFascinationModel(int model)
    {
        string descriptor = model switch
        {
            0 => "soto.rsd",
            1 => "harto.rsd",
            >= 2 and <= 7 => $"harto{model - 1}.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Fascination model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), FascinationDirectory, descriptor, vertexScale: 25);
    }

    private void DrawFascination(ITriangleRenderer renderer, Ff7BattlePrimaryFascinationSpriteDraw draw, CameraView view)
    {
        fascinationSprites ??= new Ff7BattleBillboardRenderer?[5];
        Ff7BattleBillboardRenderer sprites = fascinationSprites[draw.Sprite - 8] ??= LoadFascinationSprite(draw.Sprite);
        Ff7BattleParticlePoint point = draw.Position;
        Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, 0, view);
        bool hit = draw.Sprite == 12;
        sprites.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, hit ? 1 : 2, brightness: hit ? 128f / 255 : 1, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadFascinationSprite(int sprite)
    {
        if (sprite == 12)
        {
            return LoadBillboard(FascinationDirectory + "hit1.s", ["yuwaku02.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
        }
        LgpArchive archive = MagicArchive();
        fascinationSparkPage ??= ReadMagicTexture(archive, "yuwaku03.tex");
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(archive, sprite == 8 ? FascinationDirectory + "kira2.s" : $"kira{sprite - 6}.s"));
        if (frames.Count != 6)
        {
            throw new InvalidDataException("FFVII Fascination requires six original spark frames.");
        }
        return new(frames, [fascinationSparkPage], _ => 0, TriangleBlend.AlphaAdd);
    }
}
