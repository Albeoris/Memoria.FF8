using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string AbnormalBreathDirectory = "ff7/data/battle/special/pink/";
    private Ff7BattleEffectModel? abnormalBreathWind;
    private Ff7BattleEffectModel? abnormalBreathLight;
    private Ff7BattleBillboardRenderer? abnormalBreathBubbles;
    private Ff7BattleBillboardRenderer? abnormalBreathStars;
    private Ff7BattleBillboardRenderer? abnormalBreathHearts;
    private PcTexture[]? abnormalBreathPage;

    private void DrawAbnormalBreath(ITriangleRenderer renderer, Ff7BattlePrimaryAbnormalBreathDraw draw, CameraView view)
    {
        switch (draw.Resource)
        {
            case 0:
                abnormalBreathWind ??= Ff7BattleEffectModel.Read(MagicArchive(), AbnormalBreathDirectory, "suna2.rsd", vertexScale: 25);
                int intensity = Math.Min(8, Math.Min(draw.Age, 46 - draw.Age));
                Matrix4x4 basis = draw.Basis!.Matrix;
                basis.Translation = draw.Position.Position;
                DrawModel(renderer, abnormalBreathWind.Mesh, abnormalBreathWind.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, (byte)Math.Min(255, intensity * 32)), effectBlendMode: 1);
                break;
            case 1:
                abnormalBreathLight ??= Ff7BattleEffectModel.Read(MagicArchive(), AbnormalBreathDirectory, "hikari.rsd", vertexScale: 25);
                DrawCameraEffectModel(renderer, view, abnormalBreathLight, draw.Basis!.Matrix, view.Transform(draw.Position.Position), Ff7BattleStageFade.Alpha((short)(draw.Age * 100)), 1, cull: false);
                break;
            case 2:
                abnormalBreathBubbles ??= LoadAbnormalBreathSprite("maru.s");
                foreach (Ff7BattleBreathSpiralPoint bubble in draw.Bubbles)
                {
                    Ff7BattleParticlePoint point = draw.BubblePosition(bubble);
                    DrawBreathParticle(renderer, view, abnormalBreathBubbles, point, 2048 + 64 * bubble.Age, 25 - bubble.Age);
                }
                break;
            case 3:
                foreach (Ff7BattleAbnormalBreathSpark spark in draw.Sparks)
                {
                    Ff7BattleBillboardRenderer sprite = spark.Heart
                        ? abnormalBreathHearts ??= LoadAbnormalBreathSprite("heart.s")
                        : abnormalBreathStars ??= LoadBillboard(AbnormalBreathDirectory + "tama.s", [AbnormalBreathDirectory + "tama.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
                    DrawBreathParticle(renderer, view, sprite, spark.Position, spark.Heart ? 4096 : 2048, 30 - spark.Age);
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Abnormal Breath resource.");
        }
    }

    private Ff7BattleBillboardRenderer LoadAbnormalBreathSprite(string name)
    {
        LgpArchive archive = MagicArchive();
        abnormalBreathPage ??= [ReadMagicTexture(archive, "pink00.tex")];
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, AbnormalBreathDirectory + name)), abnormalBreathPage, _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != 1)
        {
            throw new InvalidDataException("FFVII Abnormal Breath requires single-frame sprites.");
        }
        return sprite;
    }

    private static void DrawBreathParticle(ITriangleRenderer renderer, CameraView view, Ff7BattleBillboardRenderer sprite, Ff7BattleParticlePoint point, int scale, int remaining)
    {
        Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, 0, view);
        sprite.Draw(renderer, 0, position, view.Width, view.Height, view.Focal, scale / 4096f, brightness: Math.Min(255, remaining * 32) / 255f, opacity: 128f / 255);
    }
}
