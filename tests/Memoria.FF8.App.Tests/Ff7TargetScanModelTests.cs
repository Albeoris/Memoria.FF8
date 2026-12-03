using System.Numerics;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7TargetScanModelTests
{
    [Fact]
    public void Scan_projects_native_negative_y_up_and_preserves_front_face_winding()
    {
        NativeBattleForeignSurface surface = new(new NativeBattleForeignRenderMaterial(new(null), Cull: true), [Vector2.Zero, Vector2.Zero, Vector2.Zero], [Vector4.One, Vector4.One, Vector4.One]);
        Ff7BattleActorFace face = new(new(0, -2, 0), new(-1, 1, 0), new(2, 1, 0), 0, 0, 0, null!) { Surface = surface };
        Ff7TargetScanModel model = new(new([face], []));
        TriangleCapture renderer = new();

        model.Render(renderer, yaw: 0, pitch: 0);

        var (top, right, left) = Assert.Single(renderer.Triangles);
        Assert.True(top.Y < right.Y);
        Assert.Equal(right.Y, left.Y);
        Assert.True(right.X > left.X);
    }

    private sealed class TriangleCapture : ITriangleRenderer
    {
        public List<(Vector2 A, Vector2 B, Vector2 C)> Triangles { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles.Add((a.Position, b.Position, c.Position));
        }

        public void End()
        {
        }
    }
}
