using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer[]? flameThrowers;

    private void DrawFlameThrower(ITriangleRenderer renderer, Ff7BattlePrimaryFlameThrowerDraw draw, CameraView view)
    {
        flameThrowers ??= LoadFlameThrower();
        Ff7BattleBillboardRenderer flameThrower = flameThrowers[draw.Blue ? 1 : 0];
        flameThrower.Draw(renderer, draw.Frame, SpriteAnchor(draw.X, draw.Y, draw.Z, 384, view), view.Width, view.Height, view.Focal, scale: 1.5f, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer[] LoadFlameThrower()
    {
        LgpArchive archive = MagicArchive();
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(archive, "kaenn.s"));
        if (frames.Count != 10)
        {
            throw new InvalidDataException("FFVII Flame Thrower requires ten original billboard frames.");
        }
        PcTexture[] pages = [ReadMagicTexture(archive, "flame00.tex"), ReadMagicTexture(archive, "flame01.tex")];
        static int Page(ushort page) => page switch
        {
            0x2C => 0,
            0x2D => 1,
            _ => throw new NotSupportedException($"FFVII Flame Thrower uses unsupported texture page 0x{page:X4}.")
        };
        return
        [
            new(frames, pages, Page, TriangleBlend.AlphaAdd, paletteOverride: 0),
            new(frames, pages, Page, TriangleBlend.AlphaAdd, paletteOverride: 1)
        ];
    }
}
