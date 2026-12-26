using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed class LightShellBank(string directory)
    {
        public readonly string Directory = directory;
        public readonly Ff7BattleBillboardRenderer?[] Sprites = new Ff7BattleBillboardRenderer?[19];
        public readonly PcTexture[]?[] Pages = new PcTexture[]?[4];
        public Ff7BattleEffectModel? Flash;
    }

    private LightShellBank? lightShell;
    private LightShellBank? fourLaser;

    private void DrawLightShell(ITriangleRenderer renderer, Ff7BattlePrimaryLightShellDraw draw, CameraView view)
    {
        LightShellBank bank = draw.FourLaser
            ? fourLaser ??= new("ff7/data/battle/special/koudan2/")
            : lightShell ??= new("ff7/data/battle/special/koudan1/");
        Vector3 anchor = view.Transform(draw.Position.Position);
        float scale = draw.Scale / 4096f;
        if (draw.Resource == 0)
        {
            bank.Flash ??= Ff7BattleEffectModel.Read(MagicArchive(), bank.Directory, "hikari.rsd", vertexScale: 25);
            // The camera-space Y reflection reverses this single-sided disc's winding.
            Matrix4x4 rotation = new(scale, 0, 0, 0, 0, 0, -scale, 0, 0, scale, 0, 0, 0, 0, 0, 1);
            DrawCameraEffectModel(renderer, view, bank.Flash, rotation, anchor, draw.Weight, 1, cull: false);
            return;
        }
        Ff7BattleBillboardRenderer strip = bank.Sprites[draw.Resource] ??= LoadLightShellSprite(bank, draw.Resource, draw.FourLaser);
        strip.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, scale, brightness: draw.Weight / 255f, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadLightShellSprite(LightShellBank bank, int resource, bool laser)
    {
        int firstSpark = laser ? 16 : 15;
        (string sprite, int page, int frames) = resource switch
        {
            1 => ("maru1.s", 0, 1),
            2 => ("hosi1.s", 3, 1),
            3 => ("wa1.s", 1, 1),
            4 => ("bokasi.s", 1, 1),
            >= 5 and <= 13 => ($"maru{resource - 3}.s", 0, 1),
            15 when laser => ("kou1.s", 2, 7),
            >= 15 and <= 18 => ($"hikari{resource - firstSpark + 1}.s", 2, 6),
            _ => throw new InvalidDataException("Unknown FFVII Light Shell sprite.")
        };
        LgpArchive archive = MagicArchive();
        PcTexture[] pages = bank.Pages[page] ??= [ReadMagicTexture(archive, bank.Directory + $"koudan0{page}.tex")];
        Ff7BattleBillboardRenderer result = new(BattleBillboard.Read(Read(archive, bank.Directory + sprite)), pages, _ => 0, TriangleBlend.AlphaAdd);
        if (result.FrameCount != frames)
        {
            throw new InvalidDataException("FFVII Light Shell sprite has an unexpected frame count.");
        }
        return result;
    }
}
