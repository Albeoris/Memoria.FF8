using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? finalDissolveLine;
    private Ff7BattleEffectModel? finalDissolveCircle;
    private ImmutableArray<Ff7BattleExplosionMesh?> finalDissolveBones;
    private PixelImage? finalDissolveTexture;

    private void DrawFinalDissolveModel(ITriangleRenderer renderer, Ff7BattlePrimaryFinalDissolveModelDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        const string directory = "ff7/data/battle/summon/lastboss/";
        Vector3 position = view.Transform(draw.Position.Position);
        Ff7BattleEffectModel model;
        Matrix4x4 transform;
        if (draw.Line)
        {
            model = finalDissolveLine ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "line.rsd", vertexScale: 200);
            Matrix4x4 turn = Matrix4x4.CreateRotationZ(draw.Angle * (MathF.Tau / 4096));
            Vector3 offset = Vector3.TransformNormal(new(0, draw.Offset, 0), turn);
            position += new Vector3(offset.X, -offset.Y, offset.Z);
            transform = Matrix4x4.CreateScale(draw.Scale / 4096f, 1, 1) * turn;
        }
        else
        {
            model = finalDissolveCircle ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "circle1.rsd", vertexScale: 200);
            transform = Matrix4x4.CreateScale(draw.Scale / 4096f);
        }
        DrawCameraEffectModel(renderer, view, model, transform, position, draw.Weight, 1, cull: false);
    }

    private void DrawFinalDissolveFragments(ITriangleRenderer renderer, Ff7BattlePrimaryFinalDissolveFragmentsDraw draw, CameraView view)
    {
        if (finalDissolveBones.IsDefault)
        {
            finalDissolveBones = Ff7PcExecutableData.LoadBattleFinalDissolve(EffectInstallation());
        }
        if (draw.Body.Joints.Length != finalDissolveBones.Length || draw.Body.Motion.Length != Ff7BattleFinalDissolveBody.FaceCount * 2)
        {
            throw new InvalidDataException("FFVII final dissolve pose does not match the selected body.");
        }
        finalDissolveTexture ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "enemy331.tex"));
        TriangleMaterial flat = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true);
        TriangleMaterial textured = new(finalDissolveTexture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        int index = 0;
        for (int bone = 0; bone < finalDissolveBones.Length; bone++)
        {
            if (finalDissolveBones[bone] is not { } mesh)
            {
                continue;
            }
            Matrix4x4 transform = draw.Body.Joints[bone].Transform();
            foreach (var face in mesh.Faces)
            {
                Vector3 p = Point(face.A);
                Vector3 q = Point(face.B);
                Vector3 r = Point(face.C);
                Vector3 s = face.Quad ? Point(face.D) : default;
                Vector3 average = (p + q + r + s) / (face.Quad ? 4 : 3);
                Vector3 center = new((int)average.X, (int)average.Y, (int)average.Z);
                Ff7BattleDissolveMotion motion = draw.Body.Sample(index++, (int)center.Z, draw.Time);
                if (motion.Hidden)
                {
                    continue;
                }
                TriangleMaterial material = face.Textured ? textured : flat;
                CameraSpaceVertex a = Corner(p, face.A, 20);
                CameraSpaceVertex b = Corner(q, face.B, 0);
                CameraSpaceVertex c = Corner(r, face.C, -20);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                if (face.Quad)
                {
                    CameraSpaceTriangleSubmission.Draw(renderer, b, Corner(s, face.D, 0), c, view.Width, view.Height, view.Focal, material);
                }

                CameraSpaceVertex Corner(Vector3 vertex, Ff7BattleExplosionCorner corner, int depthStep)
                {
                    Vector3 point = new(center.X + motion.Shrink((int)(vertex.X - center.X)), center.Y + motion.Shrink((int)(vertex.Y - center.Y)), vertex.Z + motion.Shift + depthStep * motion.Steps - draw.Time * 30);
                    Vector2 uv = face.Textured ? new(corner.U / (float)finalDissolveTexture.Width, corner.V / (float)finalDissolveTexture.Height) : default;
                    Vector4 color = new(Channel(corner.Red), Channel(corner.Green), Channel(corner.Blue), 1);
                    return new(view.Transform(point), uv, color);
                }

                float Channel(byte value)
                {
                    int brightness = value + (((255 - value) * motion.White + 2048) >> 12);
                    return (face.Textured ? Math.Min(brightness * 2, 255) : brightness) / 255f;
                }
            }

            Vector3 Point(Ff7BattleExplosionCorner corner)
            {
                Vector3 point = Vector3.Transform(mesh.Vertices[corner.Index], transform);
                return new((int)point.X, (int)point.Y, (int)point.Z);
            }
        }
    }
}
