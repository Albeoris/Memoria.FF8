using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer?[]? gravitySprites;
    private PcTexture?[]? gravityTextures;

    private void DrawGreaterDemi(ITriangleRenderer renderer, Ff7BattlePrimaryGravityDraw draw, CameraView view)
    {
        if (draw.Layer == Ff7BattleGravityLayer.Streak)
        {
            DrawGravityStreaks(renderer, draw, view);
            return;
        }

        int bank = draw.BoltBall ? 2 : draw.Third ? 1 : 0;
        int offset = draw.Layer switch
        {
            Ff7BattleGravityLayer.Trail => 0,
            Ff7BattleGravityLayer.Orb or Ff7BattleGravityLayer.Ring => 1,
            Ff7BattleGravityLayer.Lightning or Ff7BattleGravityLayer.Charge => 2,
            _ => throw new InvalidDataException("Unknown FFVII gravity sprite.")
        };
        gravitySprites ??= new Ff7BattleBillboardRenderer?[9];
        Ff7BattleBillboardRenderer sprites = gravitySprites[3 * bank + offset] ??= LoadGravitySprite(bank, offset);
        int frame = draw.Layer switch
        {
            Ff7BattleGravityLayer.Orb => 0,
            Ff7BattleGravityLayer.Ring => 1,
            _ => draw.Frame
        };
        if (draw.Layer == Ff7BattleGravityLayer.Ring)
        {
            Ff7BattleSearchScopeBasis basis = draw.RingBasis();
            for (int i = 0; i < 16; i++)
            {
                Submit(draw.RingPoint(basis, i));
            }
        }
        else
        {
            Submit(draw.Position);
        }

        void Submit(Ff7BattleBraverPoint point)
        {
            Vector3 anchor = SpriteAnchor(point.X, point.Y, point.Z, draw.Radius, view);
            if (draw.Third && draw.Layer == Ff7BattleGravityLayer.Lightning)
            {
                anchor += draw.Index switch
                {
                    0 => new Vector3(0, 500, 0),
                    1 => new Vector3(-300, 0, 0),
                    2 => new Vector3(300, -200, 0),
                    _ => throw new InvalidDataException("Unknown FFVII Demi3 bolt.")
                };
            }
            sprites.Draw(renderer, frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
        }
    }

    private Ff7BattleBillboardRenderer LoadGravitySprite(int bank, int offset)
    {
        string directory = bank switch
        {
            0 => "ff7/data/battle/magic/grav2/",
            1 => "ff7/data/battle/magic/grav3_1/",
            2 => "ff7/data/battle/special/dengeki/",
            _ => throw new InvalidDataException("Unknown FFVII gravity resource bank.")
        };
        string texture = directory + (bank == 1 ? "gravig0" : "gravir0");
        if (offset == 2)
        {
            return LoadBillboard(directory + "elec_4.s", [texture + "0.tex", texture + "1.tex", texture + "2.tex"], 12, page => page - 0x2C, TriangleBlend.AlphaAdd);
        }

        LgpArchive archive = MagicArchive();
        gravityTextures ??= new PcTexture?[3];
        PcTexture page = gravityTextures[bank] ??= ReadMagicTexture(archive, bank == 1 ? "gravig03.tex" : texture + "3.tex");
        TriangleBlend blend = bank == 2 ? TriangleBlend.AlphaAdd : TriangleBlend.Alpha;
        if (offset == 0)
        {
            IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> trail = BattleBillboard.Read(Read(archive, directory + "grav_2.s"));
            if (trail.Count != 5)
            {
                throw new InvalidDataException("FFVII gravity magic requires five trail frames.");
            }
            return new(trail, [page], _ => 0, blend);
        }
        BattleBillboardQuad orb = new(0, 0, -64, -64, 0, 64, bank == 2 ? (ushort)0x2F : (ushort)0x4F, 0x78C8, 127, 127);
        BattleBillboardQuad spark = new(0, 0, -16, -16, 128, 64, 0x2F, 0x7948, 31, 31);
        return new([[orb], [spark]], [page], _ => 0, blend);
    }

    private static void DrawGravityStreaks(ITriangleRenderer renderer, Ff7BattlePrimaryGravityDraw draw, CameraView view)
    {
        Vector3 anchor = view.Transform(draw.Position.Position);
        if (anchor.Z <= 0)
        {
            return;
        }
        float pixel = anchor.Z / view.NativeFocal;
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, false);
        float shade = draw.Brightness / 255f;
        Vector4 gray = new(shade, shade, shade, 1);
        IReadOnlyList<Ff7BattleGravityStreak> streaks = draw.Streaks ?? throw new InvalidDataException("FFVII Demi3 lost its streak pool.");
        for (int i = 0; i < streaks.Count; i++)
        {
            Ff7BattleGravityStreak streak = streaks[i];
            int age = draw.Frame - streak.Birth;
            if (age is <= 0 or >= 4)
            {
                continue;
            }

            int middleX = streak.X + (streak.EndX - streak.X) / 2;
            int middleY = streak.Y + (streak.EndY - streak.Y) / 2;
            Vector3 start = Project(age < 3 ? streak.X : middleX, age < 3 ? streak.Y : middleY);
            Vector3 end = Project(age == 1 ? middleX : streak.EndX, age == 1 ? middleY : streak.EndY);
            CameraSpaceVertex left = new(end + new Vector3(streak.LeftX * pixel, -streak.LeftY * pixel, 0), default, gray);
            CameraSpaceVertex tip = new(end, default, gray);
            CameraSpaceVertex tail = new(start, default, new(0, 0, 0, 1));
            CameraSpaceVertex right = new(end + new Vector3(streak.RightX * pixel, -streak.RightY * pixel, 0), default, gray);
            CameraSpaceTriangleSubmission.Draw(renderer, left, tip, tail, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, tip, right, tail, view.Width, view.Height, view.Focal, material);
        }

        Vector3 Project(int x, int y)
        {
            return new((int)((anchor.X + x) / pixel) * pixel, -(int)((-anchor.Y + y) / pixel) * pixel, anchor.Z);
        }
    }
}
