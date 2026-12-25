using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string RemoveDirectory = "ff7/data/battle/magic/dejon/";
    private Ff7BattleEffectModel? removeVortex;
    private RemoveSprites? removeSprites;

    private void DrawRemove(ITriangleRenderer renderer, Ff7BattlePrimaryRemoveDraw draw, CameraView view)
    {
        if (draw.Layer == Ff7BattleRemoveLayer.Vortex)
        {
            Ff7BattleSearchScopeBasis basis = draw.Basis ?? throw new InvalidDataException("FFVII Remove lost its vortex orientation.");
            removeVortex ??= Ff7BattleEffectModel.Read(MagicArchive(), RemoveDirectory, "dejon_2.rsd", vertexScale: 100);
            Matrix4x4 transform = basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
            DrawModel(renderer, removeVortex.Mesh, removeVortex.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }

        removeSprites ??= new(MagicArchive());
        Vector3 anchor = view.Transform(draw.Position.Position);
        float scale = draw.Scale / 4096f;
        if (draw.Layer == Ff7BattleRemoveLayer.Particle)
        {
            removeSprites.Particle.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, scale, brightness: draw.Weight / 255f, opacity: 128f / 255);
            return;
        }

        Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(Vector3.UnitX), view.TransformDirection(Vector3.UnitZ));
        if (draw.Layer == Ff7BattleRemoveLayer.Floor)
        {
            removeSprites.Floor(draw.Frame).Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, scale, axes: axes);
        }
        else
        {
            removeSprites.Glow.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, scale, axes: axes, opacity: 128f / 255);
        }
    }

    private sealed class RemoveSprites
    {
        private readonly Ff7BattleBillboardRenderer?[] floor = new Ff7BattleBillboardRenderer?[14];
        private readonly IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> floorFrames;
        private readonly PcTexture floorTexture;
        public Ff7BattleBillboardRenderer Glow { get; }
        public Ff7BattleBillboardRenderer Particle { get; }

        public RemoveSprites(LgpArchive archive)
        {
            floorFrames = BattleBillboard.Read(Read(archive, RemoveDirectory + "dejon_1.s"));
            floorTexture = ReadMagicTexture(archive, "dejon00.tex");
            if (floorTexture.Palettes.Count == 0 || floorTexture.Palettes[0].Count != 16)
            {
                throw new InvalidDataException("FFVII Remove requires a sixteen-color ground palette.");
            }
            PcTexture shared = ReadMagicTexture(archive, "dejon01.tex");
            Glow = new(BattleBillboard.Read(Read(archive, RemoveDirectory + "dejon_2.s")), [shared], _ => 0, TriangleBlend.AlphaAdd);
            Particle = new([[new(0, 0, -16, -16, 128, 0, 0x2D, 0x7888, 31, 31)]], [shared], _ => 0, TriangleBlend.AlphaAdd);
        }

        public Ff7BattleBillboardRenderer Floor(int frame)
        {
            if (floor[frame] is { } existing)
            {
                return existing;
            }
            IReadOnlyList<uint> original = floorTexture.Palettes[0];
            uint[] palette = new uint[16];
            palette[1] = original[1];
            for (int i = 0; i < 14; i++)
            {
                palette[2 + (i + frame) % 14] = original[i + 2];
            }
            PcTexture texture = floorTexture with { Palettes = [palette] };
            return floor[frame] = new(floorFrames, [texture], _ => 0, TriangleBlend.Replace, useColorKey: true);
        }
    }
}
