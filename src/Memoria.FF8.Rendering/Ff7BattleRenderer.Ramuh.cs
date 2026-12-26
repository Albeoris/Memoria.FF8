using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string RamuhDirectory = "ff7/data/battle/summon/lamu/";
    private Ff7BattleExplosionMesh? ramuhSurface;
    private Ff7BattleSummonTerrain? ramuhTerrain;
    private PixelImage? ramuhRock;
    private PixelImage? ramuhRockAlt;
    private Ff7BattleEffectModel? ramuhStone;
    private Ff7BattleBillboardRenderer?[]? ramuhSprites;
    private PcTexture? ramuhBolts;

    private Ff7BattleBillboardRenderer RamuhSprite(int resource)
    {
        ramuhSprites ??= new Ff7BattleBillboardRenderer?[12];
        if (ramuhSprites[resource] is { } cached)
        {
            return cached;
        }
        var magic = MagicArchive();
        Ff7BattleBillboardRenderer sheet;
        switch (resource)
        {
            case 0:
            case 6:
            case 8:
            case 11:
                PcTexture texture = resource is 0 or 11
                    ? ramuhBolts ??= ReadMagicTexture(magic, "lamu00.tex")
                    : ReadMagicTexture(magic, resource == 6 ? "lamu02.tex" : "lamu03.tex");
                var frames = Ff7PcExecutableData.LoadBattleRamuhBolt(EffectInstallation(), resource);
                sheet = new(frames, [texture], _ => 0, TriangleBlend.Add);
                break;
            case 1:
                var atlas = grenadeTexture ?? throw new InvalidOperationException("FFVII Ramuh lightning requires the shared hitmark atlas.");
                IReadOnlyList<BattleBillboardQuad>[] glows = new IReadOnlyList<BattleBillboardQuad>[8];
                for (int i = 0; i < glows.Length; i++)
                {
                    glows[i] = [new(0, 0, -16, -16, (short)(32 * i), 0, 0x3C, 0x7D07, 31, 31)];
                }
                sheet = new(glows, [atlas], _ => 0, TriangleBlend.Add);
                break;
            case 5:
                sheet = LoadBillboard(RamuhDirectory + "smoke_1.s", ["lamu01.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
                break;
            case 10:
                ramuhBolts ??= ReadMagicTexture(magic, "lamu00.tex");
                sheet = new(BattleBillboard.Read(Read(magic, "houden_2.s")), [ramuhBolts], _ => 0, TriangleBlend.AlphaAdd);
                if (sheet.FrameCount != 11)
                {
                    throw new InvalidDataException("FFVII Ramuh strike requires eleven frames.");
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Ramuh sprite.");
        }
        ramuhSprites[resource] = sheet;
        return sheet;
    }

    private void DrawRamuh(ITriangleRenderer renderer, Ff7BattlePrimaryRamuhDraw draw, CameraView view)
    {
        Vector3 position = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        Vector3 point = view.Transform(position);
        float scale = draw.Scale / 4096f;
        switch (draw.Resource)
        {
            case 0:
            case 6:
            case 7:
            case 8:
                Vector3 down = Vector3.Normalize(view.TransformDirection(draw.Axis!.Position));
                if (draw.Resource == 7)
                {
                    RamuhSprite(1).Draw(renderer, 0, point - down * (scale * 1984), view.Width, view.Height, view.Focal, 6);
                    break;
                }
                Vector3 right = new(-down.Y, down.X, 0);
                if (right.LengthSquared() > 0 && scale > 0)
                {
                    RamuhSprite(draw.Resource).Draw(renderer, draw.Frame, point, view.Width, view.Height, view.Focal, scale, brightness: draw.Weight / 128f, axes: new(Vector3.Normalize(right), down));
                }
                break;
            case 1:
                RamuhSprite(1).Draw(renderer, draw.Frame, OffsetTowardCamera(point, 128), view.Width, view.Height, view.Focal, scale);
                break;
            case 2:
            case 3:
                ramuhStone ??= Ff7BattleEffectModel.Read(MagicArchive(), RamuhDirectory, "stone_1.rsd", vertexScale: 25);
                var rotation = Matrix4x4.CreateScale(scale) * draw.Basis!.Matrix;
                rotation.Translation = position;
                ModelColorBlend? fade = draw.Resource == 2 ? null : new(0, 0, 0, Ff7BattleStageFade.Alpha((short)((draw.Frame - 8) * 1024)));
                DrawModel(renderer, ramuhStone.Mesh, ramuhStone.Textures, rotation, view, BeginEffectMaterial(), colorBlend: fade, effectBlendMode: draw.Resource == 2 ? 4 : 1);
                break;
            case 5:
            case 10:
                RamuhSprite(draw.Resource).Draw(renderer, draw.Frame, OffsetTowardCamera(point, draw.Resource == 5 ? 1000 : 500), view.Width, view.Height, view.Focal, scale, brightness: draw.Weight / 128f, opacity: 128f / 255);
                break;
            case 11:
                RamuhSprite(11).Draw(renderer, draw.Frame, point, view.Width, view.Height, view.Focal, scale);
                break;
            case 12:
                DrawRamuhHalo(renderer, draw, point, view, scale);
                break;
            case 14:
                if (ramuhSurface is null)
                {
                    var texture = ReadMagicTexture(MagicArchive(), "rock.tex");
                    ramuhRock = Ff7TextureDecoder.Decode(texture, paletteOverride: 4);
                    ramuhRockAlt = Ff7TextureDecoder.Decode(texture, paletteOverride: 0);
                    ramuhTerrain = Ff7PcExecutableData.LoadBattleRamuhRock(EffectInstallation());
                    ramuhSurface = Ff7PcExecutableData.LoadBattleRamuhSurface(EffectInstallation());
                }
                var matrix = draw.Basis!.Matrix;
                matrix.Translation = position;
                DrawSummonTerrain(renderer, view, ramuhSurface, ramuhTerrain, matrix, draw.Frame, ramuhRock!, ramuhRockAlt);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Ramuh draw.");
        }
    }

    private static void DrawRamuhHalo(ITriangleRenderer renderer, Ff7BattlePrimaryRamuhDraw draw, Vector3 point, CameraView view, float scale)
    {
        Vector4 tint = new(draw.Weight / 255f, draw.Weight / 255f, 0, 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceVertex center = new(point, default, tint);
        CameraSpaceVertex previous = new(point + new Vector3(0, -1600 * scale, 0), default, Vector4.Zero);
        for (int i = 1; i <= 16; i++)
        {
            var p = draw.HaloPoint(i);
            CameraSpaceVertex next = new(point + new Vector3(p.X, -p.Y, 0) * scale, default, Vector4.Zero);
            CameraSpaceTriangleSubmission.Draw(renderer, center, previous, next, view.Width, view.Height, view.Focal, material);
            previous = next;
        }
    }
}
