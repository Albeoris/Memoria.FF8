using System.Numerics;
using Memoria.FF8.Rendering;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9MovieRenderingTests
{
    [Fact]
    public void MovieActorUsesTheInstalledGeometryAliasAndTheFieldAnimation()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX models and movie resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(100);
        MovieBackground movie = Assert.IsType<MovieBackground>(resources.ReadMovieBackground(0x105));
        FieldState state = new() { Map = field.Id };
        state.Actors[9] = new FieldActor { Flags = 1, Model = 222, Idle = 10359, Position = new Vector3(0, 0, 1030), ShadowDisabled = true };
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        Ff9FieldRenderer renderer = new(resources);
        MovieFrameRevision revision = new(new object(), 1);
        renderer.DrawMovie(gpu, field, state, movie, 90, new byte[48], 4, 3, revision, 640, 480);
        Color[] pixels = GpuTestDevice.Read(gpu.Target);
        Assert.Contains(pixels, p => p.R != 0 || p.G != 0 || p.B != 0);
    }

    [Fact]
    public void MaskDepthPreservesTheDecodedFrameAndOnlyClipsCoveredActors()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX models and movie resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(454);
        MovieBackground installed = Assert.IsType<MovieBackground>(resources.ReadMovieBackground(0x111));
        MovieMask last = installed.Masks[installed.Track.Frames.Count - 1];
        Assert.InRange(last.AtlasX + last.Width, 1, installed.ReadSheet(last.Sheet).Width);
        FieldCamera camera = installed.Track.CameraAt(0)! with { WorldToCamera = Matrix4x4.CreateTranslation(0, 100, 1100) };
        MovieTrack track = new(1, [new MovieSample(camera, 0)]);
        MovieMask mask = new(0, 0, 0, 1, 1, 0, 0, 2, 1);
        MovieBackground movie = new(track, new Dictionary<int, MovieMask> { [0] = mask }, _ => new UnityTexture2D("mask", 1, 1, 1, 1, [255]));
        FieldState state = new() { Map = field.Id };
        FieldActor actor = new() { Model = 98, Idle = 2715, ShadowDisabled = true };
        state.Actors[1] = actor;
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        Ff9FieldRenderer renderer = new(resources);
        MovieFrameRevision revision = new(new object(), 1);
        byte[] decoded = Enumerable.Repeat(new byte[] { 10, 30, 200, 255 }, 12).SelectMany(pixel => pixel).ToArray();
        Color[] video = Render(movie);
        Assert.Equal(new Color(10, 30, 200), video[120 * 320 + 80]);
        actor.Flags = 1;
        // Keep the movie pass's own coverage threshold and culling when comparing the visible half.
        Color[] full = Render(movie with { ReadSheet = _ => new UnityTexture2D("clear", 1, 1, 1, 1, [0]) });
        Color[] clipped = Render(movie);
        int hidden = 0;
        int visible = 0;
        for (int i = 0; i < full.Length; i++)
        {
            if (i % 320 < 160)
            {
                Assert.Equal(video[i], clipped[i]);
                hidden += video[i] != full[i] ? 1 : 0;
            }
            else
            {
                Assert.Equal(full[i], clipped[i]);
                visible += video[i] != full[i] ? 1 : 0;
            }
        }
        Assert.True(hidden > 0 && visible > 0);
        renderer.ReleaseMovie();
        Assert.True(clipped.AsSpan().SequenceEqual(Render(movie)));

        Color[] Render(MovieBackground background)
        {
            renderer.DrawMovie(gpu, field, state, background, 0, decoded, 4, 3, revision, 320, 240);
            return GpuTestDevice.Read(gpu.Target);
        }
    }
}
