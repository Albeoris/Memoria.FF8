using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string Fire3SingleDirectory = "ff7/data/battle/magic/faiga/";
    private const string Fire3AreaDirectory = "ff7/data/battle/magic/faiga3/";
    private Ff7BattleBillboardRenderer? fire3Pulse;
    private Ff7BattleBillboardRenderer? fire3Particle;
    private Ff7BattleEffectModel? fire3Light;
    private Vector3[]? fire3LightPositions;
    private Ff7BattleEffectModel? fire3Ring;
    private Ff7BattleEffectModel? fire3Core;
    private Ff7BattleEffectModel? fire3Flame;
    private Ff7BattleExplosionMesh? fire3Explosion;
    private PixelImage? fire3Texture;

    private void DrawFire3Light(ITriangleRenderer renderer, Ff7BattlePrimaryFire3LightDraw draw, CameraView view)
    {
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Radius, view);
        float scale = draw.Scale / 4096f;
        if (!draw.Area)
        {
            Ff7BattleBillboardRenderer sprite = draw.Particle
                ? fire3Particle ??= LoadBillboard("faiga_1.s", ["faiga_4.tex"], 8, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true)
                : fire3Pulse ??= LoadBillboard("faiga_3.s", ["faiga_3.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
            sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
            return;
        }
        fire3Light ??= Ff7BattleEffectModel.Read(MagicArchive(), Fire3AreaDirectory, "light_1.rsd", vertexScale: 25);
        DrawBillboardLight(renderer, view, fire3Light, ref fire3LightPositions, anchor, scale, draw.Weight);
    }

    private void DrawFire3Mesh(ITriangleRenderer renderer, Ff7BattlePrimaryFire3MeshDraw draw, CameraView view)
    {
        if (draw.Area && draw.Resource == 0)
        {
            DrawFire3Explosion(renderer, draw, view);
            return;
        }
        Ff7BattleEffectModel model = (draw.Area, draw.Resource) switch
        {
            (false, 2) => fire3Core ??= Ff7BattleEffectModel.Read(MagicArchive(), Fire3SingleDirectory, "faiga_1.rsd", vertexScale: 75),
            (false, 3) => fire3Flame ??= Ff7BattleEffectModel.Read(MagicArchive(), Fire3SingleDirectory, "faiga_2.rsd", vertexScale: 75),
            (true, 3) => fire3Ring ??= Ff7BattleEffectModel.Read(MagicArchive(), Fire3AreaDirectory, "light_2.rsd", vertexScale: 50),
            _ => throw new InvalidDataException("FFVII Fire3 has an unknown model.")
        };
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawFire3Explosion(ITriangleRenderer renderer, Ff7BattlePrimaryFire3MeshDraw draw, CameraView view)
    {
        fire3Explosion ??= Ff7PcExecutableData.LoadBattleFire3Explosion(EffectInstallation());
        if (fire3Texture is null)
        {
            PcTexture page = ReadMagicTexture(MagicArchive(), "expl_1.tex");
            int palette = (fire3Explosion.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(page.Header.Span[0xE0..]);
            fire3Texture = Ff7TextureDecoder.Decode(page, paletteOverride: palette);
        }
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, 0, view);
        Vector3 scale = new(draw.Basis.Right.X / 4096f, -draw.Basis.Up.Y / 4096f, draw.Basis.Forward.Z / 4096f);
        float weight = 1 - draw.Fade / 4096f;
        Vector2 size = new(fire3Texture.Width, fire3Texture.Height);
        TriangleMaterial textured = new(fire3Texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        TriangleMaterial gouraud = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        foreach (Ff7BattleExplosionFace face in fire3Explosion.Faces)
        {
            TriangleMaterial material = face.Textured ? textured : gouraud;
            CameraSpaceVertex a = Vertex(face.A, face.Textured);
            CameraSpaceVertex b = Vertex(face.B, face.Textured);
            CameraSpaceVertex c = Vertex(face.C, face.Textured);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Vertex(face.D, face.Textured), c, view.Width, view.Height, view.Focal, material);
            }
        }

        CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner, bool texturedFace)
        {
            Vector3 position = anchor + fire3Explosion.Vertices[corner.Index] * scale;
            Vector2 uv = new Vector2(corner.U + 0.5f, corner.V + 0.5f) / size;
            Vector3 color = new(MathF.Round(corner.Red * weight), MathF.Round(corner.Green * weight), MathF.Round(corner.Blue * weight));
            if (texturedFace)
            {
                color = Vector3.Min(color * 2, new Vector3(255));
            }
            return new(position, uv, new(color / 255, 1));
        }
    }
}
