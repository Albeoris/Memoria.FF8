using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static void DrawSummonTerrain(ITriangleRenderer renderer, CameraView view, Ff7BattleExplosionMesh mesh, Ff7BattleSummonTerrain? terrain, Matrix4x4 matrix, int frame, PixelImage texture, PixelImage? alternate = null, int textureOffset = 0, int fade = 0, bool forceTranslucent = false)
    {
        Span<Vector3> vertices = stackalloc Vector3[mesh.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = terrain?.Position(i, frame) ?? mesh.Vertices[i];
            vertices[i] = view.Transform(Vector3.Transform(p, matrix));
        }
        float offset = textureOffset - 0.5f;
        float brightness = Ff7BattleStageFade.Alpha((short)fade) / 255f;
        TriangleMaterial surface = new(texture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        foreach (var face in mesh.Faces)
        {
            TriangleMaterial material = face.Textured ? face.AlternatePalette ? surface with { Texture = alternate } : surface : surface with { Texture = null };
            if (face.Translucent || forceTranslucent)
            {
                material = material with { Blend = TriangleBlend.Add, DepthWrite = false };
            }
            CameraSpaceVertex a = Corner(face.A, vertices[face.A.Index]);
            CameraSpaceVertex b = Corner(face.B, vertices[face.B.Index]);
            CameraSpaceVertex c = Corner(face.C, vertices[face.C.Index]);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
            if (face.Quad)
            {
                CameraSpaceVertex d = Corner(face.D, vertices[face.D.Index]);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material, cull: true, clockwiseFront: true);
            }

            CameraSpaceVertex Corner(Ff7BattleExplosionCorner corner, Vector3 p)
            {
                Vector3 rgb = new(corner.Red, corner.Green, corner.Blue);
                Vector4 tint = new(Vector3.Min(Vector3.One, rgb * (brightness / (face.Textured ? 128 : 255))), 1);
                return new(p, new((corner.U - offset) / texture.Width, (corner.V - offset) / texture.Height), tint);
            }
        }
    }
}
