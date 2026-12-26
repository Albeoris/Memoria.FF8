using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel?[]? satelliteModels;
    private Ff7BattleBillboardRenderer? satelliteRocks;
    private Ff7BattleBillboardRenderer? satelliteLock;
    private PcTexture? satellitePage;

    private void DrawSatelliteBeam(ITriangleRenderer renderer, Ff7BattlePrimarySatelliteBeamDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        if (draw.Resource is -1 or -2 or 0 or 4)
        {
            DrawSatelliteSight(renderer, draw, view);
            return;
        }
        if (draw.Resource == 5)
        {
            satelliteRocks ??= LoadSatelliteSprite("rocks.s", 3);
            Matrix4x4 basis = draw.RockAxes();
            Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(new(basis.M11, basis.M12, basis.M13)), view.TransformDirection(new(basis.M21, basis.M22, basis.M23)));
            satelliteRocks.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, brightness: draw.Weight / 255f, opacity: 128f / 255, axes: axes);
            return;
        }
        Ff7BattleEffectModel model = SatelliteModel(draw.Resource);
        if (draw.Resource == 1)
        {
            Vector3 down = view.TransformDirection(Vector3.TransformNormal(Vector3.UnitY, BattleRigidPose.Rotation(draw.Rotation)));
            Vector3 right = new(-down.Y, down.X, 0);
            if (right.LengthSquared() == 0)
            {
                return;
            }
            right = Vector3.Normalize(right) * (draw.Scale / 4096f);
            down = Vector3.Normalize(down) * 0.5f;
            Matrix4x4 beam = new(right.X, -right.Y, right.Z, 0, down.X, -down.Y, down.Z, 0, 0, 0, 1, 0, 0, 0, 0, 1);
            Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.OffsetX);
            DrawCameraEffectModel(renderer, view, model, beam, anchor, draw.Weight, 1);
            return;
        }

        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f);
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawSatelliteSight(ITriangleRenderer renderer, Ff7BattlePrimarySatelliteBeamDraw draw, CameraView view)
    {
        PixelBounds viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        Vector2 scale = new(viewport.Width / 320f, viewport.Height / 240f);
        Vector2 origin = new(viewport.X, viewport.Y);
        if (draw.Resource == -1)
        {
            Vector4 red = new(192 / 255f, 0, 0, 1);
            TriangleVertex a = new(origin, 1, 1, default, red);
            TriangleVertex b = a with { Position = origin + new Vector2(viewport.Width, 0) };
            TriangleVertex c = a with { Position = origin + new Vector2(0, 166 * scale.Y) };
            TriangleVertex d = a with { Position = origin + new Vector2(viewport.Width, 166 * scale.Y) };
            TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.Always, false);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
            return;
        }
        Vector3 point = view.Transform(draw.Position.Position);
        if (point.Z <= 0)
        {
            return;
        }
        Vector2 screen = CameraSpaceTriangleSubmission.Project(new(point, default), view.Width, view.Height, view.Focal).Position;
        if (draw.Resource == -2)
        {
            if (renderer is not ILineRenderer lines)
            {
                throw new NotSupportedException("FFVII Satellite Beam requires a line renderer.");
            }
            float dx = draw.Scale * scale.X / 2;
            float dy = draw.Scale * scale.Y / 2;
            TriangleMaterial material = new(null, TriangleBlend.Replace, TriangleDepthComparison.Always, false);
            if (screen.X >= origin.X && screen.X < origin.X + viewport.Width)
            {
                float top = Math.Max(screen.Y - dy, origin.Y);
                float bottom = Math.Min(screen.Y + dy, origin.Y + 166 * scale.Y);
                if (bottom > top)
                {
                    lines.DrawLine(Vertex(screen.X, top), Vertex(screen.X, bottom), material);
                }
            }
            if (screen.Y >= origin.Y && screen.Y < origin.Y + 166 * scale.Y)
            {
                float left = Math.Max(screen.X - dx, origin.X);
                float right = Math.Min(screen.X + dx, origin.X + viewport.Width);
                if (right > left)
                {
                    lines.DrawLine(Vertex(left, screen.Y), Vertex(right, screen.Y), material);
                }
            }
            return;
        }

        Vector2 offset = Vector2.Truncate((screen - new Vector2(view.Width, view.Height) * 0.5f) / scale) + new Vector2(draw.OffsetX, draw.OffsetY);
        Vector3 anchor = new(offset.X * 8, -offset.Y * 8, view.NativeFocal * 8);
        if (draw.Resource == 4)
        {
            satelliteLock ??= LoadSatelliteSprite("lock_on.s", 2);
            satelliteLock.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }
        float size = draw.Scale / 4096f;
        Matrix4x4 reflection = Matrix4x4.CreateScale((draw.Frame & 1) != 0 ? -size : size, (draw.Frame & 2) != 0 ? -size : size, size);
        DrawCameraEffectModel(renderer, view, SatelliteModel(0), reflection, anchor, draw.Weight, 4, cull: false);

        static TriangleVertex Vertex(float x, float y) => new(new(x, y), 1, 1, default, Vector4.One);
    }

    private Ff7BattleBillboardRenderer LoadSatelliteSprite(string descriptor, int count)
    {
        satellitePage ??= ReadMagicTexture(MagicArchive(), "s_beam00.tex");
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(MagicArchive(), descriptor)), [satellitePage], _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != count)
        {
            throw new InvalidDataException("FFVII Satellite Beam lost the sprite sequence.");
        }
        return sprite;
    }

    private Ff7BattleEffectModel SatelliteModel(int resource)
    {
        satelliteModels ??= new Ff7BattleEffectModel?[9];
        string descriptor = resource switch
        {
            0 => "site.rsd",
            1 => "sbeam.rsd",
            2 => "impulse1.rsd",
            3 => "impulse2.rsd",
            6 => "s_beam.rsd",
            7 => "csbomber.rsd",
            8 => "nekkou.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Satellite Beam model.")
        };
        return satelliteModels[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/limit/s_beam/", descriptor, vertexScale: 100);
    }
}
