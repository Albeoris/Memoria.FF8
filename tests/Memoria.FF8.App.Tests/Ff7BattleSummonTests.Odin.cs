using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Vector3 = System.Numerics.Vector3;

namespace Memoria.FF8.App.Tests;

public sealed partial class Ff7BattleSummonTests
{
    [Fact]
    public void OriginalOdinSeparatesCapturedTargetAndReleasesIt()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII Odin checks.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        SceneBattleData scene = SceneBattleData.Read(formation);
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        int enemy = scene.Enemies.First().Placement.EnemyId;
        Ff7BattleActorVisual target = new(Ff7BattleRenderer.EnemyModelPrefix(enemy), Vector3.Zero, 0, 0, 0, enemy == 16 ? 0 : null)
        {
            Slot = 4,
            ModelModifiers = new(Visible: false)
        };
        Ff7BattleBraverPoint center = new(0, -340, 0);
        SceneCameraPlacement camera = new(new(0, -340, -5200), center.Position);
        Ff7BattlePrimaryOdinDraw cut = new(8, 0, center, Target: 4);
        Color[] empty = Render(null);
        Assert.True(empty.SequenceEqual(Render(cut)), "The capture pass exposed the hidden victim.");
        Color[] first = Render(cut with { Frame = 1 });
        Color[] split = Render(cut with { Frame = 6 });
        double top = AverageX(split, 56, 120) - AverageX(first, 56, 120);
        double bottom = AverageX(split, 120, 184) - AverageX(first, 120, 184);
        Assert.True(Math.Abs(top - 25) < 1 && Math.Abs(bottom + 25) < 1, $"Odin target fragments moved by {top} and {bottom}.");
        Assert.True(Render(null).SequenceEqual(empty), "Odin retained a target after the split.");
        Assert.True(Render(cut with { Frame = 6 }).SequenceEqual(split), "Odin did not recover its target capture on a cold frame.");

        Color[] Render(Ff7BattlePrimaryOdinDraw? draw)
        {
            Ff7BattlePrimaryState state = new() { HideScene = true, Draws = draw is null ? [] : [draw] };
            renderer.Render(gpu, 320, 240, new Ff7BattleRenderFrame(camera, [target]) { PrimaryEffects = state });
            return GpuTestDevice.Read(gpu.Target);
        }

        double AverageX(Color[] image, int start, int end)
        {
            int sum = 0;
            int count = 0;
            for (int i = start * 320; i < end * 320; i++)
            {
                if (image[i] != empty[i])
                {
                    sum += i % 320;
                    count++;
                }
            }
            Assert.True(count > 20, $"Only {count} Odin pixels in rows {start}..{end}.");
            return sum / (double)count;
        }
    }
}
