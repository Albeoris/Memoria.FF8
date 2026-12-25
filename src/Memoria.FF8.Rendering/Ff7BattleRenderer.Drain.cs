using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private DrainResources? hpDrain;
    private DrainResources? mpDrain;

    private void DrawDrain(ITriangleRenderer renderer, Ff7BattlePrimaryDrainDraw draw, CameraView view)
    {
        DrainResources resources = draw.Family switch
        {
            Ff7BattlePrimaryFamily.HpDrain => hpDrain ??= new(MagicArchive(), "ff7/data/battle/special/kyuu", "q_kets"),
            Ff7BattlePrimaryFamily.MpDrain => mpDrain ??= new(MagicArchive(), "ff7/data/battle/special/kyuu2", "q_shu"),
            _ => throw new InvalidDataException("Unknown FFVII Drain resources.")
        };
        if (draw.Layer == Ff7BattleDrainLayer.Model)
        {
            Ff7BattleSearchScopeBasis basis = draw.Basis ?? throw new InvalidDataException("FFVII Drain lost its model orientation.");
            Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
            DrawModel(renderer, resources.Mesh, resources.Palettes[draw.Frame / 3], transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }

        Ff7BattleBillboardRenderer sprite = draw.Layer switch
        {
            Ff7BattleDrainLayer.Spiral => resources.Kira2,
            Ff7BattleDrainLayer.Return => resources.Return,
            Ff7BattleDrainLayer.Spark => resources.Kira1,
            Ff7BattleDrainLayer.FallingSpark => draw.Sprite == 1 ? resources.Kira1 : resources.Kira2,
            Ff7BattleDrainLayer.Hit => resources.Hit,
            _ => throw new InvalidDataException("Unknown FFVII Drain layer.")
        };
        sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
    }

    private sealed class DrainResources
    {
        public PcPolygonModel Mesh { get; }
        public PcTexture[][] Palettes { get; } = new PcTexture[5][];
        public Ff7BattleBillboardRenderer Kira1 { get; }
        public Ff7BattleBillboardRenderer Kira2 { get; }
        public Ff7BattleBillboardRenderer Return { get; }
        public Ff7BattleBillboardRenderer Hit { get; }

        public DrainResources(LgpArchive archive, string directory, string prefix)
        {
            Ff7BattleEffectModel model = Ff7BattleEffectModel.Read(archive, directory, "kyuu.rsd", vertexScale: 25);
            Mesh = model.Mesh;
            PcTexture original = model.Textures.Single();
            for (int index = 0; index < Palettes.Length; index++)
            {
                // Share the original pixels, palettes and external image provider between palette selections.
                byte[] header = original.Header.ToArray();
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0xD0), (uint)(index * 3));
                Palettes[index] = [original with { Header = header }];
            }
            PcTexture sparkle = ReadMagicTexture(archive, prefix + "02.tex");
            Kira1 = Load("kira1.s", sparkle, 6);
            Kira2 = Load("kira2.s", sparkle, 8);
            Return = Load("titama.s", ReadMagicTexture(archive, prefix + "03.tex"), 1);
            Hit = Load("hit1.s", ReadMagicTexture(archive, prefix + "01.tex"), 8);

            Ff7BattleBillboardRenderer Load(string name, PcTexture texture, int frameCount)
            {
                IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Ff7BattleEffectModel.ReadMember(archive, directory, name));
                if (frames.Count != frameCount)
                {
                    throw new InvalidDataException($"FFVII Drain requires {frameCount} frames in '{name}'.");
                }
                return new(frames, [texture], _ => 0, TriangleBlend.AlphaAdd);
            }
        }
    }
}
