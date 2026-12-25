using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PcTexture? demiTexture;
    private Ff7BattleBillboardRenderer? demiTrail;
    private Ff7BattleBillboardRenderer? demiLightning;
    private Ff7BattleBillboardRenderer? demiOrb;

    private void DrawDemi(ITriangleRenderer renderer, Ff7BattlePrimaryDemiDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprites = draw.Layer switch
        {
            Ff7BattleDemiLayer.Trail => demiTrail ??= LoadDemiSprite("grav_1.s", 5),
            Ff7BattleDemiLayer.Lightning => demiLightning ??= LoadBillboard("ff7/data/battle/magic/grav1/elec_3.s", ["gravid00.tex", "gravid01.tex", "gravid02.tex"], 12, page => page - 0x2C, TriangleBlend.AlphaAdd),
            Ff7BattleDemiLayer.Orb => demiOrb ??= LoadDemiSprite("grav_a.s", 2),
            _ => throw new InvalidDataException("Unknown FFVII Demi sprite.")
        };
        Vector3 anchor = view.Transform(draw.Position.Position);
        if (draw.Layer != Ff7BattleDemiLayer.Trail)
        {
            anchor = OffsetTowardCamera(anchor, draw.Layer == Ff7BattleDemiLayer.Lightning ? 200 : draw.Scale >> 4);
        }
        sprites.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadDemiSprite(string name, int count)
    {
        LgpArchive archive = MagicArchive();
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(archive, name));
        if (frames.Count != count)
        {
            throw new InvalidDataException($"FFVII Demi requires {count} original frames in '{name}'.");
        }
        demiTexture ??= ReadMagicTexture(archive, "gravid03.tex");
        return new(frames, [demiTexture], _ => 0, TriangleBlend.Alpha);
    }
}
