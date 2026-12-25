using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FlareDirectory = "ff7/data/battle/magic/flea/";
    private Ff7BattleFlareTables? flareTables;
    private Ff7BattleBillboardRenderer? flareParticles;
    private Ff7BattleBillboardRenderer? flareBlast;
    private Ff7BattleBillboardRenderer? flareGround;
    private Ff7BattleEffectModel? flareRing;
    private Ff7BattleEffectModel? flareCore;

    private void DrawFlare(ITriangleRenderer renderer, Ff7BattlePrimaryFlareDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        if (draw.Part is Ff7BattleFlarePart.Ring or Ff7BattleFlarePart.Core)
        {
            Ff7BattleEffectModel model = draw.Part == Ff7BattleFlarePart.Core
                ? flareCore ??= Ff7BattleEffectModel.Read(MagicArchive(), FlareDirectory, "flea_1.rsd", vertexScale: 75)
                : flareRing ??= Ff7BattleEffectModel.Read(MagicArchive(), FlareDirectory, "flea_2.rsd", vertexScale: 25);
            Matrix4x4 transform = (draw.Basis ?? throw new InvalidDataException("FFVII Flare lost a mesh basis.")).Matrix;
            transform.Translation = draw.Position.Position;
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }

        Vector3 position = draw.Position.Position;
        float scale = draw.Scale / 4096f;
        float brightness = draw.Weight / 255f;
        if (draw.Part == Ff7BattleFlarePart.Ground)
        {
            flareGround ??= LoadBillboard(FlareDirectory + "exp_3.s", [FlareDirectory + "flea_5.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            flareGround.Draw(renderer, 0, default, view.Width, view.Height, view.Focal, scale, brightness: brightness, transform: local => view.Transform(position + new Vector3(local.X, 0, local.Y)), opacity: 128f / 255);
            return;
        }

        Ff7BattleBillboardRenderer sprite;
        int frame;
        if (draw.Part == Ff7BattleFlarePart.Blast)
        {
            sprite = flareBlast ??= LoadBillboard(FlareDirectory + "exp_2.s", [FlareDirectory + "flea_3.tex"], 16, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            frame = Math.Clamp(draw.Frame - 5, 0, 15);
        }
        else
        {
            flareTables ??= Ff7PcExecutableData.LoadBattleFlare(EffectInstallation());
            sprite = flareParticles ??= LoadBillboard(FlareDirectory + "exp_1.s", [FlareDirectory + "flea_4.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            if (draw.Part == Ff7BattleFlarePart.Sparks)
            {
                frame = flareTables.Frames[draw.Frame];
            }
            else
            {
                position = draw.ParticlePosition(flareTables);
                frame = draw.Part == Ff7BattleFlarePart.Incoming ? draw.Frame : 7 - (draw.Frame >> 1);
            }
        }
        Vector3 anchor = OffsetTowardCamera(view.Transform(position), draw.Radius);
        sprite.Draw(renderer, frame, anchor, view.Width, view.Height, view.Focal, scale, brightness: brightness, opacity: 128f / 255);
    }
}
