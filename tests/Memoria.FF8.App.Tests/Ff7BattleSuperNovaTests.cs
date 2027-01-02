using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleSuperNovaTests
{
    [Fact]
    public void OriginalCameraVisitsEveryLayerAndReleasesTheArena()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(path), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(path!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleRenderer renderer = new(archive, 57, magic, effectInstallation: installation);
        Ff7BattleSummonCameraContext cameraContext = new(0, Ff7PcExecutableData.LoadBattlePlacement(installation).Angles);
        IReadOnlyList<short> script = Ff7PcExecutableData.LoadBattleActorModelResources(installation).SuperNovaCamera!.Value;
        Ff7BattleSummonCameraState camera = new();
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, ActorRootZ: _ => 1000)
        {
            ModelMask = 0x17,
            SuperNovaProjection = () => (new(-68, -2968, -14049), new(camera.Focus.Point.X, (short)(camera.Focus.Point.X >> 15), camera.Focus.Point.Y))
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSuperNova(new(), 4, 7);
        SceneCameraPlacement initial = new(new(0, -3000, 15000), new(0, -3000, -5000));
        renderer.Render(gpu, 320, 240, new(initial, []));
        var arena = GpuTestDevice.Read(gpu.Target);
        renderer.Render(gpu, 320, 240, new(initial, []) { PrimaryEffects = new() { HideScene = true } });
        var blank = GpuTestDevice.Read(gpu.Target);
        Assert.False(arena.SequenceEqual(blank));
        HashSet<string> observed = [];
        HashSet<string> emitted = [];
        for (int tick = 0; tick <= 1811; tick++)
        {
            int time = tick - 65;
            if (time >= -1)
            {
                camera = Ff7BattleSummonCamera.Advance(camera, script, cameraContext);
            }
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (state.Draws.Count == 0)
            {
                continue;
            }
            SceneCameraPlacement eye = new(camera.Position.Point.ToVector(), camera.Focus.Point.ToVector());
            foreach (var group in state.Draws.GroupBy(Key))
            {
                if (observed.Contains(group.Key) || !emitted.Add(group.Key) && time % 5 != 0)
                {
                    continue;
                }
                Ff7BattlePrimaryState isolated = new() { Draws = group.ToArray(), HideScene = true };
                renderer.Render(gpu, 320, 240, new(eye, []) { PrimaryEffects = isolated });
                if (blank.Zip(GpuTestDevice.Read(gpu.Target)).Count(pair => pair.First != pair.Second) > 8)
                {
                    observed.Add(group.Key);
                }
            }
        }
        Assert.True(camera.Retired);
        Assert.False(state.HasCallbacks);
        Assert.Empty(state.Draws);
        renderer.Render(gpu, 320, 240, new(initial, []));
        Assert.Equal(arena, GpuTestDevice.Read(gpu.Target));
        // The last explosion model is submitted with full native transparency.
        Assert.True(emitted.Remove("Sun 26 False"));
        Assert.DoesNotContain("Sun 26 False", observed);
        Assert.True(observed.Count >= 48, $"Only {observed.Count} Super Nova layers visible.");
        Assert.Empty(emitted.Except(observed));

        static string Key(Ff7BattlePrimaryDraw draw) => draw switch
        {
            Ff7BattlePrimarySuperNovaIntroDraw intro => intro.Part == Ff7BattleSuperNovaIntroPart.Nebula ? $"Nebula {intro.Variant}" : intro.Part.ToString(),
            Ff7BattlePrimarySuperNovaPlanetDraw planet => $"Planet {planet.Resource} {planet.Ranking is not null}",
            Ff7BattlePrimarySuperNovaSunDraw sun => $"Sun {sun.Resource} {sun.Translucent}",
            Ff7BattlePrimarySuperNovaEarthDraw earth => $"Earth {earth.Resource} {earth.Translucent}",
            Ff7BattlePrimarySuperNovaBurstDraw burst => $"Burst {burst.Resource}",
            Ff7BattlePrimaryGeyserFlashDraw => "Light",
            _ => throw new InvalidDataException($"Unexpected Super Nova packet {draw.GetType().Name}.")
        };
    }
}
