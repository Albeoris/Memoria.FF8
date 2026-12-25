using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string PollenDirectory = "ff7/data/battle/special/kahun/";
    private const string SandstormDirectory = "ff7/data/battle/special/suna/";
    private Ff7BattleEffectModel? pollenCloud;
    private Ff7BattleEffectModel? sandstormCloud;
    private Ff7BattleBillboardRenderer[]? sandstormBursts;
    private Ff7BattleBillboardRenderer? pollenBlast;
    private Ff7BattleBillboardRenderer? pollenFog;

    private void DrawPollen(ITriangleRenderer renderer, Ff7BattlePrimaryPollenDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        switch (draw.Resource)
        {
            case 0:
                Ff7BattleEffectModel model = draw.Sandstorm
                    ? sandstormCloud ??= Ff7BattleEffectModel.Read(MagicArchive(), SandstormDirectory, "suna2.rsd", vertexScale: 25)
                    : pollenCloud ??= Ff7BattleEffectModel.Read(MagicArchive(), PollenDirectory, "suna2.rsd", vertexScale: 25);
                Matrix4x4 basis = draw.Basis!.Matrix;
                basis.Translation = draw.Position.Position;
                DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
                break;
            case 1:
                if (draw.Sandstorm)
                {
                    sandstormBursts ??= LoadBurstVariants(SandstormDirectory + "hit", SandstormDirectory + "hit1.tex", 8);
                    DrawBlastSprite(renderer, view, sandstormBursts[draw.Variant - 1], draw.Position, draw.Frame, 4096, 255, 0, 128f / 255);
                    break;
                }
                pollenBlast ??= LoadBillboard(PollenDirectory + "baku1.s", ["kafun03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
                DrawBlastSprite(renderer, view, pollenBlast, draw.Position, draw.Frame, 6144, 255, 0, 128f / 255);
                break;
            case 2:
                pollenFog ??= LoadBillboard(PollenDirectory + "kemu.s", ["kafun01.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
                Vector3 center = new(draw.Position.X, -draw.Position.Y, draw.Position.Z);
                pollenFog.Draw(renderer, 0, center, view.Width, view.Height, view.Focal, 3840f / 4096, brightness: draw.Weight / 255f, opacity: 128f / 255);
                break;
            case 3:
                TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
                foreach (Ff7BattlePollenParticle particle in draw.Particles)
                {
                    if (particle.Age == 0)
                    {
                        continue;
                    }
                    float intensity = Math.Min(8, 25 - particle.Age) * (draw.Sandstorm ? 16 : 13) / 255f;
                    Vector4 color = new(intensity, intensity, 0, 1);
                    DrawBattlePoint(renderer, view, draw.ParticlePosition(particle), color, material);
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Pollen layer.");
        }
    }

    private Ff7BattleBillboardRenderer[] LoadBurstVariants(string prefix, string texture, int frames)
    {
        LgpArchive archive = MagicArchive();
        PcTexture[] pages = [ReadMagicTexture(archive, texture)];
        Ff7BattleBillboardRenderer[] sprites = new Ff7BattleBillboardRenderer[4];
        for (int i = 0; i < sprites.Length; i++)
        {
            sprites[i] = new(BattleBillboard.Read(Read(archive, $"{prefix}{i + 1}.s")), pages, _ => 0, TriangleBlend.AlphaAdd);
            if (sprites[i].FrameCount != frames)
            {
                throw new InvalidDataException($"FFVII burst {prefix}{i + 1} differs from its native callback duration.");
            }
        }
        return sprites;
    }
}
