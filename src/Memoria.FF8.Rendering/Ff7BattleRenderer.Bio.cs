using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed record AnimatedEffectMesh(Ff7BattleEffectModel Model, Ff7BattleVertexAnimation Animation)
    {
        public Vector3[] CameraPositions { get; } = new Vector3[Model.Mesh.Vertices.Count];
    }

    private sealed record EffectGridSurface(Ff7BattleEffectGrid Mesh, PixelImage Texture);
    private EffectGridSurface?[]? bioGrids;
    private AnimatedEffectMesh? bioSingle;
    private AnimatedEffectMesh? bioArea;
    private Ff7BattleBillboardRenderer?[]? bioSprites;

    private void DrawBioSprite(ITriangleRenderer renderer, Ff7BattlePrimaryBioSpriteDraw draw, CameraView view)
    {
        int resource = draw.Family switch
        {
            Ff7BattlePrimaryFamily.Bio => 0,
            Ff7BattlePrimaryFamily.Bio2 => 2,
            Ff7BattlePrimaryFamily.Bio3 => 4,
            Ff7BattlePrimaryFamily.Bio3Area => 6,
            _ => throw new InvalidDataException("Invalid FFVII Bio sprite.")
        };
        resource += draw.Bubble ? 1 : 0;
        bioSprites ??= new Ff7BattleBillboardRenderer[8];
        Ff7BattleBillboardRenderer strip = bioSprites[resource] ??= LoadBioSprite(resource);
        Vector3 position = view.Transform(new(draw.X, draw.Y, draw.Z));
        strip.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadBioSprite(int resource)
    {
        const string magic = "ff7/data/battle/magic/";
        (string file, string texture) = resource switch
        {
            0 => (magic + "bio/bio_a.s", "bio.tex"),
            1 => ("bubble_a.s", "bio.tex"),
            2 => (magic + "bio2/bio_a.s", "biora02.tex"),
            3 => ("bubble_b.s", "biora01.tex"),
            4 => (magic + "bio3/bio_a.s", "bioga102.tex"),
            6 => (magic + "bio4/bio_a.s", "bioga2.tex"),
            7 => ("bubble_c.s", "bioga2.tex"),
            _ => throw new InvalidDataException("Unknown FFVII Bio texture binding.")
        };
        return LoadBillboard(file, [texture], (resource & 1) == 0 ? 7 : 6, _ => 0, TriangleBlend.AlphaAdd);
    }

    private void DrawBioGrid(ITriangleRenderer renderer, Ff7BattlePrimaryBioGridDraw draw, CameraView view)
    {
        if (draw.ScaleX == 0 || draw.ScaleY == 0)
        {
            return;
        }
        if ((uint)draw.Index >= 4)
        {
            throw new InvalidDataException("Invalid FFVII Bio grid index.");
        }
        int resource = draw.Index + (draw.Third ? 4 : 0);
        bioGrids ??= new EffectGridSurface[8];
        EffectGridSurface grid = bioGrids[resource] ??= LoadBioGrid(draw.Index, draw.Third);
        Vector3 anchor = view.Transform(draw.Origin.Position);
        Span<Vector3> positions = stackalloc Vector3[grid.Mesh.Vertices.Length];
        for (int index = 0; index < positions.Length; index++)
        {
            Vector3 point = grid.Mesh.Vertices[index];
            int x = ((int)point.X + draw.HorizontalOffset(index)) * draw.ScaleX >> 12;
            int y = (int)point.Y * draw.ScaleY >> 12;
            positions[index] = anchor + new Vector3(x, -y, 0);
        }
        DrawEffectGrid(renderer, view, grid, positions, TriangleBlend.Replace, Vector4.One, new(1f / 256), default);
    }

    private static void DrawEffectGrid(ITriangleRenderer renderer, CameraView view, EffectGridSurface grid, ReadOnlySpan<Vector3> positions, TriangleBlend blend, Vector4 color, Vector2 uvScale, Vector2 uvOffset)
    {
        TriangleMaterial material = new(grid.Texture, blend, TriangleDepthComparison.GreaterEqual, Sampler: TriangleSampler.PointClamp);
        foreach (Ff7BattleGridQuad face in grid.Mesh.Faces)
        {
            CameraSpaceVertex a = GridVertex(face.A, positions, color, uvScale, uvOffset);
            CameraSpaceVertex b = GridVertex(face.B, positions, color, uvScale, uvOffset);
            CameraSpaceVertex c = GridVertex(face.C, positions, color, uvScale, uvOffset);
            CameraSpaceVertex d = GridVertex(face.D, positions, color, uvScale, uvOffset);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
        }

        static CameraSpaceVertex GridVertex(Ff7BattleGridCorner corner, ReadOnlySpan<Vector3> positions, Vector4 color, Vector2 uvScale, Vector2 uvOffset)
        {
            return new(positions[corner.Index], (new Vector2(corner.U + 0.5f, corner.V + 0.5f) - uvOffset) * uvScale, color);
        }
    }

    private EffectGridSurface LoadBioGrid(int index, bool third)
    {
        Ff7BattleEffectGrid mesh = Ff7PcExecutableData.LoadBattleBioGrid(EffectInstallation(), index);
        int page = Math.Max(0, index - 1);
        string name = third ? $"bioga10{page}.tex" : $"biora0{page}.tex";
        PcTexture texture = ReadMagicTexture(MagicArchive(), name);
        return new(mesh, Ff7TextureDecoder.Decode(texture, paletteOverride: mesh.Palette));
    }

    private void DrawBioModel(ITriangleRenderer renderer, Ff7BattlePrimaryBioModelDraw draw, CameraView view)
    {
        if (draw.ScaleX == 0 || draw.ScaleY == 0)
        {
            return;
        }
        AnimatedEffectMesh animation = draw.Area ? bioArea ??= LoadBioModel(true) : bioSingle ??= LoadBioModel(false);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.ScaleX / 4096f, draw.ScaleY / 4096f, draw.ScaleX / 4096f) * Matrix4x4.CreateTranslation(draw.Origin.Position);
        DrawAnimatedEffectMesh(renderer, animation, draw.Frame, transform, draw.Brightness, view);
    }

    private AnimatedEffectMesh LoadBioModel(bool area)
    {
        string directory = area ? "ff7/data/battle/magic/bio4" : "ff7/data/battle/magic/bio3";
        Ff7BattleEffectModel model = Ff7BattleEffectModel.Read(MagicArchive(), directory, area ? "01.rsd" : "00.rsd");
        return new(model, Ff7PcExecutableData.LoadBattleBioAnimation(EffectInstallation(), model.Mesh, area));
    }

    private void DrawAnimatedEffectMesh(ITriangleRenderer renderer, AnimatedEffectMesh mesh, int frame, Matrix4x4 transform, byte brightness, CameraView view)
    {
        Ff7BattleVertexAnimation animation = mesh.Animation;
        if ((uint)frame >= animation.FrameCount)
        {
            throw new InvalidDataException("FFVII effect animation frame is outside its vertex bank.");
        }
        int start = frame * animation.FrameStride;
        for (int index = 0; index < mesh.CameraPositions.Length; index++)
        {
            Vector3 point = animation.Positions[start + animation.Indices[index]];
            mesh.CameraPositions[index] = view.Transform(Vector3.Transform(point, transform));
        }
        DrawModel(renderer, mesh.Model.Mesh, mesh.Model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, brightness), cameraPositions: mesh.CameraPositions, effectBlendMode: 1);
    }
}
