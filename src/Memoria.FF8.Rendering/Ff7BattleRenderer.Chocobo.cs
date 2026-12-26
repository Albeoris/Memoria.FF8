using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ChocoboFolder = "ff7/data/battle/summon/choco/";
    private const string FatChocoboFolder = "ff7/data/battle/summon/choco2/";
    private Ff7BattleEffectModel? chocoboRing;
    private Ff7BattleBillboardRenderer? chocoboTrail;
    private Ff7BattleBillboardRenderer? chocoboDust;
    private Ff7BattleBillboardRenderer? chocoboEyes;
    private Ff7BattleBillboardRenderer? chocoboStars;
    private Ff7BattleBillboardRenderer? chocoboBoom;

    private Ff7BattleBillboardRenderer ChocoboSmoke(string directory, string texture)
    {
        var magic = MagicArchive();
        var frames = new IReadOnlyList<BattleBillboardQuad>[16];
        for (int index = 0; index < frames.Length; index++)
        {
            string file = index < 9 ? $"smoke_x{index + 1}.s" : $"smoke_{index + 1}.s";
            var sprite = BattleBillboard.Read(Ff7BattleEffectModel.ReadMember(magic, directory, file));
            if (sprite.Count != 1)
            {
                throw new InvalidDataException("A Chocobo smoke sheet must contain one frame.");
            }
            frames[index] = sprite[0];
        }
        return new(frames, [ReadMagicTexture(magic, texture)], _ => 0, TriangleBlend.AlphaAdd);
    }

    private void DrawChocobo(ITriangleRenderer renderer, Ff7BattlePrimaryChocoboDraw draw, CameraView view)
    {
        float scale = draw.Scale / 4096f;
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        if (draw.Fat)
        {
            if (draw.Resource == 18)
            {
                DrawScreenPulse(renderer, 0, 0, 0, view, 255);
                return;
            }
            if (draw.Resource == 17)
            {
                if (shadow is not null && draw.Weight < 4096)
                {
                    Matrix4x4 shape = Matrix4x4.CreateScale(scale, 1, scale) * Matrix4x4.CreateTranslation(position);
                    DrawGroundShadow(renderer, shadow, shape, Ff7BattleStageFade.Alpha((short)draw.Weight), view);
                }
                return;
            }
            if (draw.Resource == 0)
            {
                chocoboRing ??= Ff7BattleEffectModel.Read(MagicArchive(), FatChocoboFolder, "ring_1.rsd", vertexScale: 200);
                var model = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(position);
                byte weight = Ff7BattleStageFade.Alpha((short)draw.Weight);
                DrawModel(renderer, chocoboRing.Mesh, chocoboRing.Textures, model, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), effectBlendMode: 1);
                return;
            }
            chocoboDust ??= ChocoboSmoke(FatChocoboFolder, "debucho.tex");
            chocoboDust.Draw(renderer, draw.Resource - 1, view.Transform(position), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
            return;
        }

        if (draw.Resource == 18)
        {
            chocoboBoom ??= new([[new(0, 0, -128, -96, 0, 0, 0x8D, 0x3FF0, 255, 191)]], [ReadMagicTexture(MagicArchive(), "boom_a.tex")], _ => 0);
            chocoboBoom.Draw(renderer, 0, new(0, 0, view.NativeFocal * 8), view.Width, view.Height, view.Focal, scale);
            return;
        }
        if (draw.Resource == 17)
        {
            chocoboEyes ??= LoadBillboard("eye_1.s", ["chocob03.tex"], 8, _ => 0);
            chocoboEyes.Draw(renderer, draw.Frame, view.Transform(position), view.Width, view.Height, view.Focal, scale);
            return;
        }
        if (draw.Resource == 16)
        {
            chocoboStars ??= LoadBillboard(ChocoboFolder + "stars.s", ["chocob01.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
            chocoboStars.Draw(renderer, 0, view.Transform(position), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
            return;
        }
        chocoboTrail ??= ChocoboSmoke(ChocoboFolder, "chocob00.tex");
        chocoboTrail.Draw(renderer, draw.Resource, view.Transform(position), view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
    }
}
