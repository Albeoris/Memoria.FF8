using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7BattleSummonTerrainTests
{
    [Fact]
    public void AdjacentFramesReuseOneCaptureAndReleaseItAfterTheSurface()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        var installation = Ff7Installation.Discover(directory!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        var formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        var renderer = new Ff7BattleRenderer(archive, formation.LocationId);
        TerrainCapture capture = new();
        SceneCameraPlacement eye = new(new(150, -6200, -6900), new(0, -1250, 500));
        Ff7BattleRenderFrame empty = new(eye, []);
        WeakReference retired = DrawSurfaces(renderer, capture, empty);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(retired.IsAlive);
        GC.KeepAlive(renderer);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DrawSurfaces(Ff7BattleRenderer renderer, TerrainCapture capture, Ff7BattleRenderFrame empty)
    {
        Ff7BattleSummonSpace space = new(0, 0);
        Draw(new Ff7BattlePrimaryKjataGroundDraw(space, 14));
        Draw(new Ff7BattlePrimaryKjataGroundDraw(space, 15));
        Assert.Equal(1, capture.Readbacks);
        Assert.Equal((256, 256), capture.Size);
        Draw(new Ff7BattlePrimaryKjataGroundDraw(new(800, 2048), 16));
        Assert.Equal(2, capture.Readbacks);
        Draw(new Ff7BattlePrimaryPhoenixGroundDraw(space, 28));
        Assert.Equal(3, capture.Readbacks);
        Assert.Equal((192, 192), capture.Size);
        Assert.NotNull(capture.Page);
        var prior = capture.Page;
        renderer.Render(capture, 320, 240, empty);
        Draw(new Ff7BattlePrimaryPhoenixGroundDraw(space, 28));
        Assert.Equal(4, capture.Readbacks);
        Assert.NotSame(prior, capture.Page);
        Assert.NotNull(capture.Page);
        renderer.Render(capture, 320, 240, empty);
        return capture.Page;

        void Draw(Ff7BattlePrimaryDraw packet)
        {
            renderer.Render(capture, 320, 240, empty with { PrimaryEffects = new() { Draws = [packet] } });
        }
    }

    private sealed class TerrainCapture : ITriangleRenderer, IFramebufferCaptureRenderer
    {
        private int width;
        private int height;
        public (int Width, int Height) Size { get; private set; }
        public int Readbacks { get; private set; }
        public WeakReference? Page { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            this.width = width;
            this.height = height;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (Page == null && material.Texture is { } texture && texture.Pixels[0] is { R: 17, G: 37, B: 123 })
            {
                Page = new WeakReference(texture);
            }
        }

        public bool TryCaptureArgb(out uint[] pixels)
        {
            Size = (width, height);
            Readbacks++;
            pixels = new uint[width * height];
            Array.Fill(pixels, 0xFF11257Bu);
            Page = null;
            return true;
        }

        public void End()
        {
        }
    }
}
