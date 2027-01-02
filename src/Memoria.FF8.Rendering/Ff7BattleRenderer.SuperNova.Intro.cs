using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleSuperNovaStage? superNovaStage;
    private int[]? superNovaRanks;
    private PixelImage? superNovaStageTexture;
    private PixelImage[]? superNovaStarImages;

    private Ff7BattleSuperNovaStage SuperNovaStage()
    {
        return superNovaStage ??= Ff7BattleSuperNovaStage.Load(EffectInstallation());
    }

    private static Matrix4x4 FinalStageTransform(short roll)
    {
        return BattleRigidPose.Rotation(new(0, 0, roll)) * Matrix4x4.CreateTranslation(0, -2500, 0);
    }

    private static Matrix4x4 SuperNovaViewMatrix(CameraView view)
    {
        Vector3 x = view.TransformDirection(Vector3.UnitX);
        Vector3 y = view.TransformDirection(Vector3.UnitY);
        Vector3 z = view.TransformDirection(Vector3.UnitZ);
        Vector3 origin = view.Transform(Vector3.Zero);
        return new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, origin.X, origin.Y, origin.Z, 1);
    }

    private void DrawSuperNovaIntro(ITriangleRenderer renderer, Ff7BattlePrimarySuperNovaIntroDraw draw, CameraView view)
    {
        switch (draw.Part)
        {
            case Ff7BattleSuperNovaIntroPart.Fragments:
                DrawSuperNovaStageFragments(renderer, draw, view);
                break;
            case Ff7BattleSuperNovaIntroPart.Stars:
                DrawSuperNovaStars(renderer, view, draw.Stars ?? throw new InvalidDataException("FFVII Super Nova is missing its star field."));
                break;
            case Ff7BattleSuperNovaIntroPart.Cosmos:
                Ff7BattleEffectModel model = SuperNovaModel(45);
                CameraView sky = view with { Position = -2000 * view.Forward };
                DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.CreateScale(6), sky, BeginEffectMaterial(), effectBlendMode: 1);
                break;
            case Ff7BattleSuperNovaIntroPart.Nebula:
                bool first = draw.Variant == 0;
                Vector3 point = first ? new(3000, 0, 3000) : new(-2000, 0, -2000);
                DrawSuperNovaSkyQuad(renderer, view, view.TransformDirection(point), SuperNovaStarImages()[first ? 3 : 4], 0, first ? 16 : 128, first ? 64 : 127, 0);
                break;
            case Ff7BattleSuperNovaIntroPart.Chart:
                SuperNovaSprite(49).Draw(renderer, 0, new(0, draw.Frame * 20 - 400, 4000), view.Width, view.Height, view.Focal, brightness: draw.Variant / 255f);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Super Nova opening draw.");
        }
    }

    private void DrawSuperNovaStageFragments(ITriangleRenderer renderer, Ff7BattlePrimarySuperNovaIntroDraw draw, CameraView view)
    {
        Ff7BattleSuperNovaStage stage = SuperNovaStage();
        Ff7BattleSuperNovaFace[] faces = stage[8];
        if (superNovaRanks is null)
        {
            int[] order = stage.Order(6, new(0, 0, -32000));
            superNovaRanks = new int[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                superNovaRanks[order[i]] = i;
            }
        }
        superNovaStageTexture ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "stage572.tex"));
        TriangleMaterial material = new(superNovaStageTexture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        Matrix4x4 world = FinalStageTransform((short)draw.Variant) * SuperNovaViewMatrix(view);
        for (int i = 0; i < faces.Length; i++)
        {
            (int age, int offsetZ) = draw.Fragment(superNovaRanks[i]);
            Vector3 offset = new(0, 0, offsetZ);
            DrawSuperNovaFragment(renderer, view, faces[i], material, world, offset, age, faces[i].Shade, shrink: true);
        }
    }

    private static class SuperNovaRotations
    {
        public static readonly Matrix4x4[] Spinning = Enumerable.Range(0, 32).Select(i => Ff7BattleFinalStage.FragmentRotation(i, false)).ToArray();
        public static readonly Matrix4x4[] Shrinking = Enumerable.Range(0, 20).Select(i => Ff7BattleFinalStage.FragmentRotation(i, true)).ToArray();
    }

    private static void DrawSuperNovaFragment(ITriangleRenderer renderer, CameraView view, in Ff7BattleSuperNovaFace face, TriangleMaterial material, Matrix4x4 world, Vector3 offset, int age, byte shade, bool shrink = false, float pageSize = 256)
    {
        if (shrink && age >= SuperNovaRotations.Shrinking.Length)
        {
            return;
        }
        Matrix4x4 transform = shrink ? SuperNovaRotations.Shrinking[age] : SuperNovaRotations.Spinning[age & 31];
        Vector3 center = face.Center;
        transform.Translation = center + offset;
        transform *= world;
        Vector4 color = new(new Vector3(Math.Min(255, shade * 2) / 255f), 1);
        CameraSpaceVertex Vertex(Vector3 point, Vector2 uv)
        {
            return new(Vector3.Transform(point - center, transform), (uv + new Vector2(0.5f)) / pageSize, color);
        }
        CameraSpaceVertex a = Vertex(face.A, face.UvA);
        CameraSpaceVertex b = Vertex(face.B, face.UvB);
        CameraSpaceVertex c = Vertex(face.C, face.UvC);
        CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
    }

    private PixelImage[] SuperNovaStarImages()
    {
        if (superNovaStarImages is null)
        {
            PcTexture texture = ReadMagicTexture(MagicArchive(), "sta_neb.tex");
            superNovaStarImages = new PixelImage[5];
            for (int i = 0; i < superNovaStarImages.Length; i++)
            {
                superNovaStarImages[i] = Ff7TextureDecoder.Decode(texture, paletteOverride: i < 3 ? i : i + 26);
            }
        }
        return superNovaStarImages;
    }

    private void DrawSuperNovaStars(ITriangleRenderer renderer, CameraView view, Ff7BattleSuperNovaStar[] stars)
    {
        PixelImage[] images = SuperNovaStarImages();
        for (int i = 0; i < 4; i++)
        {
            foreach (Ff7BattleSuperNovaStar star in stars)
            {
                Vector3 direction = i switch
                {
                    0 => new(star.X, star.Y, star.Z),
                    1 => new(star.Z, star.Y, -star.X),
                    2 => new(-star.X, star.Y, -star.Z),
                    _ => new(-star.Z, star.Y, star.X)
                };
                DrawSuperNovaSkyQuad(renderer, view, view.TransformDirection(direction), images[star.Palette], star.Tile * 16, 0, 16, 8);
            }
        }
    }

    private static void DrawSuperNovaSkyQuad(ITriangleRenderer renderer, CameraView view, Vector3 point, PixelImage image, int u, int v, int size, int origin)
    {
        if (point.Z < 1)
        {
            return;
        }
        CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero), view.Width, view.Height, view.Focal);
        float scale = view.Focal / view.NativeFocal;
        Vector2 start = projected.Position - new Vector2(origin * scale);
        float extent = size * scale;
        if (start.X >= view.Width || start.Y >= view.Height || start.X + extent < 0 || start.Y + extent < 0)
        {
            return;
        }
        Vector2 uv = new(u / 128f, v / 256f);
        Vector2 span = new(size / 128f, size / 256f);
        TriangleVertex a = new(start, projected.ReciprocalZ, 1, uv, Vector4.One);
        TriangleVertex b = a with { Position = start + new Vector2(extent, 0), Uv = uv + new Vector2(span.X, 0) };
        TriangleVertex c = a with { Position = start + new Vector2(0, extent), Uv = uv + new Vector2(0, span.Y) };
        TriangleVertex d = a with { Position = start + new Vector2(extent), Uv = uv + span };
        TriangleMaterial material = new(image, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }
}
