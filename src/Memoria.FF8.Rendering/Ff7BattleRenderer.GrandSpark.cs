using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string GrandSparkDirectory = "ff7/data/battle/special/jibasiri/";
    private const string SwampShootDirectory = "ff7/data/battle/special/geki1/";
    private Ff7BattleEffectModel? swampShootTrail;
    private Ff7BattleBillboardRenderer? swampShootBurst;
    private Ff7BattleBillboardRenderer? swampShootImpact;
    private Ff7BattleBillboardRenderer? swampShootShards;
    private Ff7BattleBillboardRenderer? swampShootSmoke;
    private PcTexture[]? swampShootPage;
    private Ff7BattleEffectModel? grandSparkTrail;
    private Ff7BattleEffectModel? grandSparkBlast;
    private Ff7BattleBillboardRenderer? grandSparkShards;
    private Ff7BattleBillboardRenderer? grandSparkBurst;
    private Ff7BattleBillboardRenderer? grandSparkSmoke;

    private void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattlePrimaryGrandSparkModelDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw switch
        {
            { Swamp: true } => swampShootTrail ??= Ff7BattleEffectModel.Read(MagicArchive(), SwampShootDirectory, "geki1.rsd", vertexScale: 25),
            { Blast: true } => grandSparkBlast ??= Ff7BattleEffectModel.Read(MagicArchive(), GrandSparkDirectory, "baku11.rsd", vertexScale: 25),
            _ => grandSparkTrail ??= Ff7BattleEffectModel.Read(MagicArchive(), GrandSparkDirectory, "geki1.rsd", vertexScale: 25)
        };
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Alpha), effectBlendMode: 1);
    }

    private void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattlePrimaryGrandSparkSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw switch
        {
            { Smoke: true } => swampShootSmoke ??= LoadSwampShootSprite("kemu1.s", 8),
            { Swamp: true } => swampShootShards ??= LoadSwampShootSprite("hahen1.s", 20),
            _ => grandSparkShards ??= LoadBillboard(GrandSparkDirectory + "hahen1.s", ["ji00.tex"], 20, _ => 0, TriangleBlend.AlphaAdd)
        };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, !draw.Smoke && draw.Frame < 4 ? 5120 : 8192, draw.Brightness, draw.Roll, 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadSwampShootSprite(string name, int count)
    {
        LgpArchive archive = MagicArchive();
        swampShootPage ??= [ReadMagicTexture(archive, SwampShootDirectory + "geki00.tex")];
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, SwampShootDirectory + name)), swampShootPage, _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != count)
        {
            throw new InvalidDataException("FFVII Swamp Shoot has an invalid fragment sheet.");
        }
        return sprite;
    }

    private void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        bool swamp = draw.Bank == Ff7BattleBillboardBank.SwampShoot;
        bool burst = draw.Resource == (swamp ? 1 : 2);
        Ff7BattleBillboardRenderer sprite = (swamp, burst) switch
        {
            (true, true) => swampShootBurst ??= LoadBillboard(SwampShootDirectory + "baku1.s", [SwampShootDirectory + "geki01.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            (true, false) => swampShootImpact ??= LoadSharedHitmarkBillboard(SwampShootDirectory + "jo_c01.s", 8),
            (false, true) => grandSparkBurst ??= LoadBillboard(GrandSparkDirectory + "baku1.s", ["ji01.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            (false, false) => grandSparkSmoke ??= LoadSharedHitmarkBillboard(GrandSparkDirectory + "kemu1.s", 8)
        };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 8192, 255, 0, burst ? 128f / 255 : 1);
    }

    private static void DrawGrandSpark(ITriangleRenderer renderer, Ff7BattlePrimaryGrandSparkFlashDraw draw, CameraView view)
    {
        DrawScreenPulse(renderer, draw.Red, 0, 0, view);
    }
}
