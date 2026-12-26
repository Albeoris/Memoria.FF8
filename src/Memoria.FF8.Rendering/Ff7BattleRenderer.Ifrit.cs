using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string IfritDirectory = "ff7/data/battle/summon/ifu/";
    private Ff7BattleEffectModel?[]? ifritModels;
    private Ff7BattleBillboardRenderer?[]? ifritSheets;
    private PcTexture?[]? ifritPages;
    private Ff7BattleBillboardRenderer? ifritSmoke;
    private Ff7BattleIfritGround? ifritGround;
    private Ff7BattleExplosionMesh? ifritFlame;
    private PixelImage? ifritSoil;
    private PixelImage? ifritFire;
    private PixelImage? ifritCapture;
    private int ifritFrame;

    private Ff7BattleEffectModel IfritModel(int resource)
    {
        ifritModels ??= new Ff7BattleEffectModel?[5];
        (string descriptor, int scale) = resource switch
        {
            0 => ("circle.rsd", 75),
            1 => ("flame_2.rsd", 75),
            2 => ("flame_1.rsd", 100),
            3 => ("ring_1.rsd", 500),
            13 => ("exp_2.rsd", 200),
            _ => throw new InvalidDataException("Unknown FFVII Ifrit model.")
        };
        return ifritModels[resource == 13 ? 4 : resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), IfritDirectory, descriptor, vertexScale: scale);
    }

    private Ff7BattleBillboardRenderer IfritFlame(int index)
    {
        ifritSheets ??= new Ff7BattleBillboardRenderer?[9];
        if (ifritSheets[index] is { } cached)
        {
            return cached;
        }
        ifritPages ??= new PcTexture?[2];
        int page = index < 5 ? 0 : 1;
        var archive = MagicArchive();
        var texture = ifritPages[page] ??= ReadMagicTexture(archive, page == 0 ? "ifleet00.tex" : "ifleet01.tex");
        var sheet = BattleBillboard.Read(Read(archive, $"flame_{(char)('a' + index)}.s"));
        if (sheet.Count != 1)
        {
            throw new InvalidDataException("FFVII Ifrit expects a single flame pose per sheet.");
        }
        return ifritSheets[index] = new(sheet, [texture], _ => 0, TriangleBlend.AlphaAdd);
    }

    private void DrawIfrit(ITriangleRenderer renderer, Ff7BattlePrimaryIfritDraw draw, CameraView view)
    {
        if (draw.Fade >= 4096)
        {
            return;
        }
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        if (draw.Resource == 14)
        {
            ifritSmoke ??= LoadBillboard(IfritDirectory + "smoke_1.s", ["ifleet03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
            ifritSmoke.Draw(renderer, draw.Frame, view.Transform(position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }
        var matrix = draw.Basis!.Matrix;
        if (draw.Resource is >= 4 and <= 12)
        {
            var axes = new Ff7BattleBillboardRenderer.Axes(view.TransformDirection(new(matrix.M11, matrix.M12, matrix.M13)), view.TransformDirection(new(matrix.M21, matrix.M22, matrix.M23)));
            IfritFlame(draw.Resource - 4).Draw(renderer, 0, view.Transform(position), view.Width, view.Height, view.Focal, axes: axes, opacity: 128f / 255);
            return;
        }
        matrix.Translation = position;
        var model = IfritModel(draw.Resource);
        DrawModel(renderer, model.Mesh, model.Textures, matrix, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, Ff7BattleStageFade.Alpha((short)draw.Fade)), effectBlendMode: 1);
    }

    private void DrawIfrit(ITriangleRenderer renderer, Ff7BattlePrimaryIfritMeshDraw draw, CameraView view)
    {
        if (draw.Fade >= 4096)
        {
            return;
        }
        var mesh = draw.Ground
            ? (ifritGround ??= Ff7PcExecutableData.LoadBattleIfritGround(EffectInstallation())).Surface
            : ifritFlame ??= Ff7PcExecutableData.LoadBattleIfritFlame(EffectInstallation());
        PixelImage texture = draw.Ground
            ? ifritSoil ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "graund.tex"))
            : ifritFire ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), IfritDirectory + "flame_1.tex"));
        var matrix = draw.Basis.Matrix;
        matrix.Translation = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        DrawSummonTerrain(renderer, view, mesh, draw.Ground ? ifritGround!.Terrain : null, matrix, draw.Frame, texture, textureOffset: draw.Ground ? 128 : 0, fade: draw.Fade);
    }

    private static void DrawIfrit(ITriangleRenderer renderer, Ff7BattlePrimaryIfritEmberDraw draw, CameraView view)
    {
        Vector3 p = view.Transform(new(draw.Position.X, draw.Position.Y, draw.Position.Z));
        if (p.Z <= 0)
        {
            return;
        }
        TriangleVertex a = ProjectLineVertex(view, p, new(1, draw.Green / 255f, 0, 1));
        float width = view.Focal / view.NativeFocal;
        TriangleVertex b = a with { Position = a.Position + new Vector2(width, 0) };
        TriangleVertex c = a with { Position = a.Position + new Vector2(0, width) };
        TriangleVertex d = a with { Position = a.Position + new Vector2(width) };
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }

    private void PrepareIfritCapture(Ff7BattlePrimaryState? primary)
    {
        if (ifritCapture is null)
        {
            return;
        }
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is Ff7BattlePrimaryIfritCaptureDraw draw && draw.Frame >= ifritFrame)
                {
                    return;
                }
            }
        }
        ifritCapture = null;
    }

    private void DrawIfrit(ITriangleRenderer renderer, Ff7BattlePrimaryIfritCaptureDraw draw, CameraView view)
    {
        ifritCapture ??= CaptureBattleSurface(renderer, view);
        ifritFrame = draw.Frame;
        if (draw.Frame == 0)
        {
            return;
        }
        DrawScreenPulse(renderer, (byte)draw.Red, 0, 0, view);
        PixelBounds viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        Vector2 scale = new(viewport.Width / 320f, viewport.Height / 240f);
        TriangleMaterial material = new(ifritCapture, TriangleBlend.Alpha, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
        Vector4 color = new(1 + draw.Red / 128f, 1, 1, 128f / 255);
        Strips(0, 0, 255, 166, 1, 254);
        Strips(255, 0, 65, 88, 257, 320);
        Strips(255, 88, 65, 78, 257, 320);

        void Strips(int x, int y, int width, int height, int left, int right)
        {
            for (int row = 0; row < height; row += 8)
            {
                int top = row + y;
                int bottom = Math.Min(row + 8, height) + y;
                int v = x != 0 && row == 0 ? top + 1 : top;
                int start = x + draw.Shift(top);
                int end = x + draw.Shift(bottom);
                TriangleVertex a = Corner(start, top, left, v);
                TriangleVertex b = Corner(start + width, top, right, v);
                TriangleVertex c = Corner(end, bottom, left, bottom);
                TriangleVertex d = Corner(end + width, bottom, right, bottom);
                renderer.Draw(a, b, c, material);
                renderer.Draw(b, d, c, material);
            }
        }

        TriangleVertex Corner(int x, int y, int u, int v) => new(new Vector2(viewport.X, viewport.Y) + new Vector2(x, y) * scale, 0.1f, 1, new(u / 320f, v / 168f), color);
    }
}
