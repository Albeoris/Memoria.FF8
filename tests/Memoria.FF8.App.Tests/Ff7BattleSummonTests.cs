using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed partial class Ff7BattleSummonTests
{
    [Fact]
    public void OriginalSummonModelsDrawTheirNativeMeshesAndClips()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII summon presentation checks.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        Ff7BattleRenderer renderer = new(battle, formation.LocationId, magic);
        SceneCameraPlacement camera = new(new(4500, -2100, -4500), new(0, -350, 0));
        Ff7BattleRenderFrame frame = new(camera, []);
        renderer.Render(gpu, 320, 240, frame);
        Color[] baseline = GpuTestDevice.Read(gpu.Target);
        foreach (bool fat in new[] { false, true })
        {
            foreach (int clip in new[] { 0, 1 })
            {
                Ff7BattleSummonModelDraw model = new(fat, clip, 2, new(0, 0, 0), 0);
                renderer.Render(gpu, 320, 240, frame with { SummonModel = model });
                Color[] actual = GpuTestDevice.Read(gpu.Target);
                Assert.True(baseline.Zip(actual).Count(pair => pair.First.PackedValue != pair.Second.PackedValue) > 20, $"No original summon geometry for alternate={fat} and clip {clip}.");
            }
        }

        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        Color[] chocoMog = Render(new(false, 0, 2, new(0, 0, 0), 0));
        Ff7BattleSummonModelDraw start = new(false, 0, 2, new(0, 0, 0), 0);
        Ff7BattleSummonModelDraw end = start with { Frame = 3, Position = new(900, -100, 0), Yaw = 256 };
        Color[] arrived = Render(end);
        renderer.Render(gpu, 320, 240, frame with { SummonModel = end, SummonBlend = new(start, 0) });
        Assert.True(chocoMog.SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        renderer.Render(gpu, 320, 240, frame with { SummonModel = end, SummonBlend = new(start, 1) });
        Assert.True(arrived.SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        renderer.Render(gpu, 320, 240, frame with { SummonModel = end, SummonBlend = new(start, 0.5f) });
        Color[] middle = GpuTestDevice.Read(gpu.Target);
        Assert.False(middle.SequenceEqual(chocoMog));
        Assert.False(middle.SequenceEqual(arrived));
        Assert.False(middle.SequenceEqual(baseline));
        foreach ((byte attack, int clip, int clipFrame) in new (byte, int, int)[] { (0x39, 0, 40), (0x42, 2, 10) })
        {
            string bank = models.Banks(attack).Single();
            Ff7BattleSummonModelDraw draw = new(false, clip, clipFrame, new(0, 0, 0), 0) { ModelBank = bank };
            Color[] pixels = Render(draw);
            Ff7BattleSummonAnimation animation = Ff7BattleSummonAnimation.Load(magic, bank);
            renderer.Render(gpu, 320, 240, frame with { SummonModel = draw, SummonAnimation = animation });
            Assert.True(pixels.SequenceEqual(GpuTestDevice.Read(gpu.Target)), "The shared encounter clip bank changed the rendered pose.");
            Assert.True(baseline.Zip(pixels).Count(pair => pair.First != pair.Second) > 20, $"Summon 0x{attack:X2} must draw visible geometry from its installed model bank.");
            Assert.True(chocoMog.Zip(pixels).Count(pair => pair.First != pair.Second) > 20, $"Summon 0x{attack:X2} must draw a distinct installed model.");
            Assert.True(pixels.Zip(Render(draw with { Scale = 2048 })).Count(pair => pair.First != pair.Second) > 20, $"Scale must change the rendered silhouette of summon 0x{attack:X2}.");
            Assert.True(baseline.SequenceEqual(Render(draw with { Transparency = 4096 })), $"A fully faded summon 0x{attack:X2} must leave the arena unchanged.");
        }

        Color[] Render(Ff7BattleSummonModelDraw summon)
        {
            renderer.Render(gpu, 320, 240, frame with { SummonModel = summon });
            return GpuTestDevice.Read(gpu.Target);
        }
    }
}
