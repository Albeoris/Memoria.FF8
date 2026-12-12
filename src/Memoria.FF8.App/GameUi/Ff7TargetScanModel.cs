using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

internal sealed class Ff7TargetScanModel
{
    private Ff7BattleActorGeometry geometry;
    private readonly Vector3 center;
    private readonly float radius;
    private readonly float distance;
    private readonly float focal;
    private Vector2 framingOffset;
    private float framingScale = 1;

    public Ff7TargetScanModel(Ff7BattleActorGeometry geometry)
    {
        this.geometry = geometry;
        Vector3 min = new(float.PositiveInfinity);
        Vector3 max = new(float.NegativeInfinity);
        foreach ((Vector3 a, Vector3 b, Vector3 c) in geometry.FaceVertices())
        {
            min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
            max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
        }
        center = (min + max) / 2;
        radius = Vector3.Distance(min, max) / 2;
        if (!geometry.GuestFaces.IsEmpty && IsVisible)
        {
            radius = 0;
            foreach (var (a, b, c) in geometry.FaceVertices())
            {
                radius = Math.Max(radius, Vector3.Distance(a, center));
                radius = Math.Max(radius, Vector3.Distance(b, center));
                radius = Math.Max(radius, Vector3.Distance(c, center));
            }
        }
        distance = Math.Max(2, radius * 8);
        focal = TargetScanScreen.ModelHeight * 0.46f * distance / radius;
        if (!geometry.GuestFaces.IsEmpty && IsVisible)
        {
            focal = TargetScanScreen.ModelHeight * 0.46f * MathF.Sqrt(distance * distance - radius * radius) / radius;
        }
    }

    public bool IsVisible => float.IsFinite(radius) && radius > 0;

    public void UpdateGeometry(Ff7BattleActorGeometry current, bool keepDefaultViewInside = false)
    {
        geometry = current;
        if (!keepDefaultViewInside || geometry.GuestFaces.IsEmpty || !IsVisible)
        {
            return;
        }
        BattleCameraBasis camera = BattleCameraBasis.Create(new(new(0, 0, distance), Vector3.Zero));
        Vector2 min = new(float.PositiveInfinity);
        Vector2 max = new(float.NegativeInfinity);
        foreach (var (a, b, c) in geometry.FaceVertices())
        {
            Include(a);
            Include(b);
            Include(c);
        }
        if (float.IsFinite(min.X) && float.IsFinite(min.Y) && float.IsFinite(max.X) && float.IsFinite(max.Y))
        {
            framingScale = Math.Min(1, Math.Min(TargetScanScreen.ModelWidth / (max.X - min.X), TargetScanScreen.ModelHeight / (max.Y - min.Y)));
            Vector2 midpoint = new(TargetScanScreen.ModelWidth / 2f, TargetScanScreen.ModelHeight / 2f);
            min = midpoint + (min - midpoint) * framingScale;
            max = midpoint + (max - midpoint) * framingScale;
            framingOffset = new(Contain(min.X, max.X, TargetScanScreen.ModelWidth), Contain(min.Y, max.Y, TargetScanScreen.ModelHeight));
        }

        void Include(Vector3 point)
        {
            Vector3 position = camera.Transform(point - center);
            if (position.Z >= 1)
            {
                Vector2 projected = new(TargetScanScreen.ModelWidth / 2f + position.X / position.Z * focal, TargetScanScreen.ModelHeight / 2f - position.Y / position.Z * focal);
                min = Vector2.Min(min, projected);
                max = Vector2.Max(max, projected);
            }
        }

        static float Contain(float min, float max, float span)
        {
            return min < 0 ? -min : max > span ? span - max : 0;
        }
    }

    public void Render(ITriangleRenderer renderer, float yaw, float pitch)
    {
        if (!IsVisible)
        {
            return;
        }
        const int width = TargetScanScreen.ModelWidth;
        const int height = TargetScanScreen.ModelHeight;
        float fittedFocal = focal * framingScale;
        BattleCameraBasis camera = BattleCameraBasis.Create(new(new(0, 0, distance), Vector3.Zero));
        Matrix4x4 rotation = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateRotationX(pitch);
        renderer.Begin(width, height, Vector4.Zero, clearDepth: 0);
        try
        {
            foreach (Ff7BattleActorFace face in geometry.Faces)
            {
                Draw(face.A, face.B, face.C, face.Surface, false);
            }
            for (int index = 0; index < geometry.GuestFaces.Length; index++)
            {
                var (a, b, c) = geometry.GuestFaces[index];
                Draw(a, b, c, geometry.GuestSurfaces[index], true);
            }

            void Draw(Vector3 a, Vector3 b, Vector3 c, NativeBattleForeignSurface? geometryMaterial, bool nativeModel)
            {
                if (geometryMaterial is not { Material: NativeBattleForeignRenderMaterial surface })
                {
                    return;
                }
                // Native palette alpha marks semi-transparency; an isolated model preview keeps cutouts and opaque covered texels.
                TriangleMaterial material = surface.Material with { PreserveTargetAlpha = false, CompositeTargetAlpha = true, Blend = TriangleBlend.Alpha, ActorOpacityReplacesAlpha = nativeModel || surface.Material.ActorOpacityReplacesAlpha };
                CameraSpaceTriangleSubmission.Draw(renderer, Vertex(a, 0), Vertex(b, 1), Vertex(c, 2), width, height, fittedFocal, material, surface.Cull, clockwiseFront: true);

                CameraSpaceVertex Vertex(Vector3 point, int index)
                {
                    Vector3 position = Vector3.Transform(point - center, rotation);
                    Vector3 projected = camera.Transform(position);
                    projected.X += framingOffset.X / fittedFocal * projected.Z;
                    projected.Y -= framingOffset.Y / fittedFocal * projected.Z;
                    return new(projected, geometryMaterial.Uv[index], geometryMaterial.Colors[index]);
                }
            }
        }
        finally
        {
            renderer.End();
        }
    }
}
