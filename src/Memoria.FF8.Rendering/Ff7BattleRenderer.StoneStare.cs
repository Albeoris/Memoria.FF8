using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string StoneStareDirectory = "ff7/data/battle/special/sekika/";
    private PcPolygonModel?[]? stoneStareModels;
    private Ff7BattleEffectModel? stoneStareLight;
    private PcTexture[]? stoneStareShell;
    private Ff7BattleBillboardRenderer?[]? stoneStareSprites;
    private Ff7BattleExplosionMesh? stoneStareMesh;
    private PixelImage? stoneStareSurface;
    private Vector2 stoneStarePageOrigin;

    private PcTexture[] StoneStareShell()
    {
        return stoneStareShell ??= [ReadMagicTexture(MagicArchive(), StoneStareDirectory + "isi1.tex")];
    }

    private void DrawStoneStareModel(ITriangleRenderer renderer, Ff7BattlePrimaryStoneStareModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        stoneStareModels ??= new PcPolygonModel?[11];
        Matrix4x4 transform = draw.Basis.Matrix;
        if (draw.Model == 2)
        {
            stoneStareLight ??= Ff7BattleEffectModel.Read(MagicArchive(), StoneStareDirectory, "hikari.rsd", vertexScale: 25);
            DrawCameraEffectModel(renderer, view, stoneStareLight, transform, view.Transform(draw.Position.Position), draw.Weight, 1, cull: false);
            return;
        }
        PcPolygonModel model = stoneStareModels[draw.Model] ??= LoadStoneStareModel(draw.Model);
        transform.Translation = draw.Position.Position;
        bool shell = draw.Model >= 3;
        DrawModel(renderer, model, shell ? StoneStareShell() : [], transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: shell ? 4 : 1);
    }

    private PcPolygonModel LoadStoneStareModel(int model)
    {
        string name = model switch
        {
            0 => "sarchi.p",
            1 => "sarchi1.p",
            >= 3 and <= 10 => $"ko{model - 2}.p",
            _ => throw new InvalidDataException("Unknown FFVII Stone Stare model.")
        };
        return PcPolygonModel.Read(Read(MagicArchive(), StoneStareDirectory + name), vertexScale: 25);
    }

    private void DrawStoneStareSprite(ITriangleRenderer renderer, Ff7BattlePrimaryStoneStareSpriteDraw draw, CameraView view)
    {
        stoneStareSprites ??= new Ff7BattleBillboardRenderer?[6];
        Ff7BattleBillboardRenderer sprite = stoneStareSprites[draw.Resource - 11] ??= LoadStoneStareSprite(draw.Resource);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Resource < 13 ? (byte)192 : (byte)255, 0, draw.Resource == 16 ? 1 : 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadStoneStareSprite(int resource)
    {
        return resource switch
        {
            11 => LoadBillboard(StoneStareDirectory + "hit11.s", [StoneStareDirectory + "hit1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            12 => LoadBillboard(StoneStareDirectory + "baku11.s", [StoneStareDirectory + "baku1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd),
            >= 13 and <= 15 => LoadBillboard(StoneStareDirectory + $"hikari{resource - 12}.s", [StoneStareDirectory + "hikari1.tex"], 6, _ => 0, TriangleBlend.AlphaAdd),
            16 => LoadSharedHitmarkBillboard(StoneStareDirectory + "jo_a.s", 8),
            _ => throw new InvalidDataException("Unknown FFVII Stone Stare sprite.")
        };
    }

    private void DrawStoneStareFracture(ITriangleRenderer renderer, Ff7BattlePrimaryStoneStareFractureDraw draw, CameraView view)
    {
        Ff7BattleExplosionMesh mesh = stoneStareMesh ??= Ff7PcExecutableData.LoadBattleStoneStare(EffectInstallation());
        if (stoneStareSurface is null)
        {
            PcTexture page = StoneStareShell()[0];
            ReadOnlySpan<byte> header = page.Header.Span;
            int palette = (mesh.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(header[0xE0..]);
            int u = (BinaryPrimitives.ReadInt32LittleEndian(header[0xE4..]) - 14 * 64) << 2;
            int v = BinaryPrimitives.ReadInt32LittleEndian(header[0xE8..]);
            stoneStarePageOrigin = new(u, v);
            stoneStareSurface = Ff7TextureDecoder.Decode(page, paletteOverride: palette);
        }
        Vector2 size = new(stoneStareSurface.Width, stoneStareSurface.Height);
        Vector4 color = new(new Vector3(draw.Brightness / 255f), 1);
        TriangleMaterial material = new(stoneStareSurface, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, Sampler: TriangleSampler.PointClamp);
        Matrix4x4 rotation = draw.Rotation.Matrix;
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            Ff7BattleExplosionFace face = mesh.Faces[i];
            Vector3 sum = mesh.Vertices[face.A.Index] + mesh.Vertices[face.B.Index] + mesh.Vertices[face.C.Index];
            Vector3 center = new((int)sum.X / 3, (int)sum.Y / 3, (int)sum.Z / 3);
            Vector3 offset = center + draw.Offset(i);
            CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
            {
                Vector3 local = Vector3.TransformNormal(mesh.Vertices[corner.Index] - center, rotation);
                Vector3 position = draw.Position.Position + (local + offset) * 2.5f;
                Vector2 uv = (new Vector2(corner.U + 0.5f, corner.V + 0.5f) - stoneStarePageOrigin) / size;
                return new(view.Transform(position), uv, color);
            }
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);
        }
    }
}
