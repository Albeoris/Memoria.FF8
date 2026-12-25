using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? esuna;
    private Ff7BattleBillboardRenderer? resist;
    private Ff7BattleBillboardRenderer? whiteWind;

    private void DrawRecoveryMagic(ITriangleRenderer renderer, Ff7BattlePrimaryRecoveryDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprites = draw.Family switch
        {
            Ff7BattlePrimaryFamily.Esuna => esuna ??= LoadRecoverySprite("esna.tex", 48),
            Ff7BattlePrimaryFamily.Resist => resist ??= LoadRecoverySprite("resist.tex", 128),
            Ff7BattlePrimaryFamily.WhiteWind => whiteWind ??= LoadRecoverySprite("w_wind.tex", 64),
            Ff7BattlePrimaryFamily.Remedy => SharedParticleStrip(0x7947, 64),
            _ => throw new InvalidDataException("Unknown FFVII recovery billboard family.")
        };
        ReadOnlySpan<byte> remedyFrames = [0, 1, 2, 3, 4, 5, 4, 3, 4, 5, 4, 3, 4, 5, 6, 7, 0];
        int frame = draw.Family == Ff7BattlePrimaryFamily.Remedy ? remedyFrames[draw.Frame] : 0;
        sprites.Draw(renderer, frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f);
    }

    private Ff7BattleBillboardRenderer LoadRecoverySprite(string name, short radius)
    {
        short offset = (short)-radius;
        int size = 2 * radius - 1;
        BattleBillboardQuad quad = new(0, 0, offset, offset, 0, 0, 0xAC, 0x3FF0, size, size);
        return new([[quad]], [ReadMagicTexture(MagicArchive(), name)], _ => 0, TriangleBlend.Add);
    }
}
