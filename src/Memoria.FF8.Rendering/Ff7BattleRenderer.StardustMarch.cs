using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string StardustMarchDirectory = "ff7/data/battle/special/kueisa/";
    private Ff7BattleEffectModel?[]? stardustMarchModels;
    private Ff7BattleBillboardRenderer?[]? stardustMarchSprites;
    private PcTexture[]? stardustMarchPages;

    private void DrawStardustMarch(ITriangleRenderer renderer, Ff7BattlePrimaryStardustMarchDraw draw, CameraView view)
    {
        if (draw.Resource >= 20)
        {
            stardustMarchSprites ??= new Ff7BattleBillboardRenderer?[5];
            Ff7BattleBillboardRenderer sprite = stardustMarchSprites[draw.Resource - 20] ??= LoadStardustMarchSprite(draw.Resource);
            if (draw.Basis is { } basis)
            {
                Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
                sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, brightness: draw.Weight / 255f, opacity: 128f / 255, axes: axes);
                return;
            }
            DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Weight, 0, 128f / 255);
            return;
        }

        stardustMarchModels ??= new Ff7BattleEffectModel?[19];
        Ff7BattleEffectModel model = stardustMarchModels[draw.Resource] ??= LoadStardustMarchModel(draw.Resource);
        Matrix4x4 transform = draw.Basis!.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource is >= 12 and <= 17 ? 4 : 1);
    }

    private Ff7BattleEffectModel LoadStardustMarchModel(int resource)
    {
        string name = resource switch
        {
            0 => "kueisa.rsd",
            >= 1 and <= 10 => $"soto{resource}.rsd",
            11 => "elec1.rsd",
            >= 12 and <= 17 => $"isi{resource - 11}.rsd",
            18 => "baku1.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Stardust March model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), StardustMarchDirectory, name, vertexScale: 25);
    }

    private Ff7BattleBillboardRenderer LoadStardustMarchSprite(int resource)
    {
        (string file, int frames) = resource switch
        {
            20 => (StardustMarchDirectory + "hikari1.s", 7),
            21 => ("wa.s", 1),
            22 => (StardustMarchDirectory + "maru1.s", 1),
            23 => (StardustMarchDirectory + "bimu1.s", 16),
            24 => (StardustMarchDirectory + "bimu2.s", 8),
            _ => throw new InvalidDataException("Unknown FFVII Stardust March sprite.")
        };
        LgpArchive archive = MagicArchive();
        stardustMarchPages ??= [ReadMagicTexture(archive, "quasar03.tex")];
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, file)), stardustMarchPages, _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != frames)
        {
            throw new InvalidDataException("FFVII Stardust March has an invalid frame count.");
        }
        return sprite;
    }
}
