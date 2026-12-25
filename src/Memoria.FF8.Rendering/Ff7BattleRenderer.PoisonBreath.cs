using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer?[]? poisonBreathSprites;

    private void DrawPoisonBreath(ITriangleRenderer renderer, Ff7BattlePrimaryPoisonBreathDraw draw, CameraView view)
    {
        poisonBreathSprites ??= new Ff7BattleBillboardRenderer?[6];
        int index = draw.Sprite + (draw.Liquid ? 3 : 0);
        Ff7BattleBillboardRenderer sprites = poisonBreathSprites[index] ??= LoadPoisonBreathSprite(draw.Liquid, draw.Sprite);
        Ff7BattleParticlePoint point = draw.Position;
        Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, 0, view);
        float scale = draw.Sprite == 0 ? 1.5f : draw.Sprite == 2 && !draw.Liquid ? 3 : 2;
        float brightness = draw.Sprite == 0 && !draw.Liquid ? 64f / 255 : 192f / 255;
        float opacity = draw.Sprite == 2 && draw.Liquid ? 1 : 128f / 255;
        sprites.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, scale, brightness: brightness, opacity: opacity);
    }

    private Ff7BattleBillboardRenderer LoadPoisonBreathSprite(bool liquid, int sprite)
    {
        const string gasPath = "ff7/data/battle/special/dokufuki/";
        const string liquidPath = "ff7/data/battle/special/dokueki/";
        if (!liquid)
        {
            return sprite switch
            {
                0 => LoadBillboard(gasPath + "doku1.s", [gasPath + "doku00.tex"], 16, _ => 0, TriangleBlend.Alpha),
                1 => LoadBillboard(gasPath + "baku1.s", [gasPath + "doku01.tex"], 16, _ => 0, TriangleBlend.Alpha),
                2 => LoadBillboard(gasPath + "hit1.s", [gasPath + "doku02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
                _ => throw new InvalidDataException("Unknown FFVII Poison Breath sprite.")
            };
        }
        if (sprite == 2)
        {
            PcTexture atlas = grenadeTexture ?? throw new InvalidOperationException("FFVII Liquid poison requires the shared hitmark atlas.");
            IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(MagicArchive(), liquidPath + "jo_c03.s"));
            if (frames.Count != 8)
            {
                throw new InvalidDataException("FFVII Liquid poison requires eight original impact frames.");
            }
            return new(frames, [atlas], _ => 0, TriangleBlend.Add);
        }
        return sprite switch
        {
            0 => LoadBillboard(liquidPath + "doku1.s", ["doku1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            1 => LoadBillboard(liquidPath + "baku1.s", [liquidPath + "baku1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Liquid poison sprite.")
        };
    }
}
