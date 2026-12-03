using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleResourceProjectileTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CoinAndWeaponProjectilesDrawInstalledModelsAndContinueAfterRestore(bool coin)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        Ff7BattleRenderer renderer = new(archive, formation.LocationId, magic);
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, () => throw new InvalidOperationException("The shared projectile consumed combat randomness."));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), coin ? null : (byte)0, new(0, -350, -200), [new(200, -350, 200)]);
        for (int tick = 0; tick < 8; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
        }

        Ff7BattlePrimaryResourceProjectileDraw sample = state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().First();
        Vector3 position = sample.Position.Position;
        SceneCameraPlacement camera = new(position + new Vector3(150, -100, -500), position);
        Ff7BattleRenderFrame frame = new(camera, []);
        renderer.Render(gpu, 320, 240, frame);
        var background = GpuTestDevice.Read(gpu.Target);
        renderer.Render(gpu, 320, 240, frame with { PrimaryEffects = state });
        var projectile = GpuTestDevice.Read(gpu.Target);
        Assert.True(background.Zip(projectile).Count(pair => pair.First != pair.Second) > 20);

        Ff7BattlePrimaryState restored = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.Serialize(state))!;
        state = Ff7BattlePrimaryEffects.Advance(state, context);
        restored = Ff7BattlePrimaryEffects.Advance(restored, context);
        Assert.Equal(state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>(), restored.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>());
        Assert.DoesNotContain(state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>(), draw => draw.Position == sample.Position);
    }
}
