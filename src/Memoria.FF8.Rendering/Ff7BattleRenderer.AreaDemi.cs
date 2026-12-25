using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string AreaDemiDirectory = "ff7/data/battle/magic/grav5/";
    private Ff7BattleAreaDemiResources? areaDemiResources;
    private Ff7BattleEffectModel? areaDemiCore;
    private Vector3[]? areaDemiPositions;
    private Ff7BattleBillboardRenderer? areaDemiParticle;
    private Ff7BattleBillboardRenderer? areaDemiLightning;

    private void DrawAreaDemi(ITriangleRenderer renderer, Ff7BattlePrimaryAreaDemiDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }

        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Radius, view);
        switch (draw.Layer)
        {
            case Ff7BattleAreaDemiLayer.Inward:
            case Ff7BattleAreaDemiLayer.Ring:
            case Ff7BattleAreaDemiLayer.Burst:
                areaDemiParticle ??= new([[new(0, 0, -24, -24, 0, 0, 0x2F, 0x78C8, 47, 47)]], [ReadMagicTexture(MagicArchive(), AreaDemiDirectory + "tama_1.tex")], _ => 0, TriangleBlend.Alpha);
                float brightness = Math.Min(255, (4096 - draw.Fade) >> 4) / 255f;
                areaDemiParticle.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: brightness, opacity: 128f / 255);
                break;
            case Ff7BattleAreaDemiLayer.Lightning:
                areaDemiLightning ??= LoadBillboard(AreaDemiDirectory + "elec_4.s", [AreaDemiDirectory + "gravig00.tex", AreaDemiDirectory + "gravig01.tex", AreaDemiDirectory + "gravig02.tex"], 12, page => page - 0x2C, TriangleBlend.AlphaAdd);
                areaDemiLightning.Draw(renderer, draw.Frame % 12, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
                areaDemiLightning.Draw(renderer, (draw.Frame + 5) % 12, anchor, view.Width, view.Height, view.Focal, -draw.Scale / 4096f, opacity: 128f / 255);
                break;
            case Ff7BattleAreaDemiLayer.Sphere:
            case Ff7BattleAreaDemiLayer.Wave:
                areaDemiResources ??= Ff7PcExecutableData.LoadBattleAreaDemi(EffectInstallation());
                DrawAreaDemiFaces(renderer, draw, view, anchor, areaDemiResources);
                break;
            case Ff7BattleAreaDemiLayer.Core:
                DrawAreaDemiCore(renderer, draw, view, anchor);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII area Demi3 layer.");
        }
    }

    private void DrawAreaDemiCore(ITriangleRenderer renderer, Ff7BattlePrimaryAreaDemiDraw draw, CameraView view, Vector3 anchor)
    {
        areaDemiCore ??= Ff7BattleEffectModel.Read(MagicArchive(), AreaDemiDirectory, "grav_2.rsd", vertexScale: 100);
        areaDemiPositions ??= new Vector3[areaDemiCore.Mesh.Vertices.Count];
        Matrix4x4 basis = draw.CameraBasis((int)anchor.X, (int)-anchor.Y, (int)anchor.Z).Matrix;
        for (int i = 0; i < areaDemiPositions.Length; i++)
        {
            Vector3 local = Vector3.TransformNormal(areaDemiCore.Mesh.Vertices[i], basis);
            areaDemiPositions[i] = anchor + new Vector3(local.X, -local.Y, local.Z);
        }
        byte weight = Ff7BattleStageFade.Alpha((short)draw.Fade);
        DrawModel(renderer, areaDemiCore.Mesh, areaDemiCore.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, weight), cameraPositions: areaDemiPositions, effectBlendMode: 1);
    }

    private static void DrawAreaDemiFaces(ITriangleRenderer renderer, Ff7BattlePrimaryAreaDemiDraw draw, CameraView view, Vector3 anchor, Ff7BattleAreaDemiResources shapes)
    {
        bool sphere = draw.Layer == Ff7BattleAreaDemiLayer.Sphere;
        Matrix4x4 transform = sphere
            ? Matrix4x4.CreateScale(draw.Scale / 4096f, -draw.Scale / 4096f, draw.Scale / 4096f)
            : (draw.Basis ?? throw new InvalidDataException("FFVII area Demi3 wave lost its orientation.")).Matrix;
        transform.Translation = sphere ? anchor : draw.Position.Position;
        float weight = 1 - draw.Fade / 4096f;
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Ff7BattleExplosionMesh mesh = sphere ? shapes.Sphere : shapes.Wave;
        foreach (Ff7BattleExplosionFace face in mesh.Faces)
        {
            CameraSpaceVertex a = Vertex(face.A);
            CameraSpaceVertex b = Vertex(face.B);
            CameraSpaceVertex c = Vertex(face.C);
            Vector3 normal = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            if (Vector3.Dot(normal, a.Position) > 0)
            {
                continue;
            }
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Vertex(face.D), c, view.Width, view.Height, view.Focal, material);
            }
        }

        CameraSpaceVertex Vertex(Ff7BattleExplosionCorner vertex)
        {
            Vector3 point = Vector3.Transform(mesh.Vertices[vertex.Index], transform);
            Vector3 color = new Vector3(vertex.Red, vertex.Green, vertex.Blue) * weight;
            Vector4 normalized = new((int)color.X / 255f, (int)color.Y / 255f, (int)color.Z / 255f, 1);
            return new(sphere ? point : view.Transform(point), default, normalized);
        }
    }
}
