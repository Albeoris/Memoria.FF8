using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleDispelResources? dispelResources;
    private Ff7BattleEffectModel? deBarrierLight;
    private Ff7BattleEffectModel? deSpellLight;
    private Ff7BattleEffectModel? deSpellSatellite;
    private Ff7BattleEffectModel? deSpellCrystal;
    private PixelImage? deSpellTexture;

    private void DrawDispel(ITriangleRenderer renderer, Ff7BattlePrimaryDispelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        if (draw.Part == Ff7BattleDispelPart.Flash)
        {
            Vector4 color = new(new Vector3(draw.Weight / 255f), 1);
            TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.Always, false);
            TriangleVertex a = new(Vector2.Zero, 1, 1, default, color);
            TriangleVertex b = a with { Position = new(view.Width, 0) };
            TriangleVertex c = a with { Position = new(0, view.Height) };
            TriangleVertex d = a with { Position = new(view.Width, view.Height) };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
            return;
        }

        Matrix4x4 transform = draw.Basis is { } basis
            ? DispelBasis(basis, draw.Scale)
            : Matrix4x4.CreateScale(draw.Scale / 4096f) * new Matrix4x4(view.Right.X, view.Right.Y, view.Right.Z, 0, -view.Up.X, -view.Up.Y, -view.Up.Z, 0, view.Forward.X, view.Forward.Y, view.Forward.Z, 0, 0, 0, 0, 1);
        transform.Translation = draw.Position.Position;
        if (draw.Part is Ff7BattleDispelPart.BarrierShards or Ff7BattleDispelPart.CrystalShards)
        {
            Ff7BattleDispelResources shapes = dispelResources ??= Ff7PcExecutableData.LoadBattleDispel(EffectInstallation());
            if (draw.Part == Ff7BattleDispelPart.BarrierShards)
            {
                DrawBarrierShards(renderer, draw, view, transform, shapes);
            }
            else
            {
                deSpellTexture ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "dethpe_1.tex"));
                DrawCrystalShards(renderer, draw, view, transform, shapes, deSpellTexture);
            }
            return;
        }
        const string directory = "ff7/data/battle/magic/dethper";
        Ff7BattleEffectModel model = draw.Part switch
        {
            Ff7BattleDispelPart.BarrierLight => deBarrierLight ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/magic/debaria", "light_1.rsd", vertexScale: 25),
            Ff7BattleDispelPart.CrystalLight => deSpellLight ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "light_1.rsd", vertexScale: 25),
            Ff7BattleDispelPart.Crystal => deSpellCrystal ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "dethp_2.rsd", vertexScale: 100),
            Ff7BattleDispelPart.Satellite => deSpellSatellite ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "dethp_1.rsd", vertexScale: 75),
            _ => throw new InvalidDataException("Unknown FFVII dispel model.")
        };
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private static Matrix4x4 DispelBasis(Ff7BattleSearchScopeBasis basis, int scale)
    {
        float Scale(short word) => (word * scale / 4096) / 4096f;
        return new(
            Scale(basis.Right.X), Scale(basis.Right.Y), Scale(basis.Right.Z), 0,
            Scale(basis.Up.X), Scale(basis.Up.Y), Scale(basis.Up.Z), 0,
            Scale(basis.Forward.X), Scale(basis.Forward.Y), Scale(basis.Forward.Z), 0,
            0, 0, 0, 1);
    }

    private static void DrawBarrierShards(ITriangleRenderer renderer, Ff7BattlePrimaryDispelDraw draw, CameraView view, Matrix4x4 transform, Ff7BattleDispelResources shapes)
    {
        if (draw.Spins.Length != shapes.Barrier.Length)
        {
            throw new InvalidDataException("FFVII DeBarrier has no matching spin for each face.");
        }
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        for (int index = 0; index < shapes.Barrier.Length; index++)
        {
            Ff7BattleDispelFace face = shapes.Barrier[index];
            int delay = (int)face.Center.Z * (int)face.Center.Z / 25000;
            int age = draw.Frame - (10 - delay);
            if (age is <= 0 or > 18)
            {
                continue;
            }

            // The initializer uses one random word for both angular speeds and the axial step.
            int spin = draw.Spins[index];
            int pitch = (spin & 7) * ((spin & 0x800) != 0 ? 12 : -12) * age;
            int roll = ((spin >> 3) & 7) * ((spin & 0x204080) != 0 ? 12 : -12) * age;
            int sx = Sine(pitch);
            int cx = Sine(pitch + 1024);
            int sz = Sine(roll);
            int cz = Sine(roll + 1024);
            Matrix4x4 spinMatrix = new(
                cz, sz * cx >> 12, sz * sx >> 12, 0,
                -sz, cz * cx >> 12, cz * sx >> 12, 0,
                0, -sx, cx, 0,
                0, 0, 0, 4096);
            spinMatrix *= 1f / 4096;
            // Rotation advances before projection, while displacement still uses the previous pass.
            int distance = (delay + 8) * ((spin & 3) + 8) * (age - 1);
            spinMatrix.Translation = face.Center + new Vector3(0, 0, distance);
            Matrix4x4 pose = spinMatrix * transform;
            float weight = 1 - shapes.Fade[age] / 4096f;
            CameraSpaceVertex Vertex(Ff7BattleDispelVertex vertex)
            {
                Vector3 world = Vector3.Transform(vertex.Position - face.Center, pose);
                return new(view.Transform(world), default, new(vertex.Color * weight, 1));
            }
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);
        }

        int Sine(int angle)
        {
            int phase = angle & 2047;
            int value = shapes.QuarterSine[phase > 1024 ? 2048 - phase : phase];
            return (angle & 2048) == 0 ? value : -value;
        }
    }

    private static void DrawCrystalShards(ITriangleRenderer renderer, Ff7BattlePrimaryDispelDraw draw, CameraView view, Matrix4x4 transform, Ff7BattleDispelResources shapes, PixelImage texture)
    {
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Vector4 color = new(new Vector3(draw.Weight / 255f), 1);
        Vector2 size = new(texture.Width, texture.Height);
        foreach (Ff7BattleDispelFace face in shapes.Crystal)
        {
            Vector3 offset = face.Velocity * draw.Frame;
            CameraSpaceVertex Vertex(Ff7BattleDispelVertex vertex)
            {
                Vector3 world = Vector3.Transform(vertex.Position + offset, transform);
                return new(view.Transform(world), (vertex.Uv + new Vector2(0.5f)) / size, color);
            }
            CameraSpaceVertex a = Vertex(face.A);
            CameraSpaceVertex b = Vertex(face.B);
            CameraSpaceVertex c = Vertex(face.C);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Vertex(face.D), c, view.Width, view.Height, view.Focal, material);
            }
        }
    }
}
