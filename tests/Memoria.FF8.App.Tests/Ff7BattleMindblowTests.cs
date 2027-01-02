using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Vector3 = System.Numerics.Vector3;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleMindblowTests
{
    [Fact]
    public void OriginalMindblowDrawsBothMeshLayersAndParticles()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII Mindblow presentation checks.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        SceneCameraPlacement camera = SceneBattleData.Read(formation).Cameras[0];
        Ff7BattleRenderer renderer = new(battle, formation.LocationId, magic);
        Ff7BattleRenderFrame frame = new(camera, []);
        renderer.Render(gpu, 320, 240, frame);
        Color[] baseline = GpuTestDevice.Read(gpu.Target);
        Vector3 anchor = new(0, -450, 0);
        uint seed = 1;
        Ff7BattlePrimaryContext context = new((_, _, _) => anchor, _ => default, _ => 180, NextCrt, JointPoint: (_, _) => anchor, WeaponPoint: (_, offset) => anchor + offset);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleMindblow(new(), 0, 0x10);
        for (int callback = 0; callback < 45; callback++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            if (callback is 18 or 24)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.Serialize(primary))!;
                if (callback == 18)
                {
                    Ff7BattlePrimaryMindblowMeshDraw[] layers = primary.Draws.OfType<Ff7BattlePrimaryMindblowMeshDraw>().ToArray();
                    Assert.Equal(2, layers.Length);
                    Assert.False(layers[0].Inner);
                    Assert.True(layers[1].Inner);
                    Assert.All(layers, layer => Assert.Equal(new Ff7BattleBraverPoint(0, -450, -180), layer.Point));
                    Assert.Equal(new Ff7BattleSearchScopeBasis(new(421, -83, 0), new(83, 421, 0), new(0, 0, 430)), layers[0].Basis);
                    Assert.Equal(new Ff7BattleSearchScopeBasis(new(426, -227, 0), new(227, 426, 0), new(0, 0, 483)), layers[1].Basis);
                    AssertVisible([layers[0]], "first layer");
                    AssertVisible([layers[1]], "second layer");
                    AssertVisible(layers, "combined layers");
                }
                else
                {
                    Ff7BattlePrimaryMindblowParticleDraw[] impact = primary.Draws.OfType<Ff7BattlePrimaryMindblowParticleDraw>().ToArray();
                    Assert.Equal(60, impact.Length);
                    AssertVisible(impact, "impact particles");
                }
            }
        }
        Assert.False(primary.HasCallbacks);

        void AssertVisible(IReadOnlyList<Ff7BattlePrimaryDraw> draws, string layer)
        {
            Assert.NotEmpty(draws);
            renderer.Render(gpu, 320, 240, frame with { PrimaryEffects = primary with { Draws = draws } });
            Assert.True(baseline.Zip(GpuTestDevice.Read(gpu.Target)).Count(pair => pair.First.PackedValue != pair.Second.PackedValue) > 2, $"No original Mindblow pixels for {layer}.");
        }

        int NextCrt()
        {
            seed = unchecked(seed * 214013 + 2531011);
            return (int)(seed >> 16 & 32767);
        }
    }
}
