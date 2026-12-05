#if MEMORIA_DX12
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vector4 = System.Numerics.Vector4;

namespace Memoria.FF8.App.Tests;

internal sealed class NativeDx12RenderTargetProbe : Game
{
    private readonly GraphicsDeviceManager graphics;
    private readonly bool reuseResolvedTarget;
    private readonly Action<string>? report;
    private GpuTriangleRenderer? renderer;
    private RenderTarget2D[]? beforeReset;
    private bool completed;

    private NativeDx12RenderTargetProbe(bool reuseResolvedTarget, Action<string>? report)
    {
        this.reuseResolvedTarget = reuseResolvedTarget;
        this.report = report;
        graphics = new(this) { PreferredBackBufferWidth = 128, PreferredBackBufferHeight = 96, GraphicsProfile = GraphicsProfile.HiDef, SynchronizeWithVerticalRetrace = false };
        IsFixedTimeStep = false;
        InactiveSleepTime = TimeSpan.Zero;
    }

    internal static void Verify(bool reuseResolvedTarget, Action<string>? report = null)
    {
        using NativeDx12RenderTargetProbe probe = new(reuseResolvedTarget, report);
        probe.Run();
        Require(probe.completed, "The Direct3D 12 target reset check did not finish.");
    }

    protected override void Update(GameTime gameTime)
    {
        if (beforeReset is not null && graphics.PreferredBackBufferWidth != 160)
        {
            graphics.PreferredBackBufferWidth = 160;
            graphics.PreferredBackBufferHeight = 128;
            graphics.ApplyChanges();
        }
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        renderer ??= new GpuTriangleRenderer(GraphicsDevice) { ReuseResolvedTarget = reuseResolvedTarget };
        if (beforeReset is not null)
        {
            Require(beforeReset.All(target => target.IsDisposed), "The device reset retained a stale scene target.");
            _ = CheckStablePair(56, 48, 8);
            completed = true;
            Exit();
            return;
        }

        RenderTarget2D[] first = CheckStablePair(64, 64, 8);
        Require(first.All(target => target.MultiSampleCount == 4), "Expected the pinned native wrapper to report a clamped sample count of four.");
        Color[] eight = ReadPixels(renderer.Target);
        RenderTarget2D[] second = CheckStablePair(64, 64, 4);
        Require(first.All(target => target.IsDisposed), "Changing the request from eight to four retained an eight-sample target.");
        Color[] four = ReadPixels(renderer.Target);
        RenderTarget2D[] third = CheckStablePair(64, 64, 2);
        Require(second.All(target => target.IsDisposed), "Changing the request from four to two retained a four-sample target.");
        Color[] two = ReadPixels(renderer.Target);
        CheckCoverage(eight, 8);
        CheckCoverage(four, 4);
        CheckCoverage(two, 2);

        beforeReset = CheckStablePair(56, 48, 8);
        Require(third.All(target => target.IsDisposed), "Resizing retained a scene target with different dimensions.");
    }

    private RenderTarget2D[] CheckStablePair(int width, int height, int requestedSamples)
    {
        RenderTarget2D first = DrawTarget(width, height, requestedSamples);
        RenderTarget2D second = DrawTarget(width, height, requestedSamples);
        Require(ReferenceEquals(first, second) == reuseResolvedTarget, "The target count does not match the selected reuse mode.");
        Require(ReferenceEquals(first, DrawTarget(width, height, requestedSamples)) && ReferenceEquals(second, DrawTarget(width, height, requestedSamples)), "An unchanged request recreated a scene target.");
        return reuseResolvedTarget ? [first] : [first, second];
    }

    private RenderTarget2D DrawTarget(int width, int height, int requestedSamples)
    {
        GpuTriangleRenderer gpu = renderer!;
        gpu.RequestedMsaaSamples = requestedSamples;
        gpu.Begin(width, height, new Vector4(0, 0, 0, 1));
        TriangleVertex a = new(new(2.121f, 3.165f), 0.5f, 1, default, Vector4.One);
        TriangleVertex b = new(new(width - 1.311f, 5.027f), 0.5f, 1, default, Vector4.One);
        TriangleVertex c = new(new(5.581f, height - 2.733f), 0.5f, 1, default, Vector4.One);
        gpu.Draw(a, b, c, new TriangleMaterial(null));
        gpu.End();
        Require(gpu.Target.Width == width && gpu.Target.Height == height && gpu.TargetSampleRequest == requestedSamples, "The scene target did not publish the requested dimensions and sample count.");
        return gpu.Target;
    }

    private static Color[] ReadPixels(RenderTarget2D target)
    {
        Color[] pixels = new Color[target.Width * target.Height];
        target.GetData(pixels);
        return pixels;
    }

    private void CheckCoverage(Color[] pixels, int samples)
    {
        byte[] levels = pixels.Select(color => color.R).Distinct().Order().ToArray();
        string actual = $"Requested {samples} samples resolved red levels [{string.Join(", ", levels)}].";
        report?.Invoke(actual);
        // D3D implementations may round a UNORM resolve by a single channel value.
        bool IncludesLevel(byte value, int covered) => Math.Abs(value - (int)Math.Round(255.0 * covered / samples)) <= 1;
        Require(levels.All(value => Enumerable.Range(0, samples + 1).Any(covered => IncludesLevel(value, covered))) &&
            levels.Any(value => Enumerable.Range(0, samples / 2).Any(step => IncludesLevel(value, step * 2 + 1))), actual);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            renderer?.Dispose();
        }
        base.Dispose(disposing);
    }
}
#endif
