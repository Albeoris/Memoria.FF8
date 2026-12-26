using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string ColdSnapDirectory = "ff7/data/battle/special/reito/";
    private const string AvalancheDirectory = "ff7/data/battle/special/nadare/";
    private FrozenAssets? coldSnapAssets;
    private FrozenAssets? avalancheAssets;

    private sealed class FrozenAssets(bool avalanche)
    {
        public readonly string Path = avalanche ? AvalancheDirectory : ColdSnapDirectory;
        public readonly Ff7BattleBillboardRenderer?[] Sprites = new Ff7BattleBillboardRenderer?[3];
        public readonly PcPolygonModel?[] Models = new PcPolygonModel?[avalanche ? 1 : 10];
        public PcTexture[]? Ice;
        public PcTexture[]? Mist;
        public Ff7BattleFrozenShell? Shell;
        public PixelImage? Surface;
        public Vector2 PageOrigin;
    }

    private FrozenAssets FrozenResources(bool avalanche)
    {
        return avalanche ? avalancheAssets ??= new(true) : coldSnapAssets ??= new(false);
    }

    private void DrawFrozenModel(ITriangleRenderer renderer, Ff7BattlePrimaryFrozenModelDraw draw, CameraView view)
    {
        FrozenAssets assets = FrozenResources(draw.Avalanche);
        int index = draw.Avalanche ? 0 : draw.Model;
        if (assets.Models[index] is not { } model)
        {
            string name = draw.Avalanche ? "nadare1.p" : index switch { 0 => "gan1.p", 9 => "kemu.p", _ => $"ko{index}.p" };
            assets.Models[index] = model = PcPolygonModel.Read(Ff7BattleEffectModel.ReadMember(MagicArchive(), assets.Path, name), vertexScale: 25);
        }
        PcTexture[] pages = index switch
        {
            0 when draw.Avalanche => assets.Mist ??= [ReadMagicTexture(MagicArchive(), "yuki.tex")],
            0 => [],
            9 => assets.Mist ??= [ReadMagicTexture(MagicArchive(), "kemu.tex")],
            _ => assets.Ice ??= [ReadMagicTexture(MagicArchive(), assets.Path + "ko-2.tex")]
        };
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model, pages, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Avalanche && draw.Model == 0 ? 4 : 1);
    }

    private void DrawFrozenSprite(ITriangleRenderer renderer, Ff7BattlePrimaryFrozenSpriteDraw draw, CameraView view)
    {
        FrozenAssets assets = FrozenResources(draw.Avalanche);
        int index = draw.Resource - (draw.Avalanche ? 2 : 10);
        Ff7BattleBillboardRenderer sprite = assets.Sprites[index] ??= LoadFrozenSprite(assets.Path, draw.Resource);
        if (draw.Basis is { } basis)
        {
            Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
            sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, opacity: 128f / 255, axes: axes);
            return;
        }
        int scale = draw.Resource switch { 2 => 12288, 3 => 6144, 10 => 4096, _ => 8192 };
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, scale, 255, 0, 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadFrozenSprite(string path, int resource)
    {
        if (resource is 4 or 11)
        {
            PcTexture atlas = cureTexture ?? throw new InvalidOperationException("FFVII ice particles require the shared effect texture.");
            IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(MagicArchive(), path + (resource == 4 ? "jo_a.s" : "jo_1.s")));
            if (frames.Count != 8)
            {
                throw new InvalidDataException("Unexpected FFVII ice particle animation length.");
            }
            return new(frames, [atlas], _ => 0, TriangleBlend.AlphaAdd);
        }
        return resource switch
        {
            2 or 10 => LoadBillboard(path + "baku1.s", [path + "baku1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            3 => LoadBillboard(path + "hit1.s", [path + "hit1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            12 => LoadBillboard(path + "hassya.s", [path + "hassya.tex"], 4, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII ice particle.")
        };
    }

    private void DrawFrozenShell(ITriangleRenderer renderer, Ff7BattlePrimaryFrozenShellDraw draw, CameraView view)
    {
        FrozenAssets assets = FrozenResources(draw.Avalanche);
        Ff7BattleFrozenShell shell = assets.Shell ??= Ff7PcExecutableData.LoadBattleFrozenShell(EffectInstallation(), draw.Avalanche);
        Ff7BattleExplosionMesh mesh = shell.Mesh;
        if (assets.Surface is null)
        {
            assets.Ice ??= [ReadMagicTexture(MagicArchive(), assets.Path + "ko-2.tex")];
            PcTexture page = assets.Ice[0];
            ReadOnlySpan<byte> header = page.Header.Span;
            int palette = (mesh.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(header[0xE0..]);
            int u = (BinaryPrimitives.ReadInt32LittleEndian(header[0xE4..]) - (draw.Avalanche ? 13 : 12) * 64) << 2;
            int v = BinaryPrimitives.ReadInt32LittleEndian(header[0xE8..]);
            assets.PageOrigin = new(u, v);
            assets.Surface = Ff7TextureDecoder.Decode(page, paletteOverride: palette);
        }
        Vector2 size = new(assets.Surface.Width, assets.Surface.Height);
        TriangleMaterial material = new(assets.Surface, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, Sampler: TriangleSampler.PointClamp);
        float scale = draw.Avalanche ? 1.25f : 2.5f;
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            Ff7BattleExplosionFace face = mesh.Faces[i];
            int age = draw.FallAge(shell.FallRanks[i]);
            int gray = Math.Max(0, face.A.Red - age * 16);
            if (gray == 0)
            {
                continue;
            }
            Vector4 color = new(new Vector3(Math.Min(255, gray * 2) / 255f), 1);
            Vector3 offset = draw.Position.Position + new Vector3(0, age * 50, 0);
            CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
            {
                Vector3 position = offset + mesh.Vertices[corner.Index] * scale;
                Vector2 uv = (new Vector2(corner.U + 0.5f, corner.V + 0.5f) - assets.PageOrigin) / size;
                return new(view.Transform(position), uv, color);
            }
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);
        }
    }
}
