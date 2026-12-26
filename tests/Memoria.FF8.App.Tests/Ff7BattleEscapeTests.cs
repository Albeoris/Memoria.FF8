using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleEscapeTests
{
    [Fact]
    public void CapturedSceneDistortsBreaksAndReleases()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(311)!;
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        CaptureCounter counter = new(gpu);
        SceneCameraPlacement camera = new(new(150, -1100, -6500), new(0, -620, 0));
        Ff7BattleActorVisual actor = new(Ff7BattleRenderer.PartyModelPrefix(0), Vector3.Zero, 0, 0, 0) { ShadowSuppressed = true };
        Ff7BattleRenderFrame frame = new(camera, [actor]);
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleEscape(new(), random.NextCrt);
        renderer.Render(counter, 320, 240, frame);
        Color[] original = GpuTestDevice.Read(gpu.Target);
        Color[]? ripple = null;
        Ff7BattlePrimaryState? resumed = null;
        for (int tick = 0; tick <= 65; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary);
            if (tick is 0 or 20 or 34 or 60 or 65)
            {
                renderer.Render(counter, 320, 240, frame with { PrimaryEffects = primary });
                Assert.Equal(1, counter.Reads);
                Color[] pixels = GpuTestDevice.Read(gpu.Target);
                if (tick == 0)
                {
                    Assert.True(Changed(original, pixels) > 100, "The captured image must already distort the visible scene.");
                }
                if (tick == 20)
                {
                    ripple = pixels;
                    Assert.True(Visible(pixels) > 100 && Changed(original, pixels) > 100);
                }
                if (tick == 34)
                {
                    Assert.True(Visible(pixels) > 100 && Changed(ripple!, pixels) > 100);
                    resumed = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                    Ff7BattleRenderer cold = new(archive, formation.LocationId);
                    CaptureCounter copy = new(gpu);
                    cold.Render(copy, 320, 240, frame with { PrimaryEffects = resumed });
                    Assert.Equal(0, Changed(pixels, GpuTestDevice.Read(gpu.Target)));
                    cold.Render(copy, 320, 240, frame with { PrimaryEffects = Ff7BattlePrimaryEffects.Advance(resumed) });
                    Assert.Equal(1, copy.Reads);
                }
                if (tick >= 60)
                {
                    Assert.Equal(0, Visible(pixels));
                }
            }
        }
        Assert.False(primary.HasCallbacks);
        renderer.Render(counter, 320, 240, frame with { PrimaryEffects = resumed });
        Assert.Equal(2, counter.Reads);
        renderer.Render(counter, 320, 240, frame);
        Assert.Equal(0, Changed(original, GpuTestDevice.Read(gpu.Target)));

        static int Visible(Color[] pixels) => pixels.Count(pixel => (pixel.PackedValue & 0x00FFFFFF) != 0);

        static int Changed(Color[] a, Color[] b) => a.Zip(b).Count(pair => pair.First.PackedValue != pair.Second.PackedValue);
    }

    [Fact]
    public void TimeDamageReusesOneFrameUntilContactAndReleasesIt()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(311)!;
        Ff7BattleRenderer renderer = new(archive, formation.LocationId, magic);
        CaptureCounter counter = new(gpu);
        SceneCameraPlacement camera = new(new(150, -1100, -6500), new(0, -620, 0));
        Ff7BattleRenderFrame frame = new(camera, [new(Ff7BattleRenderer.PartyModelPrefix(0), Vector3.Zero, 0, 0, 0) { ShadowSuppressed = true }]);
        renderer.Render(counter, 320, 240, frame);
        Color[] original = GpuTestDevice.Read(gpu.Target);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleTimeDamage(new(), 1, new(0, -500, 0));
        Ff7BattlePrimaryState? resumed = null;
        Color[]? lens = null;
        for (int age = 0; age <= 53; age++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary);
            if (age is 4 or 14 or 25 or 38 or 39 or 48 or 53)
            {
                renderer.Render(counter, 320, 240, frame with { PrimaryEffects = primary });
                Assert.Equal(1, counter.Reads);
                Color[] pixels = GpuTestDevice.Read(gpu.Target);
                if (age == 14)
                {
                    lens = pixels;
                    resumed = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                    Ff7BattleRenderer cold = new(archive, formation.LocationId, magic);
                    CaptureCounter copy = new(gpu);
                    cold.Render(copy, 320, 240, frame with { PrimaryEffects = resumed });
                    Assert.Equal(pixels, GpuTestDevice.Read(gpu.Target));
                    cold.Render(copy, 320, 240, frame with { PrimaryEffects = Ff7BattlePrimaryEffects.Advance(resumed) });
                    Assert.Equal(1, copy.Reads);
                }
                if (age == 25)
                {
                    Assert.True(lens!.Zip(pixels).Count(pair => pair.First != pair.Second) > 100);
                }
                if (age == 39)
                {
                    Ff7BattleRenderer late = new(archive, formation.LocationId, magic);
                    late.Render(counter, 320, 240, frame with { PrimaryEffects = primary });
                    Assert.Equal(1, counter.Reads);
                    Assert.Equal(pixels, GpuTestDevice.Read(gpu.Target));
                }
                if (age == 53)
                {
                    Assert.Equal(original, pixels);
                }
            }
        }
        renderer.Render(counter, 320, 240, frame with { PrimaryEffects = resumed });
        Assert.Equal(2, counter.Reads);
    }

    private sealed class CaptureCounter(GpuTriangleRenderer gpu) : ITriangleRenderer, IFramebufferCaptureRenderer
    {
        public int Reads { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1) => gpu.Begin(width, height, clearColor, clearDepth);

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material) => gpu.Draw(a, b, c, material);

        public void End() => gpu.End();

        public bool TryCaptureArgb(out uint[] pixels)
        {
            Reads++;
            return gpu.TryCaptureArgb(out pixels);
        }

        public bool TryCaptureArgb(int sourceWidth, int sourceHeight, Memoria.FF8.Runtime.PixelBounds sourceBounds, int destinationWidth, int destinationHeight, out uint[] pixels)
        {
            Reads++;
            return gpu.TryCaptureArgb(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight, out pixels);
        }
    }
}
