using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string NapalmDirectory = "ff7/data/battle/special/naparm/";
    private Ff7BattleEffectModel? napalmMissile;
    private Ff7BattleEffectModel? napalmDome;
    private Ff7BattleEffectModel? napalmBlast;
    private Ff7BattleEffectModel? napalmFlash;
    private Ff7BattleEffectModel? napalmRing;
    private Ff7BattleBillboardRenderer? napalmExhaust;
    private Ff7BattleBillboardRenderer? napalmSmoke;
    private Ff7BattleBillboardRenderer? napalmTrail;
    private Ff7BattleBillboardRenderer? napalmSpark;
    private Ff7BattleBillboardRenderer? napalmCloud;
    private Ff7BattleBillboardRenderer? napalmFragments;

    private void DrawNapalmMesh(ITriangleRenderer renderer, Ff7BattlePrimaryNapalmMeshDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Model switch
        {
            0 => napalmMissile ??= Ff7BattleEffectModel.Read(MagicArchive(), NapalmDirectory, "misa.rsd", vertexScale: 25),
            2 => napalmDome ??= Ff7BattleEffectModel.Read(MagicArchive(), NapalmDirectory, "sindom1.rsd", vertexScale: 25),
            3 => napalmBlast ??= Ff7BattleEffectModel.Read(MagicArchive(), NapalmDirectory, "baku11.rsd", vertexScale: 25),
            4 => napalmFlash ??= Ff7BattleEffectModel.Read(MagicArchive(), NapalmDirectory, "hikari.rsd", vertexScale: 25),
            6 => napalmRing ??= Ff7BattleEffectModel.Read(MagicArchive(), NapalmDirectory, "wa.rsd", vertexScale: 25),
            _ => throw new InvalidDataException("FFVII Napalm has an unknown model.")
        };
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Alpha), effectBlendMode: 1);
    }

    private void DrawNapalmSprite(ITriangleRenderer renderer, Ff7BattlePrimaryNapalmSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            7 => napalmExhaust ??= LoadBillboard(NapalmDirectory + "hunsya.s", ["napalm02.tex"], 3, _ => 0, TriangleBlend.AlphaAdd),
            8 => napalmSmoke ??= LoadBillboard(NapalmDirectory + "kemu11.s", ["napalm03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            9 => napalmTrail ??= LoadBillboard(NapalmDirectory + "kemu2.s", ["napalm02.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            11 => napalmCloud ??= LoadBillboard(NapalmDirectory + "enmaku.s", ["napalm01.tex"], 6, _ => 0, TriangleBlend.AlphaAdd),
            12 => napalmFragments ??= LoadBillboard(NapalmDirectory + "hahen1.s", ["napalm02.tex"], 7, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("FFVII Napalm has an unknown sprite.")
        };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Brightness, draw.Roll, 128f / 255);
    }

    private void DrawNapalmSpark(ITriangleRenderer renderer, Ff7BattleWaveSparkDraw draw, CameraView view)
    {
        napalmSpark ??= LoadBillboard(NapalmDirectory + "kemu3.s", ["napalm02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
        DrawBlastSprite(renderer, view, napalmSpark, draw.Position, draw.Frame, 6144, (byte)(128 - draw.Frame * 8), 0, 128f / 255);
    }
}
