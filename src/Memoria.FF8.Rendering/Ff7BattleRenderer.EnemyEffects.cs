using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? smokeShot;
    private Ff7BattleBillboardRenderer[]? smog;

    private void DrawSmokeShot(ITriangleRenderer renderer, Ff7BattleSmokeShotSprite sprite, int frame, CameraView view)
    {
        smokeShot ??= LoadBillboard("ff7/data/battle/special/kemu1/kemu1.s", ["threat.tex"], Ff7BattleSmokeShotEffect.SpriteFrameCount, _ => 0, TriangleBlend.Add);
        smokeShot.Draw(renderer, frame - sprite.StartedAt, view.Transform(sprite.Position.Position), view.Width, view.Height, view.Focal, scale: 2);
    }

    private Ff7BattleBillboardRenderer SmogSheet(int index)
    {
        if (smog is null)
        {
            const string path = "ff7/data/battle/special/sumi/";
            smog =
            [
                LoadBillboard("sumi.s", ["sumi_a00.tex"], 1, _ => 0, TriangleBlend.Add),
                LoadBillboard(path + "hit1.s", ["sumi_a00.tex"], 1, _ => 0, TriangleBlend.Add),
                LoadBillboard(path + "hit21.s", ["sumi_a01.tex"], 8, _ => 0, TriangleBlend.Add),
                LoadBillboard(path + "hit22.s", ["sumi_a01.tex"], 8, _ => 0, TriangleBlend.Add),
                LoadBillboard("hit23.s", ["sumi_a01.tex"], 8, _ => 0, TriangleBlend.Add),
                LoadBillboard("hit24.s", ["sumi_a01.tex"], 8, _ => 0, TriangleBlend.Add)
            ];
        }
        return smog[index];
    }

    private void DrawSmogCloud(ITriangleRenderer renderer, Ff7BattleBraverPoint cloud, int age, CameraView view)
    {
        SmogSheet(1).Draw(renderer, 0, view.Transform(cloud.Position), view.Width, view.Height, view.Focal, Ff7BattleSmogEffect.CloudSize(age) * 400 / 4096f);
    }

    private void DrawSmogSprite(ITriangleRenderer renderer, Ff7BattleSmogSprite sprite, int frame, CameraView view)
    {
        int source = sprite.Velocity is null ? sprite.Variant + 2 : 0;
        int age = sprite.Velocity is null ? frame - sprite.StartedAt : 0;
        SmogSheet(source).Draw(renderer, age, view.Transform(sprite.Position.Position), view.Width, view.Height, view.Focal, sprite.Scale / 4096f);
    }

    private void DrawSmog(ITriangleRenderer renderer, Ff7BattleSmogState effect, CameraView view)
    {
        for (int index = 0; index < effect.Targets.Count; index++)
        {
            int age = effect.Frame - index * 4 - 12;
            if (age is >= 0 and < 30 && effect.Targets[index].Cloud is { } cloud)
            {
                DrawSmogCloud(renderer, cloud, age, view);
            }
        }
        for (int i = 0; i < effect.Sprites.Count; i++)
        {
            DrawSmogSprite(renderer, effect.Sprites[i], effect.Frame, view);
        }
    }
}
