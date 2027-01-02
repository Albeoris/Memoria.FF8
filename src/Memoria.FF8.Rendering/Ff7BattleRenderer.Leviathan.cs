using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string LeviathanDirectory = "ff7/data/battle/summon/riva/";
    private Ff7BattleEffectModel?[]? leviathanModels;
    private ImmutableArray<Vector3> leviathanPoses;
    private Vector3[]? leviathanPositions;
    private Ff7BattleLeviathanSurface? leviathanSurface;
    private PixelImage? leviathanSurfaceTexture;
    private Ff7BattleBillboardRenderer? leviathanWater;
    private Ff7BattleBillboardRenderer? leviathanSplash;

    private void DrawLeviathan(ITriangleRenderer renderer, Ff7BattlePrimaryLeviathanDraw draw, CameraView view)
    {
        if (draw.Resource == 6)
        {
            leviathanSplash ??= LoadBillboard("wavehit.s", ["wavehit.tex"], 8, _ => 0, TriangleBlend.Add, nativePageOrigin: true);
            leviathanSplash.Draw(renderer, draw.Frame, OffsetTowardCamera(view.Transform(draw.Position.Position), 500), view.Width, view.Height, view.Focal, draw.Scale / 4096f);
            return;
        }
        if (draw.Resource == 7)
        {
            leviathanWater ??= new Ff7BattleBillboardRenderer([[new(0, 0, -24, -24, 128, 0, 0x2E, 0x78C8, 48, 48)]], [ReadMagicTexture(MagicArchive(), "water.tex")], _ => 0, TriangleBlend.Add);
            if (draw.Drops is { } drops)
            {
                foreach (var drop in drops.AsSpan())
                {
                    Ff7BattleParticlePoint p = drop.Position;
                    Spray(draw.Position.Position + new Vector3(p.X * draw.Frame, p.Y, p.Z * draw.Frame));
                }
            }
            else
            {
                Spray(draw.Position.Position);
            }
            return;
        }

        Matrix4x4 world = Matrix4x4.CreateScale(draw.Scale / 4096f) * draw.Basis!.Matrix;
        world.Translation = draw.Position.Position;
        if (draw.SecondShellSign != 0)
        {
            // The second shell replaces rotation only. It inherits the previous camera-space translation.
            Vector3 previous = view.Transform(world.Translation);
            Vector3 local = new(previous.X, -previous.Y, previous.Z);
            int sign = draw.SecondShellSign;
            world.Translation = new Vector3(local.X * sign, local.Y, local.Z * sign + draw.Position.Z);
        }
        if (draw.Resource == 8)
        {
            DrawLeviathanFragments(renderer, draw, view, world);
            return;
        }

        leviathanModels ??= new Ff7BattleEffectModel?[5];
        int index = Math.Min(4, draw.Resource);
        Ff7BattleEffectModel model = leviathanModels[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), LeviathanDirectory, index switch
        {
            0 => "water_1.rsd",
            1 => "wave_1.rsd",
            2 => "wave_22.rsd",
            3 => "test.rsd",
            4 => "108.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Leviathan model.")
        }, vertexScale: index == 3 ? 500 : index == 4 ? 150 : 100);

        ReadOnlyMemory<Vector3> positions = default;
        if (index == 4)
        {
            if (leviathanPoses.IsDefault)
            {
                leviathanPoses = Ff7PcExecutableData.LoadBattleLeviathanWave(EffectInstallation(), model.Mesh);
            }
            leviathanPositions ??= new Vector3[model.Mesh.Vertices.Count];
            int offset = draw.Frame * leviathanPositions.Length;
            for (int i = 0; i < leviathanPositions.Length; i++)
            {
                leviathanPositions[i] = view.Transform(Vector3.Transform(leviathanPoses[offset + i], world));
            }
            positions = leviathanPositions;
            world = Matrix4x4.Identity;
        }
        // The last 15 passes update the opaque packet's fade while submitting the additive packet.
        byte weight = draw.Resource is 0 or 1 or 3 ? (byte)Math.Min(255, draw.Fade * 2) : (byte)255;
        int blend = draw.Resource is 0 or 2 or 5 ? 1 : 4;
        DrawModel(renderer, model.Mesh, model.Textures, world, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), cameraPositions: positions, effectBlendMode: blend);

        void Spray(Vector3 position)
        {
            leviathanWater!.Draw(renderer, 0, view.Transform(position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Fade / 128f, verticalScale: draw.SecondaryScale / 4096f);
        }
    }

    private void DrawLeviathanFragments(ITriangleRenderer renderer, Ff7BattlePrimaryLeviathanDraw draw, CameraView view, Matrix4x4 world)
    {
        leviathanSurface ??= Ff7PcExecutableData.LoadBattleLeviathanSurface(EffectInstallation());
        leviathanSurfaceTexture ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), LeviathanDirectory + "water_1.tex"));
        Ff7BattleExplosionMesh mesh = leviathanSurface.Mesh;
        TriangleMaterial material = new(leviathanSurfaceTexture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Vector4 tint = new(new Vector3(draw.Fade / 128f), 1);
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            Ff7BattleExplosionFace face = mesh.Faces[i];
            Vector3 offset = leviathanSurface.Steps[i] * (draw.Frame - 44);
            CameraSpaceVertex a = Corner(face.A);
            CameraSpaceVertex b = Corner(face.B);
            CameraSpaceVertex c = Corner(face.C);
            CameraSpaceVertex d = Corner(face.D);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);

            CameraSpaceVertex Corner(Ff7BattleExplosionCorner corner)
            {
                Vector3 position = view.Transform(Vector3.Transform(mesh.Vertices[corner.Index] + offset, world));
                return new(position, new((corner.U + 0.5f) / leviathanSurfaceTexture.Width, (corner.V + 0.5f) / leviathanSurfaceTexture.Height), tint);
            }
        }
    }
}
