using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string StardustRayDirectory = "ff7/data/battle/limit3/s_d/";
    private Ff7BattleBillboardRenderer?[]? stardustRaySprites;
    private Ff7BattleEffectModel? stardustRayStreak;
    private Ff7BattleEffectModel? stardustRayRing;
    private PixelImage? stardustRaySky;
    private ImmutableArray<short> stardustRayOffsets;

    private void DrawStardustRay(ITriangleRenderer renderer, Ff7BattlePrimaryStardustRayDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        Ff7BattleParticlePoint p = draw.Position;
        switch (draw.Resource)
        {
            case 0:
                stardustRaySky ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "ster1.tex"), paletteOverride: 0);
                DrawStardustSky(renderer, draw, view, stardustRaySky);
                break;
            case 4:
                stardustRayStreak ??= Ff7BattleEffectModel.Read(MagicArchive(), StardustRayDirectory, "kou1.rsd", 25);
                Matrix4x4 streak = Matrix4x4.CreateScale(draw.Scale / 4096f) * BattleRigidPose.Rotation(new(0, 0, -1234));
                DrawCameraEffectModel(renderer, view, stardustRayStreak, streak, new(p.X, -p.Y, p.Z), draw.Weight, 1);
                break;
            case 5:
                stardustRayRing ??= Ff7BattleEffectModel.Read(MagicArchive(), StardustRayDirectory, "wa.rsd", 50);
                Matrix4x4 ring = Matrix4x4.CreateScale(draw.Scale / 4096f);
                ring.Translation = new(p.X, p.Y, p.Z);
                DrawModel(renderer, stardustRayRing.Mesh, stardustRayRing.Textures, ring, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
                break;
            case 6:
                StardustRaySprite(6).Draw(renderer, draw.Frame, SpriteAnchor(p.X, p.Y, p.Z, draw.Scale >> 4, view), view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
                break;
            default:
                DrawStardustParticles(renderer, draw, view);
                break;
        }
    }

    private Ff7BattleBillboardRenderer StardustRaySprite(int resource)
    {
        stardustRaySprites ??= new Ff7BattleBillboardRenderer?[7];
        return stardustRaySprites[resource] ??= resource switch
        {
            1 => LoadBillboard(StardustRayDirectory + "hosi.s", ["hosi.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
            2 => LoadBillboard(StardustRayDirectory + "hosi1.s", ["hosi1.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
            3 => LoadBillboard("snow.s", [StardustRayDirectory + "snow.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true),
            6 => LoadSharedHitmarkBillboard(StardustRayDirectory + "jo_c04.s", 6, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("FFVII Stardust Ray has an unknown sprite.")
        };
    }

    private static void DrawStardustSky(ITriangleRenderer renderer, Ff7BattlePrimaryStardustRayDraw draw, CameraView view, PixelImage texture)
    {
        PixelBounds viewport = ViewportLayout.Fit(640, 480, view.Width, view.Height);
        Vector2 scale = new(viewport.Width / 640f, viewport.Height / 480f);
        Vector4 color = new(new Vector3(draw.Weight / 128f), 1);
        TriangleMaterial material = new(texture, TriangleBlend.AlphaAdd, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp) { AlphaMultiplier = 128f / 255 };
        foreach (Ff7BattleParticlePoint point in draw.Sky)
        {
            float u = point.Z == 0 ? 32 : 0;
            TriangleVertex a = Corner(0, 0);
            TriangleVertex b = Corner(32, 0);
            TriangleVertex c = Corner(0, 32);
            TriangleVertex d = Corner(32, 32);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);

            TriangleVertex Corner(int x, int y)
            {
                Vector2 position = new(viewport.X + (x + point.X) * scale.X, viewport.Y + (y + point.Y) * scale.Y);
                Vector2 uv = new((u + (x == 0 ? 0.5f : 31.5f)) / texture.Width, (y == 0 ? 0.5f : 31.5f) / texture.Height);
                return new(position, 0.2f, 0.2f, uv, color);
            }
        }
    }

    private void DrawStardustParticles(ITriangleRenderer renderer, Ff7BattlePrimaryStardustRayDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = StardustRaySprite(draw.Resource);
        int cursor = draw.Frame;
        if (draw.Resource == 3 && stardustRayOffsets.IsDefault)
        {
            stardustRayOffsets = Ff7PcExecutableData.LoadBattleStardustRayOffsets(EffectInstallation());
        }
        foreach (Ff7BattleStardustParticle particle in draw.Particles)
        {
            if (particle.Scale == 0)
            {
                continue;
            }
            Ff7BattleParticlePoint point = particle.Position;
            int shade = draw.Resource == 1 ? Math.Min(128, 256 - 8 * particle.Age) : 128 - 4 * particle.Age;
            Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, particle.Scale >> 3, view);
            Ff7BattleBillboardRenderer.Axes? axes = null;
            if (draw.Resource == 1)
            {
                Matrix4x4 rotation = BattleRigidPose.Rotation(new(0, 0, particle.Angle));
                axes = new(new(rotation.M11, -rotation.M12, 0), new(rotation.M21, -rotation.M22, 0));
            }
            sprite.Draw(renderer, 0, position, view.Width, view.Height, view.Focal, particle.Scale / 4096f, brightness: shade / 128f, opacity: 128f / 255, axes: axes);
            if (particle.Rays > 0)
            {
                DrawStardustRays(renderer, view, particle, shade, ref cursor);
            }
        }
    }

    private void DrawStardustRays(ITriangleRenderer renderer, CameraView view, Ff7BattleStardustParticle particle, int shade, ref int cursor)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Stardust Ray requires ordered line rendering.");
        }
        Vector3 center = new(particle.Position.X, particle.Position.Y, particle.Position.Z);
        Vector3 anchor = view.Transform(center);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Vector4 color = new(new Vector3(shade / 255f), 1);
        for (int i = 0; i < particle.Rays; i++)
        {
            Vector3 offset = new(stardustRayOffsets[++cursor & 255], stardustRayOffsets[++cursor & 255], stardustRayOffsets[++cursor & 255]);
            Ray(view.Transform(center + offset));
            Ray(view.Transform(center - offset));
        }

        void Ray(Vector3 end)
        {
            if (anchor.Z > 0 && end.Z > 0)
            {
                lines.DrawLine(Project(anchor, color), Project(end, new(0, 0, 0, 1)), material);
            }
        }

        TriangleVertex Project(Vector3 point, Vector4 vertexColor)
        {
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero, vertexColor), view.Width, view.Height, view.Focal);
            return new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, vertexColor);
        }
    }
}
