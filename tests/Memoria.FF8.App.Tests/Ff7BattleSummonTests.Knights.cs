using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Vector3 = System.Numerics.Vector3;

namespace Memoria.FF8.App.Tests;

public sealed partial class Ff7BattleSummonTests
{
    [Fact]
    public void OriginalKnightsDrawAllPosesAndOverlappingModels()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII Knights checks.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        Ff7BattleRenderer renderer = new(battle, formation.LocationId, magic);
        Ff7BattleCameraMath angles = Ff7PcExecutableData.LoadBattleCameraMath(installation);
        IReadOnlyList<string> banks = Ff7PcExecutableData.LoadSummonModels(installation).Banks(0x47);
        Ff7BattleSummonAnimation[] animations = banks.Select(bank => Ff7BattleSummonAnimation.Load(magic, bank)).ToArray();
        Ff7BattlePrimaryState stage = Ff7BattlePrimaryEffects.ScheduleKnights(new());
        for (int tick = 0; tick <= 84; tick++)
        {
            stage = Ff7BattlePrimaryEffects.Advance(stage);
        }
        Assert.True(stage.HideScene);
        int[] samples = [165, 219, 262, 324, 371, 401, 469, 519, 596, 703, 774, 835, 1007];
        Assert.Equal(samples.Length, animations.Length);
        for (int bank = 0; bank < samples.Length; bank++)
        {
            Ff7BattleSummonModelDraw draw = Pose(bank, samples[bank]);
            Vector3 center = Anchor(bank, draw);
            SceneCameraPlacement camera = new(center + new Vector3(4500, -2500, -6500), center);
            Color[] empty = Render(camera, null);
            Color[] actual = Render(camera, draw);
            Assert.True(Changed(empty, actual) > 20, $"No original Knight {bank + 1} geometry at {samples[bank]}.");
            Assert.True(empty.SequenceEqual(Render(camera, draw with { Transparency = 4096 })), $"Knight {bank + 1} remained visible after its fade.");
            Ff7BattleSummonModelDraw previous = Pose(bank, samples[bank] - 1);
            Assert.True(Render(camera, previous).SequenceEqual(Render(camera, draw, new(previous, 0))), $"Knight {bank + 1} changed rotation at the interpolation boundary.");
        }
        Ff7BattleSummonModelDraw first = Pose(0, 187);
        Ff7BattleSummonModelDraw second = Pose(1, 187);
        Vector3 midpoint = (Anchor(0, first) + Anchor(1, second)) / 2;
        SceneCameraPlacement wide = new(midpoint + new Vector3(14000, -7000, 0), midpoint);
        Color[] both = Render(wide, second with { Companion = first });
        Assert.True(Changed(both, Render(wide, first)) > 20 && Changed(both, Render(wide, second)) > 20, "Both active Knights must appear together.");
        Assert.True(Render(wide, first).SequenceEqual(Render(wide, second with { Companion = first, Transparency = 4096 })), "Fading the incoming Knight must leave its predecessor.");

        Ff7BattleSummonModelDraw Pose(int index, int age) => Ff7BattleKnights.Pose(angles, animations[index], index, age, 0, 0) ?? throw new InvalidOperationException($"Knight {index + 1} has no pose at {age}.");

        Vector3 Anchor(int index, Ff7BattleSummonModelDraw draw) => BattleRigidPose.BonePoint(animations[index].Model, animations[index].Frame(draw.Clip, draw.Frame), draw.WorldTransform(), 3, Vector3.Zero);

        Color[] Render(SceneCameraPlacement camera, Ff7BattleSummonModelDraw? summon, Ff7BattleSummonBlend? blend = null)
        {
            renderer.Render(gpu, 320, 240, new Ff7BattleRenderFrame(camera, []) { PrimaryEffects = stage, SummonModel = summon, SummonBlend = blend });
            return GpuTestDevice.Read(gpu.Target);
        }

        static int Changed(Color[] a, Color[] b) => a.Zip(b).Count(pair => pair.First.PackedValue != pair.Second.PackedValue);
    }
}
