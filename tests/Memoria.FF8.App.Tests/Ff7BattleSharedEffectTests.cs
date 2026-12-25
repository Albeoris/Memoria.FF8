using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleSharedEffectTests
{
    [Fact]
    public void OriginalSharedEffectsDrawAndReleaseEveryLayer()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(311)!;
        Ff7BattleRenderer renderer = new(archive, formation.LocationId, magic, Ff7BattleCureResources.Load(installation));
        renderer.SetTimeMagicResources(() => Ff7PcExecutableData.LoadBattleTimeMagic(installation));
        SceneCameraPlacement camera = new(new(150, -1100, -6500), new(0, -620, 0));
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 target = new(0, -450, 0);
        Ff7BattlePrimaryContext context = new((_, _, _) => target, _ => default, _ => 350, random.NextCrt, _ => 4, (actor, _) => actor == 0 ? new(-1000, -500, 300) : target, (_, _) => 0)
        {
            TargetMaskCenter = _ => default,
            BaseCollisionRadius = _ => 350,
            ActorScale = _ => 4096,
            CurrentCamera = () => camera,
            ScriptCamera = () => camera
        };
        renderer.Render(gpu, 320, 240, new(camera, []));
        var baseline = GpuTestDevice.Read(gpu.Target);

        Verify(Ff7BattlePrimaryEffects.ScheduleBigGuard(new(), 0x10), "Big Guard spark", draw => draw is Ff7BattlePrimaryBigGuardSparkDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleBigGuard(new(), 0x10), "Big Guard light", draw => draw is Ff7BattlePrimaryBigGuardMeshDraw { Shield: false, Scale: > 0 });
        Verify(Ff7BattlePrimaryEffects.ScheduleBigGuard(new(), 0x10), "Big Guard shield", draw => draw is Ff7BattlePrimaryBigGuardMeshDraw { Shield: true, Scale: > 0 });
        Verify(Ff7BattlePrimaryEffects.ScheduleFlameThrower(new(), 0, 0x10), "Flame Thrower", draw => draw is Ff7BattlePrimaryFlameThrowerDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleBadBreath(new(), 0x10), "Bad Breath", draw => draw is Ff7BattlePrimaryBadBreathDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleAqualung(new(), 0x10), "Aqualung", draw => draw is Ff7BattlePrimaryAqualungDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleTransformation(new(), 0x10, Ff7BattlePrimaryFamily.Toad), "Toad", draw => draw is Ff7BattlePrimaryTransformationDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleTransformation(new(), 0x10, Ff7BattlePrimaryFamily.Mini), "Mini", draw => draw is Ff7BattlePrimaryTransformationDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleCure(new(), 0x10, Ff7BattleCureKind.Regen), "Regen", draw => draw is Ff7BattlePrimaryCureDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleFire2(new(), 0x10), "Fire2", draw => draw is Ff7BattlePrimaryElementalMeshDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleIce2(new(), 0x10), "Ice2", draw => draw is Ff7BattlePrimaryElementalMeshDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleBolt2(new(), 0x10), "Bolt2 shockwave", draw => draw is Ff7BattlePrimaryElementalMeshDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleBolt2(new(), 0x10), "Bolt2 spark", draw => draw is Ff7BattlePrimaryBolt2SpriteDraw);
        foreach (Ff7BattlePrimaryFamily family in new[] { Ff7BattlePrimaryFamily.Barrier, Ff7BattlePrimaryFamily.MBarrier, Ff7BattlePrimaryFamily.Reflect, Ff7BattlePrimaryFamily.Wall })
        {
            Verify(Ff7BattlePrimaryEffects.ScheduleProtection(new(), 0x10, family), family.ToString(), draw => draw is Ff7BattlePrimaryProtectionDraw);
        }

        foreach (Ff7BattleTimeMagicModel model in Enum.GetValues<Ff7BattleTimeMagicModel>())
        {
            Ff7BattlePrimaryState time = model switch
            {
                Ff7BattleTimeMagicModel.HasteClock or Ff7BattleTimeMagicModel.HasteHand => Ff7BattlePrimaryEffects.ScheduleHaste(new(), 0x10),
                Ff7BattleTimeMagicModel.SlowClock or Ff7BattleTimeMagicModel.SlowHand => Ff7BattlePrimaryEffects.ScheduleSlow(new(), 0x10, default, camera),
                _ => Ff7BattlePrimaryEffects.ScheduleStop(new(), 0x10)
            };
            Verify(time, model.ToString(), draw => draw is Ff7BattlePrimaryTimeMagicDraw clock && clock.Model == model);
        }

        void Verify(Ff7BattlePrimaryState state, string layer, Func<Ff7BattlePrimaryDraw, bool> matches)
        {
            bool visible = false;
            for (int tick = 0; tick < 160 && state.HasCallbacks; tick++)
            {
                state = Ff7BattlePrimaryEffects.Advance(state, context);
                if (visible || !state.Draws.Any(matches))
                {
                    continue;
                }
                Ff7BattlePrimaryState isolated = new() { Draws = state.Draws.Where(matches).ToArray() };
                renderer.Render(gpu, 320, 240, new(camera, []) { PrimaryEffects = isolated });
                visible = baseline.Zip(GpuTestDevice.Read(gpu.Target)).Count(pair => pair.First.PackedValue != pair.Second.PackedValue) > 8;
            }
            Assert.True(visible, $"No visible {layer} packets.");
            Assert.False(state.HasCallbacks);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Assert.Empty(state.Draws);
            renderer.Render(gpu, 320, 240, new(camera, []) { PrimaryEffects = state });
            Assert.True(baseline.SequenceEqual(GpuTestDevice.Read(gpu.Target)), $"{layer} left pixels after callback retirement.");
        }
    }
}
