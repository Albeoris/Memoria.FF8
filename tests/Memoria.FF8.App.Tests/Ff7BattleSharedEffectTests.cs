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
    public void EffectDescriptorsSetBlendAndAlphaOnEveryDraw()
    {
        Ff7ModelMaterialState material = new();
        (int Mode, TriangleBlend Blend, byte Alpha)[] cases = [(1, TriangleBlend.AlphaAdd, 128), (3, TriangleBlend.AlphaAdd, 64), (4, TriangleBlend.Replace, 255), (0, TriangleBlend.Alpha, 128), (1, TriangleBlend.AlphaAdd, 128)];
        foreach (var descriptor in cases)
        {
            Assert.Equal(descriptor.Alpha, material.ApplyEffectBlend(descriptor.Mode));
            Assert.Equal(descriptor.Blend, material.Blend);
            Assert.Equal(descriptor.Mode, material.BlendMode);
        }
    }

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
        Ff7BattleRenderer renderer = new(archive, formation.LocationId, magic, Ff7BattleCureResources.Load(installation), effectInstallation: installation);
        SceneCameraPlacement camera = new(new(150, -1100, -6500), new(0, -620, 0));
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 target = new(0, -450, 0);
        Ff7BattlePrimaryContext context = new((_, _, _) => target, _ => default, _ => 350, random.NextCrt, _ => 4, (actor, _) => actor == 0 ? new(-1000, -500, 300) : target, (_, _) => 0)
        {
            TargetMaskCenter = _ => default,
            BaseCollisionRadius = _ => 350,
            ActorScale = _ => 4096,
            ShadowScale = _ => (4096, 4096),
            ActorRoot = _ => Vector3.Zero,
            CurrentCamera = () => camera,
            ScriptCamera = () => camera
        };
        renderer.Render(gpu, 320, 240, new(camera, []));
        var baseline = GpuTestDevice.Read(gpu.Target);
        List<string> missingLayers = [];
        Verify(Ff7BattlePrimaryEffects.ScheduleWind(new(), 0x10, false), "Bird Wing cloud", draw => draw is Ff7BattlePrimaryWindCloudDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleWind(new(), 0x10, false), "Bird Wing spiral", draw => draw is Ff7BattlePrimaryWindSpiralDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleWind(new(), 0x10, true), "Great Gale", draw => draw is Ff7BattlePrimaryWindCloudDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleQuake(new(), 0x10), "Quake", draw => draw is Ff7BattlePrimaryQuakeDraw, new(new(150, -2900, -1800), new(0, 0, 0)));
        Verify(Ff7BattlePrimaryEffects.ScheduleNeedles(new(), 0, 0x10), "Needles flight", draw => draw is Ff7BattlePrimaryNeedlesMeshDraw { Model: 0 });
        Verify(Ff7BattlePrimaryEffects.ScheduleNeedles(new(), 0, 0x10), "Needles fade", draw => draw is Ff7BattlePrimaryNeedlesMeshDraw { Model: 1 });
        Verify(Ff7BattlePrimaryEffects.ScheduleNeedles(new(), 0, 0x10), "Needles spark", draw => draw is Ff7BattlePrimaryNeedlesSparkDraw);
        PcTexture mpOrb = Ff7BattleEffectModel.Read(magic, "ff7/data/battle/special/kyuu2", "kyuu.rsd").Textures.Single();
        bool transparentOrb = mpOrb.BytesPerPixel == 1 && !mpOrb.Pixels.Span.ContainsAnyExcept((byte)0) && new[] { 0, 3, 6, 9, 12 }.All(palette => mpOrb.Palettes[palette][0] == 0 && mpOrb.GetExternalImage(palette) is null);
        foreach (Ff7BattlePrimaryFamily drain in new[] { Ff7BattlePrimaryFamily.HpDrain, Ff7BattlePrimaryFamily.MpDrain })
        {
            foreach (Ff7BattleDrainLayer layer in Enum.GetValues<Ff7BattleDrainLayer>())
            {
                bool transparent = drain == Ff7BattlePrimaryFamily.MpDrain && layer == Ff7BattleDrainLayer.Model && transparentOrb;
                Verify(Ff7BattlePrimaryEffects.ScheduleDrain(new(), 0, 0x10, drain), $"{drain} {layer}", draw => draw is Ff7BattlePrimaryDrainDraw packet && packet.Layer == layer, transparent: transparent);
            }
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleWhiteWind(new(), 0, 0x10, _ => target), "White Wind", draw => draw is Ff7BattlePrimaryRecoveryDraw { Family: Ff7BattlePrimaryFamily.WhiteWind });
        foreach (Ff7BattleDeathForcePart part in Enum.GetValues<Ff7BattleDeathForcePart>())
        {
            Verify(Ff7BattlePrimaryEffects.ScheduleDeathForce(new(), 0x10), $"Death Force {part}", draw => draw is Ff7BattlePrimaryDeathForceDraw packet && packet.Part == part);
        }
        foreach (Ff7BattleDemiLayer layer in Enum.GetValues<Ff7BattleDemiLayer>())
        {
            Verify(Ff7BattlePrimaryEffects.ScheduleDemi(new(), 0, 0x10), $"Demi {layer}", draw => draw is Ff7BattlePrimaryDemiDraw packet && packet.Layer == layer);
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleReviveMagic(new(), 0, 0x10, false), "Life model", draw => draw is Ff7BattlePrimaryReviveModelDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleReviveMagic(new(), 0, 0x10, false), "Life sprite", draw => draw is Ff7BattlePrimaryReviveParticleDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleReviveMagic(new(), 4, 7, true), "Heartless Angel", draw => draw is Ff7BattlePrimaryReviveParticleDraw);
        VerifyReviveFade();
        Verify(Ff7BattlePrimaryEffects.ScheduleTranquilizer(new(), 0x10), "Tranquilizer", draw => draw is Ff7BattlePrimaryTranquilizerDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleCure(new(), 0x10, Ff7BattleCureKind.Howling), "Howling", draw => draw is Ff7BattlePrimaryCureDraw);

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

        foreach (Ff7BattlePrimaryFamily family in new[] { Ff7BattlePrimaryFamily.Esuna, Ff7BattlePrimaryFamily.Resist, Ff7BattlePrimaryFamily.Remedy })
        {
            Verify(Ff7BattlePrimaryEffects.ScheduleRecoveryMagic(new(), 0x10, family), family.ToString(), draw => draw is Ff7BattlePrimaryRecoveryDraw);
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x10, Ff7BattlePrimaryFamily.DeBarrier), "DeBarrier light", draw => draw is Ff7BattlePrimaryDispelDraw { Part: Ff7BattleDispelPart.BarrierLight });
        Verify(Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x10, Ff7BattlePrimaryFamily.DeSpell), "DeSpell light", draw => draw is Ff7BattlePrimaryDispelDraw { Part: Ff7BattleDispelPart.CrystalLight });
        Verify(Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x10, Ff7BattlePrimaryFamily.DeSpell), "DeSpell satellite", draw => draw is Ff7BattlePrimaryDispelDraw { Part: Ff7BattleDispelPart.Satellite });
        Verify(Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x10, Ff7BattlePrimaryFamily.DeSpell), "DeSpell flash", draw => draw is Ff7BattlePrimaryDispelDraw { Part: Ff7BattleDispelPart.Flash });
        Verify(Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x10, Ff7BattlePrimaryFamily.DeBarrier), "DeBarrier", draw => draw is Ff7BattlePrimaryDispelDraw { Part: Ff7BattleDispelPart.BarrierShards });
        Verify(Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x10, Ff7BattlePrimaryFamily.DeSpell), "DeSpell crystal", draw => draw is Ff7BattlePrimaryDispelDraw { Part: Ff7BattleDispelPart.Crystal });
        Verify(Ff7BattlePrimaryEffects.ScheduleDispel(new(), 0x10, Ff7BattlePrimaryFamily.DeSpell), "DeSpell shards", draw => draw is Ff7BattlePrimaryDispelDraw { Part: Ff7BattleDispelPart.CrystalShards });
        Verify(Ff7BattlePrimaryEffects.ScheduleSleepel(new(), 0x10), "Sleepel mesh", draw => draw is Ff7BattlePrimaryStatusMeshDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleSleepel(new(), 0x10), "Sleepel particles", draw => draw is Ff7BattlePrimarySleepelParticleDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleSilence(new(), 0x10), "Silence", draw => draw is Ff7BattlePrimaryStatusMeshDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleBerserk(new(), 0x10), "Berserk mesh", draw => draw is Ff7BattlePrimaryStatusMeshDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleBerserk(new(), 0x10), "Berserk sprites", draw => draw is Ff7BattlePrimaryBerserkSpriteDraw);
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

        Assert.Empty(missingLayers);

        void VerifyReviveFade()
        {
            Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleReviveMagic(new(), 0, 0x10, false);
            for (int tick = 0; tick <= 33; tick++)
            {
                primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            }
            Assert.IsType<Ff7BattleReviveFade>(Assert.Single(primary.SecondaryCallbacks));
            Ff7BattleSecondaryState secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(new(), primary.SecondaryCallbacks);
            for (int age = 0; age <= 15; age++)
            {
                secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => target, _ => default, random.NextCrt);
                renderer.Render(gpu, 320, 240, new(camera, []) { SecondaryEffects = secondary });
                if (age == 0)
                {
                    Assert.False(baseline.SequenceEqual(GpuTestDevice.Read(gpu.Target)));
                }
            }
            Assert.True(secondary.IsIdle);
            Assert.Empty(secondary.ReviveModels);
            Assert.True(baseline.SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        }

        void Verify(Ff7BattlePrimaryState state, string layer, Func<Ff7BattlePrimaryDraw, bool> matches, SceneCameraPlacement? viewpoint = null, bool transparent = false)
        {
            SceneCameraPlacement eye = viewpoint ?? camera;
            var background = baseline;
            if (viewpoint is not null)
            {
                renderer.Render(gpu, 320, 240, new(eye, []));
                background = GpuTestDevice.Read(gpu.Target);
            }
            bool observed = false;
            for (int tick = 0; tick < 160 && state.HasCallbacks; tick++)
            {
                state = Ff7BattlePrimaryEffects.Advance(state, context);
                if (observed && !transparent || !state.Draws.Any(matches))
                {
                    continue;
                }
                Ff7BattlePrimaryState isolated = new() { Draws = state.Draws.Where(matches).ToArray() };
                renderer.Render(gpu, 320, 240, new(eye, []) { PrimaryEffects = isolated });
                int changed = background.Zip(GpuTestDevice.Read(gpu.Target)).Count(pair => pair.First.PackedValue != pair.Second.PackedValue);
                if (transparent)
                {
                    Assert.Equal(0, changed);
                }
                observed = transparent || changed > 8;
            }
            if (!observed)
            {
                missingLayers.Add(layer);
            }
            Assert.False(state.HasCallbacks);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Assert.Empty(state.Draws);
            renderer.Render(gpu, 320, 240, new(eye, []) { PrimaryEffects = state });
            Assert.True(background.SequenceEqual(GpuTestDevice.Read(gpu.Target)), $"{layer} left pixels after callback retirement.");
        }
    }
}
