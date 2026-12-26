using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BerserkDirectory = "ff7/data/battle/magic/barsac/";
    private Ff7BattleEffectModel? sleepelModel;
    private Ff7BattleEffectModel? silenceModel;
    private Ff7BattleEffectModel? sunCardModel;
    private Ff7BattleEffectModel? berserkModel;
    private Ff7BattleBillboardRenderer? sleepelParticles;
    private Ff7BattleBillboardRenderer? berserkSmoke;
    private Ff7BattleBillboardRenderer? berserkLightning;

    private void DrawStatusMesh(ITriangleRenderer renderer, Ff7BattlePrimaryStatusMeshDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Family switch
        {
            Ff7BattlePrimaryFamily.Sleepel when draw.Model == 0 => sleepelModel ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/magic/slipl", "slipl.rsd", vertexScale: 25),
            Ff7BattlePrimaryFamily.Silence when draw.Card && draw.Model is 0 or 1 => sunCardModel ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/special/dia2", "sailess.rsd", vertexScale: 25),
            Ff7BattlePrimaryFamily.Silence when draw.Model is 0 or 1 => silenceModel ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/magic/sailess", "sailess.rsd", vertexScale: 25),
            Ff7BattlePrimaryFamily.Berserk when draw.Model == 0 => berserkModel ??= Ff7BattleEffectModel.Read(MagicArchive(), BerserkDirectory, "barsac_1.rsd", vertexScale: 100),
            _ => throw new InvalidDataException("FFVII status magic has an unsupported model.")
        };
        int mode = draw.Family == Ff7BattlePrimaryFamily.Silence && draw.Model == 0 ? 4 : 1;
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), nativeUvOffset: draw.UvOffset, effectBlendMode: mode);
    }

    private void DrawSleepelParticle(ITriangleRenderer renderer, Ff7BattlePrimarySleepelParticleDraw draw, CameraView view)
    {
        if (sleepelParticles is null)
        {
            PcTexture texture = cureTexture ?? throw new InvalidOperationException("FFVII Sleepel requires the shared battle texture.");
            IReadOnlyList<BattleBillboardQuad>[] frames = new IReadOnlyList<BattleBillboardQuad>[7];
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = [new(0, 0, -16, -32, (short)(32 * i), 0, 0x3B, 0x79C7, 31, 31)];
            }
            sleepelParticles = new(frames, [texture], _ => 0, TriangleBlend.Add);
        }
        Ff7BattleBraverPoint point = draw.Position;
        Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, draw.Scale >> 4, view);
        sleepelParticles.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }

    private void DrawBerserkSprite(ITriangleRenderer renderer, Ff7BattlePrimaryBerserkSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Smoke
            ? berserkSmoke ??= LoadBillboard(BerserkDirectory + "smoke_1.s", [BerserkDirectory + "smoke_1.tex"], 14, _ => 0, TriangleBlend.AlphaAdd)
            : berserkLightning ??= LoadBillboard(BerserkDirectory + "elec_1.s", [BerserkDirectory + "elec_1.tex"], 4, _ => 0, TriangleBlend.AlphaAdd);
        Vector3 anchor = SpriteAnchor(draw.X, draw.Y, draw.Z, draw.Radius, view);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, (draw.Smoke ? 0x1500 : 0x2500) / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }
}
