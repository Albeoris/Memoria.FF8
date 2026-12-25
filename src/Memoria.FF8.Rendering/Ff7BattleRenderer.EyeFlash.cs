using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer?[]? eyeFlashSprites;

    private void DrawEyeFlash(ITriangleRenderer renderer, Ff7BattlePrimaryEyeFlashDraw draw, CameraView view)
    {
        if (draw.Part == Ff7BattleEyeFlashPart.Pulse)
        {
            byte red = draw.Family == Ff7BattlePrimaryFamily.BlueEyeFlash ? (byte)0 : draw.Weight;
            byte green = draw.Family == Ff7BattlePrimaryFamily.EyeFlash ? draw.Weight : (byte)0;
            byte blue = draw.Family == Ff7BattlePrimaryFamily.RedEyeFlash ? (byte)0 : draw.Weight;
            DrawScreenPulse(renderer, red, green, blue, view);
            return;
        }
        (int index, string path) = draw.Family switch
        {
            Ff7BattlePrimaryFamily.EyeFlash => (0, "ff7/data/battle/special/hikari/"),
            Ff7BattlePrimaryFamily.BlueEyeFlash => (2, "ff7/data/battle/special/hikari2/"),
            Ff7BattlePrimaryFamily.RedEyeFlash => (4, "ff7/data/battle/special/hikari3/"),
            _ => throw new InvalidDataException("FFVII eye flash has an unknown palette.")
        };
        bool hit = draw.Part == Ff7BattleEyeFlashPart.Hit;
        eyeFlashSprites ??= new Ff7BattleBillboardRenderer?[6];
        Ff7BattleBillboardRenderer sprite = eyeFlashSprites[index + (hit ? 1 : 0)] ??= LoadBillboard(path + (hit ? "hit1.s" : "hikari1.s"), [path + (hit ? "hit1.tex" : "hikari1.tex")], hit ? 8 : 6, _ => 0, TriangleBlend.Add);
        Vector3 anchor = view.Transform(draw.Position.Position);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f);
    }
}
