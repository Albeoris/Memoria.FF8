using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string JammerPath = "ff7/data/battle/special/jammer2/";
    private const string ExtinguishPath = "ff7/data/battle/special/jammer/";
    private const string BigSoundPath = "ff7/data/battle/special/daionpa/";
    private Ff7BattleEffectModel?[]? jammerModels;
    private Ff7BattleBillboardRenderer?[]? jammerSprites;
    private PcTexture?[]? jammerPages;

    private void DrawJammerModel(ITriangleRenderer renderer, Ff7BattlePrimaryJammerModelDraw draw, CameraView view)
    {
        jammerModels ??= new Ff7BattleEffectModel?[5];
        int index = draw.Extinguish ? 4 : (draw.BigSound ? 2 : 0) + (draw.Rainbow ? 1 : 0);
        string directory = draw.Extinguish ? ExtinguishPath : draw.BigSound ? BigSoundPath : JammerPath;
        Ff7BattleEffectModel model = jammerModels[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, draw.Rainbow ? "nizi.rsd" : "hikari.rsd", vertexScale: 25);
        Vector3 position = draw.Rainbow ? draw.Position.Position with { Y = -draw.Position.Y } : view.Transform(draw.Position.Position);
        DrawCameraEffectModel(renderer, view, model, draw.Basis.Matrix, position, draw.Weight, 1, cull: false);
    }

    private void DrawJammerSprite(ITriangleRenderer renderer, Ff7BattlePrimaryJammerSpriteDraw draw, CameraView view)
    {
        jammerSprites ??= new Ff7BattleBillboardRenderer?[40];
        int offset = draw.Extinguish ? 30 : draw.BigSound ? 17 : 0;
        Ff7BattleBillboardRenderer sprite = jammerSprites[draw.Resource - 2 + offset] ??= LoadJammerSprite(draw.Resource, draw.BigSound, draw.Extinguish);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Resource < 9 ? 5120 : 6144, draw.Brightness, draw.Roll, 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadJammerSprite(int resource, bool bigSound, bool extinguish)
    {
        string directory = extinguish ? ExtinguishPath : JammerPath;
        int firstPage = extinguish ? 5 : 0;
        (string sprite, int page, string texture, int frames) = (bigSound, resource) switch
        {
            (true, >= 2 and <= 8) => (BigSoundPath + $"onpa{resource - 1}.s", 3, "jam00.tex", 1),
            (true, >= 9 and <= 11) => (BigSoundPath + $"hikari{resource - 8}.s", 3, "jam00.tex", 6),
            (true, >= 12 and <= 14) => (BigSoundPath + $"baku{resource - 11}.s", 4, "jam01.tex", 16),
            (false, >= 2 and <= 8) => (directory + $"onpa{resource - 1}.s", firstPage, directory + "jamma00.tex", 1),
            (false, >= 9 and <= 11) => (directory + $"hikari{resource - 8}.s", firstPage + 1, directory + "jamma01.tex", 6),
            (false, >= 12 and <= 18) => ((resource < 15 ? JammerPath : "") + $"baku{resource - 11}.s", 2, "jamma03.tex", 16),
            _ => throw new InvalidDataException("Unknown FFVII Materia-jammer sprite.")
        };
        jammerPages ??= new PcTexture?[7];
        PcTexture atlas = jammerPages[page] ??= ReadMagicTexture(MagicArchive(), texture);
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> strip = BattleBillboard.Read(Read(MagicArchive(), sprite));
        if (strip.Count != frames)
        {
            throw new InvalidDataException("FFVII Materia-jammer has an invalid frame count.");
        }
        return new(strip, [atlas], _ => 0, TriangleBlend.AlphaAdd);
    }
}
