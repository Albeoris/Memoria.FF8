using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? tentacleSmoke;
    private ImmutableArray<Ff7BattleExplosionMesh?> tentacleBones;
    private Ff7BattleExplosionMesh? tentacleSurface;
    private Ff7BattleTentacleGround? tentacleGround;
    private PixelImage? tentacleArena;

    private void PrepareTentacleCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is Ff7BattlePrimaryTentaclesTerrainDraw)
                {
                    // The two terrain submissions reference the same arena view.
                    tentacleArena ??= CaptureArenaPage(renderer, new(0, -12800, 0), new(0.25f, 0, -0.25f), new(0.25f, 0, 0.25f));
                    return;
                }
            }
        }
        tentacleArena = null;
    }

    private void DrawTentacleTerrain(ITriangleRenderer renderer, Ff7BattlePrimaryState primary, CameraView view)
    {
        tentacleSurface ??= Ff7PcExecutableData.LoadBattleTentacleSurface(EffectInstallation());
        tentacleGround ??= Ff7PcExecutableData.LoadBattleTentacleGround(EffectInstallation());
        TriangleMaterial material = new(tentacleArena, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        Span<Vector3> vertices = stackalloc Vector3[Ff7BattleTentacleGround.Vertices];
        foreach (var draw in primary.Draws)
        {
            if (draw is not Ff7BattlePrimaryTentaclesTerrainDraw terrain)
            {
                continue;
            }
            int sign = terrain.Mirrored ? -1 : 1;
            Matrix4x4 world = Matrix4x4.CreateScale(sign, 1, 3328f / 4096) * Matrix4x4.CreateRotationY(-sign * (MathF.Tau / 32));
            world.Translation = new(sign * 1000, 0, 0);
            for (int i = 0; i < vertices.Length; i++)
            {
                Ff7BattleParticlePoint point = tentacleGround.Interpolate(terrain.Time, i);
                vertices[i] = view.Transform(Vector3.Transform(new Vector3(point.X, point.Y, point.Z), world));
            }
            int fade = terrain.Time < 28 ? 4096 - terrain.Time * 4096 / 28 : 0;
            foreach (var face in tentacleSurface.Faces)
            {
                int shade = face.A.Red + (((128 - face.A.Red) * fade + 2048) >> 12);
                Vector4 color = new(new Vector3(Math.Min(255, shade * 2) / 255f), 1);
                CameraSpaceVertex a = Corner(face.A, vertices[face.A.Index], color, terrain.Mirrored);
                CameraSpaceVertex b = Corner(face.B, vertices[face.B.Index], color, terrain.Mirrored);
                CameraSpaceVertex c = Corner(face.C, vertices[face.C.Index], color, terrain.Mirrored);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: !terrain.Mirrored);
                if (face.Quad)
                {
                    CameraSpaceVertex d = Corner(face.D, vertices[face.D.Index], color, terrain.Mirrored);
                    CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: !terrain.Mirrored);
                }
            }
        }

        static CameraSpaceVertex Corner(Ff7BattleExplosionCorner corner, Vector3 position, Vector4 color, bool mirror)
        {
            float u = (corner.U - 128) / 128f;
            float v = (mirror ? corner.V : 254 - corner.V) / 256f;
            return new(position, new(u, v), color);
        }
    }

    private void DrawTentaclesSmoke(ITriangleRenderer renderer, Ff7BattlePrimaryTentaclesSmokeDraw draw, CameraView view)
    {
        const string directory = "ff7/data/battle/weapon/weapon1/";
        tentacleSmoke ??= LoadBillboard(directory + "smoke_1.s", [directory + "smoke_1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
        Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), 1000);
        tentacleSmoke.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
    }

    private void DrawTentaclesActor(ITriangleRenderer renderer, Ff7BattlePrimaryTentaclesActorDraw draw, CameraView view)
    {
        if (tentacleBones.IsDefault)
        {
            tentacleBones = Ff7PcExecutableData.LoadBattleTentacles(EffectInstallation());
        }
        if (draw.Joints.Length != tentacleBones.Length)
        {
            throw new InvalidDataException("FFVII tentacle pose does not match the selected body.");
        }
        TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true);
        for (int bone = 0; bone < tentacleBones.Length; bone++)
        {
            if (tentacleBones[bone] is not { } mesh)
            {
                continue;
            }
            Matrix4x4 transform = draw.Joints[bone].Transform();
            foreach (var face in mesh.Faces)
            {
                CameraSpaceVertex a = Vertex(face.A);
                CameraSpaceVertex b = Vertex(face.B);
                CameraSpaceVertex c = Vertex(face.C);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
                if (face.Quad)
                {
                    CameraSpaceTriangleSubmission.Draw(renderer, b, Vertex(face.D), c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
                }
            }

            CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
            {
                Vector3 world = Vector3.Transform(mesh.Vertices[corner.Index], transform);
                world.Y = Math.Min(0, world.Y);
                Vector4 color = new(new Vector3(corner.Red, corner.Green, corner.Blue) / 255f, 1);
                return new(view.Transform(world), Vector2.Zero, color);
            }
        }
    }
}
