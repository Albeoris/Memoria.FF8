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
        Ff7BattleRenderer renderer = new(archive, formation.LocationId, magic, Ff7BattleCureResources.Load(installation), grenadeTexture: Ff7BattleGrenadeResources.Load(installation), shadow: Ff7BattleShadowResources.Load(installation, formation.LocationId), effectInstallation: installation);
        SceneCameraPlacement camera = new(new(150, -1100, -6500), new(0, -620, 0));
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattleRngState seed = random.Capture();
        Ff7BattleQuakeEmissionTables emissions = Ff7PcExecutableData.LoadBattleQuakeEmissions(installation);
        Ff7BattleIce3Tables ice = Ff7PcExecutableData.LoadBattleIce3Tables(installation);
        Ff7BattleBetaField betaField = Ff7PcExecutableData.LoadBattleBeta(installation);
        Ff7BattleShadowFlareTables shadowFlare = Ff7PcExecutableData.LoadBattleShadowFlareTables(installation);
        Vector3 target = new(0, -450, 0);
        Ff7BattlePrimaryContext context = new((_, _, _) => target, _ => default, _ => 350, random.NextCrt, _ => 4, (actor, _) => actor == 0 ? new(-1000, -500, 300) : target, (_, _) => 0, ActorModel: _ => new())
        {
            ModelMask = 0x11,
            QuakeEmissionTables = () => emissions,
            Ice3Tables = () => ice,
            BetaField = () => betaField,
            ShadowFlareTables = () => shadowFlare,
            TargetMaskCenter = _ => default,
            BaseCollisionRadius = _ => 350,
            ActorScale = _ => 4096,
            ShadowScale = _ => (4096, 4096),
            ActorRoot = _ => Vector3.Zero,
            CurrentCamera = () => camera,
            PointPan = point => Ff7NativeBattleSound.ProjectPointPan(camera, point),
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
        Verify(Ff7BattlePrimaryEffects.ScheduleConfusion(new(), 0, 0x10), "Confu actor", draw => draw is Ff7BattlePrimaryConfusionDraw { Basis: null });
        Verify(Ff7BattlePrimaryEffects.ScheduleConfusion(new(), 0, 0x10), "Confu spiral", draw => draw is Ff7BattlePrimaryConfusionDraw { Basis: not null });
        Verify(Ff7BattlePrimaryEffects.ScheduleLife2(new(), 0, 0x10, false), "Life2 mesh", draw => draw is Ff7BattlePrimaryLife2MeshDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleLife2(new(), 0, 0x10, false), "Life2 sparks", draw => draw is Ff7BattlePrimaryLife2SparkDraw);
        Verify(Ff7BattlePrimaryEffects.ScheduleLife2(new(), 0, 0x10, true), "Angel Whisper", draw => draw is Ff7BattlePrimaryReviveModelDraw);
        SceneCameraPlacement overhead = new(new(150, -2900, -1800), new(0, 0, 0));
        SceneFormation groundFormation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        Ff7BattleRenderer groundRenderer = new(archive, groundFormation.LocationId, magic, Ff7BattleCureResources.Load(installation), grenadeTexture: Ff7BattleGrenadeResources.Load(installation), shadow: Ff7BattleShadowResources.Load(installation, groundFormation.LocationId), effectInstallation: installation);
        foreach (ushort mask in new ushort[] { 0x10, 0x30 })
        {
            foreach (Ff7BattleQuakeLayer layer in Enum.GetValues<Ff7BattleQuakeLayer>())
            {
                bool multiple = mask == 0x30;
                if (layer != Ff7BattleQuakeLayer.Smoke && (multiple || layer is Ff7BattleQuakeLayer.Light or Ff7BattleQuakeLayer.Ground))
                {
                    Verify(Ff7BattlePrimaryEffects.ScheduleQuake2(new(), mask), $"Quake2 {layer} {mask:X}", draw => draw is Ff7BattlePrimaryQuakeLayerDraw packet && packet.Layer == layer, overhead, arena: groundRenderer);
                }
                if (multiple || layer is not (Ff7BattleQuakeLayer.Smoke or Ff7BattleQuakeLayer.Flash))
                {
                    Verify(Ff7BattlePrimaryEffects.ScheduleQuake3(new(), mask), $"Quake3 {layer} {mask:X}", draw => draw is Ff7BattlePrimaryQuakeLayerDraw packet && packet.Layer == layer, overhead);
                }
            }
        }
        for (byte variety = 0; variety < 8; variety++)
        {
            Verify(Ff7BattlePrimaryEffects.ScheduleGreens(new(), 0, 0x10, variety), $"Greens {variety} flight", draw => draw is Ff7BattlePrimaryGreensDraw { Translucent: false });
            Verify(Ff7BattlePrimaryEffects.ScheduleGreens(new(), 0, 0x10, variety), $"Greens {variety} landing", draw => draw is Ff7BattlePrimaryGreensDraw { Translucent: true }, overhead);
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleEchoScreen(new(), 0x10), "Echo Screen", draw => draw is Ff7BattlePrimaryItemMistDraw { Anchor: not null });
        Verify(Ff7BattlePrimaryEffects.ScheduleSmokeBomb(new()), "Smoke Bomb", draw => draw is Ff7BattlePrimaryItemMistDraw { Anchor: null });
        Verify(Ff7BattlePrimaryEffects.ScheduleDeathMagic(new(), 0, 0x10, 0x10), "Death actor", draw => draw is Ff7BattlePrimaryDeathMagicDraw { Brightness: 0 });
        Verify(Ff7BattlePrimaryEffects.ScheduleDeathMagic(new(), 0, 0x10, 0x10), "Death smoke", draw => draw is Ff7BattlePrimaryDeathMagicDraw { Brightness: > 0 });
        foreach (bool area in new[] { false, true })
        {
            ushort mask = area ? (ushort)0x30 : (ushort)0x10;
            Ff7BattlePrimaryState bolt = Ff7BattlePrimaryEffects.ScheduleBolt3(new(), mask, area, context.TargetMaskCenter);
            foreach (int resource in area ? new[] { 1, 2, 6 } : new[] { 1, 2, 4, 5 })
            {
                Verify(bolt, $"Bolt3 mesh {resource} {mask:X}", draw => draw is Ff7BattlePrimaryBolt3MeshDraw packet && packet.Resource == resource);
            }
            foreach (int resource in area ? new[] { 0, 3, 4, 5 } : new[] { 0, 3 })
            {
                Verify(bolt, $"Bolt3 sprite {resource} {mask:X}", draw => draw is Ff7BattlePrimaryBolt3SpriteDraw packet && packet.Resource == resource);
            }
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleDeathSentence(new(), 0x10, false), "Death Sentence", draw => draw is Ff7BattlePrimaryDeathSentenceDraw { PointerSlot: -1 });
        Verify(Ff7BattlePrimaryEffects.ScheduleDeathSentence(new(), 0x10, true, 0x11), "Roulette", draw => draw is Ff7BattlePrimaryDeathSentenceDraw { PointerSlot: >= 0 });
        foreach (Ff7BattlePrimaryFamily family in new[] { Ff7BattlePrimaryFamily.Bio, Ff7BattlePrimaryFamily.Bio2, Ff7BattlePrimaryFamily.Bio3, Ff7BattlePrimaryFamily.Bio3Area })
        {
            Ff7BattlePrimaryState bio = Ff7BattlePrimaryEffects.ScheduleBio(new(), 0x10, family, context.TargetMaskCenter);
            Verify(bio, $"{family} vapor", draw => draw is Ff7BattlePrimaryBioSpriteDraw { Bubble: false });
            if (family != Ff7BattlePrimaryFamily.Bio3)
            {
                Verify(bio, $"{family} bubbles", draw => draw is Ff7BattlePrimaryBioSpriteDraw { Bubble: true });
            }
            if (family is Ff7BattlePrimaryFamily.Bio2 or Ff7BattlePrimaryFamily.Bio3)
            {
                for (int index = 0; index < 4; index++)
                {
                    Verify(bio, $"{family} mesh {index}", draw => draw is Ff7BattlePrimaryBioGridDraw grid && grid.Index == index);
                }
            }
            if (family is Ff7BattlePrimaryFamily.Bio3 or Ff7BattlePrimaryFamily.Bio3Area)
            {
                Verify(bio, $"{family} model", draw => draw is Ff7BattlePrimaryBioModelDraw);
            }
        }
        foreach (Ff7BattleBreakLayer layer in Enum.GetValues<Ff7BattleBreakLayer>())
        {
            Verify(Ff7BattlePrimaryEffects.ScheduleBreak(new(), 0x10), $"Break {layer}", draw => draw is Ff7BattlePrimaryBreakDraw packet && packet.Layer == layer, overhead);
        }
        foreach (bool area in new[] { false, true })
        {
            ushort mask = area ? (ushort)0x30 : (ushort)0x10;
            Ff7BattlePrimaryState fire = Ff7BattlePrimaryEffects.ScheduleFire3(new(), mask, area);
            foreach (int resource in area ? new[] { 0, 3 } : new[] { 2, 3 })
            {
                Verify(fire, $"Fire3 mesh {resource} {mask:X}", draw => draw is Ff7BattlePrimaryFire3MeshDraw packet && packet.Resource == resource);
            }
            Verify(fire, $"Fire3 light {mask:X}", draw => draw is Ff7BattlePrimaryFire3LightDraw { Particle: false });
            Verify(fire, $"Fire3 particles {mask:X}", draw => draw is Ff7BattlePrimaryFire3LightDraw { Particle: true });
        }
        foreach (Ff7ChocobucklePart part in Enum.GetValues<Ff7ChocobucklePart>())
        {
            Verify(Ff7BattlePrimaryEffects.ScheduleChocobuckle(new(), 0, 0x10), $"Chocobuckle {part}", draw => draw is Ff7BattlePrimaryChocobuckleDraw packet && packet.Kind == part);
        }
        Ff7BattlePrimaryState level5 = Ff7BattlePrimaryEffects.ScheduleLevel5Death(new(), 0x10);
        Verify(level5, "L5 Death model", draw => draw is Ff7BattlePrimaryLevel5DeathDraw { Model: true });
        Verify(level5, "L5 Death sprite", draw => draw is Ff7BattlePrimaryLevel5DeathDraw { Model: false });
        SceneCameraPlacement close = new(new(150, -1100, -3500), new(0, -620, 0));
        foreach (bool third in new[] { false, true })
        {
            Ff7BattlePrimaryState gravity = Ff7BattlePrimaryEffects.ScheduleGreaterDemi(new(), 0, 0x10, third);
            foreach (Ff7BattleGravityLayer layer in Enum.GetValues<Ff7BattleGravityLayer>())
            {
                if (layer != Ff7BattleGravityLayer.Charge && (third || layer != Ff7BattleGravityLayer.Streak))
                {
                    Verify(gravity, $"Demi{(third ? 3 : 2)} {layer}", draw => draw is Ff7BattlePrimaryGravityDraw packet && packet.Layer == layer, close, finalFade: third ? new(255, 255, 255, 1024) : null);
                }
            }
        }
        foreach (ushort mask in new ushort[] { 0x10, 0x30 })
        {
            Ff7BattlePrimaryState ice3 = Ff7BattlePrimaryEffects.ScheduleIce3(new(), mask);
            Verify(ice3, $"Ice3 model {mask:X}", draw => draw is Ff7BattlePrimaryIce3ModelDraw);
            Verify(ice3, $"Ice3 shards {mask:X}", draw => draw is Ff7BattlePrimaryIce3ShardsDraw);
            if (mask == 0x30)
            {
                Verify(ice3, $"Ice3 cloud {mask:X}", draw => draw is Ff7BattlePrimaryIce3CloudDraw);
            }
        }
        Ff7BattlePrimaryState hammer = Ff7BattlePrimaryEffects.ScheduleMagicHammer(new(), 0x10);
        Verify(hammer, "Magic Hammer model", draw => draw is Ff7BattlePrimaryMagicHammerDraw { Basis: not null });
        Verify(hammer, "Magic Hammer sparks", draw => draw is Ff7BattlePrimaryMagicHammerDraw { Basis: null });
        Verify(Ff7BattlePrimaryEffects.ScheduleBarrage(new(), 0x10, shrapnel: true), "Shrapnel", draw => draw is Ff7BattlePrimaryWindCloudDraw { Shrapnel: true });
        Ff7BattlePrimaryState barrage = Ff7BattlePrimaryEffects.ScheduleBarrage(new(), 0x10, shrapnel: false);
        Verify(barrage, "Right arm smoke", draw => draw is Ff7BattlePrimaryBarrageDraw { Smoke: true });
        Verify(barrage, "Right arm blast", draw => draw is Ff7BattlePrimaryBarrageDraw { Smoke: false });
        Ff7BattlePrimaryState areaGravity = Ff7BattlePrimaryEffects.ScheduleAreaDemi(new(), 0x30, _ => default);
        foreach (Ff7BattleAreaDemiLayer layer in Enum.GetValues<Ff7BattleAreaDemiLayer>())
        {
            Verify(areaGravity, $"Area Demi3 {layer}", draw => draw is Ff7BattlePrimaryAreaDemiDraw packet && packet.Layer == layer, close);
        }
        Ff7BattlePrimaryState song = Ff7BattlePrimaryEffects.ScheduleFrogSong(new(), 0x10);
        Verify(song, "Frog Song notes", draw => draw is Ff7BattlePrimaryFrogSongDraw { Note: true });
        Verify(song, "Frog Song frogs", draw => draw is Ff7BattlePrimaryFrogSongDraw { Note: false });
        Ff7BattlePrimaryState areaIce = Ff7BattlePrimaryEffects.ScheduleAreaIce3(new(), 0x30);
        Verify(areaIce, "Area Ice3 spires", draw => draw is Ff7BattlePrimaryIce3ModelDraw { Resource: 6 });
        Verify(areaIce, "Area Ice3 ring", draw => draw is Ff7BattlePrimaryIce3ModelDraw { Resource: 7 });
        Verify(areaIce, "Area Ice3 lens", draw => draw is Ff7BattlePrimaryIce3LensDraw);
        Verify(areaIce, "Area Ice3 smoke", draw => draw is Ff7BattlePrimaryIce3SmokeDraw);
        foreach (bool ground in new[] { false, true })
        {
            foreach (bool broken in new[] { false, true })
            {
                Verify(areaIce, $"Area Ice3 ground {ground}, broken {broken}", draw => draw is Ff7BattlePrimaryIce3BurstDraw burst && burst.Ground == ground && (burst.FractureAge >= 0) == broken, new(new(150, -3500, -6500), new(0, -500, 0)));
            }
        }
        Ff7BattlePrimaryState shield = Ff7BattlePrimaryEffects.ScheduleShield(new(), 0x10);
        foreach (Ff7BattleShieldPart part in new[] { Ff7BattleShieldPart.Fragments, Ff7BattleShieldPart.Shell, Ff7BattleShieldPart.Spin })
        {
            Verify(shield, $"Shield {part}", draw => draw is Ff7BattlePrimaryShieldDraw packet && packet.Part == part);
        }
        Ff7BattlePrimaryState mine = Ff7BattlePrimaryEffects.ScheduleBigBomber(new(), 0, 0x10, mine: true);
        for (int resource = 0; resource < 8; resource++)
        {
            int index = resource;
            Verify(mine, $"S-mine {index}", draw => draw switch
            {
                Ff7BattlePrimaryBigBomberMeshDraw mesh => mesh.Mine && mesh.Model == index,
                Ff7BattlePrimaryBigBomberSpriteDraw sprite => sprite.Mine && sprite.Sprite == index,
                _ => false
            }, new(new(150, -2600, -3500), new(0, -300, 0)));
        }
        Ff7BattlePrimaryState level4 = Ff7BattlePrimaryEffects.ScheduleLevel4Suicide(new(), 0, 0x10);
        foreach (Ff7BattleLevel4SuicideLayer layer in Enum.GetValues<Ff7BattleLevel4SuicideLayer>())
        {
            Verify(level4, $"L4 Suicide {layer}", draw => draw is Ff7BattlePrimaryLevel4SuicideDraw packet && packet.Layer == layer, close);
        }
        Ff7BattlePrimaryState freeze = Ff7BattlePrimaryEffects.ScheduleFreeze(new(), 0x10);
        for (int resource = 0; resource <= 8; resource++)
        {
            int index = resource;
            Verify(freeze, $"Freeze {index}", draw => draw switch
            {
                Ff7BattlePrimaryFreezeMeshDraw mesh => mesh.Resource == index,
                Ff7BattlePrimaryFreezeSpriteDraw sprite => sprite.Resource == index,
                _ => false
            });
        }
        Ff7BattlePrimaryState flare = Ff7BattlePrimaryEffects.ScheduleFlare(new(), 0x10);
        foreach (Ff7BattleFlarePart part in Enum.GetValues<Ff7BattleFlarePart>())
        {
            Verify(flare, $"Flare {part}", draw => draw is Ff7BattlePrimaryFlareDraw packet && packet.Part == part);
        }
        Ff7BattlePrimaryState fullCure = Ff7BattlePrimaryEffects.ScheduleFullCure(new(), 0x10);
        Verify(fullCure, "Full Cure ring", draw => draw is Ff7BattlePrimaryFullCureModelDraw { Ring: true }, new(new(150, -2900, -1800), default), arena: groundRenderer);
        Verify(fullCure, "Full Cure column", draw => draw is Ff7BattlePrimaryFullCureModelDraw { Ring: false });
        Verify(fullCure, "Full Cure particles", draw => draw is Ff7BattlePrimaryFullCureLightDraw);
        Ff7BattlePrimaryState ultima = Ff7BattlePrimaryEffects.ScheduleUltima(new(), 0x30);
        foreach (Ff7BattleUltimaPart part in Enum.GetValues<Ff7BattleUltimaPart>())
        {
            Verify(ultima, $"Ultima {part}", draw => draw is Ff7BattlePrimaryUltimaDraw packet && packet.Part == part);
        }
        Ff7BattlePrimaryState remove = Ff7BattlePrimaryEffects.ScheduleRemove(new(), 0x10, 0x10, default);
        foreach (Ff7BattleRemoveLayer layer in Enum.GetValues<Ff7BattleRemoveLayer>())
        {
            Verify(remove, $"Remove {layer}", draw => draw is Ff7BattlePrimaryRemoveDraw packet && packet.Layer == layer, new(new(150, -3000, -4500), new(0, -400, 0)));
        }
        foreach (bool multiple in new[] { false, true })
        {
            Ff7BattlePrimaryState meteor = multiple
                ? Ff7BattlePrimaryEffects.ScheduleComet2(new(), 0, default, [4, 4, 4, 4])
                : Ff7BattlePrimaryEffects.ScheduleComet(new(), 0, 0x10);
            SceneCameraPlacement sky = new(new(150, -4000, -8000), new(0, -2000, 0));
            for (int model = 0; model < 8; model++)
            {
                int resource = model;
                Verify(meteor, $"Comet mesh {resource} multiple {multiple}", draw => draw is Ff7BattlePrimaryCometMeshDraw mesh && mesh.Resource == resource, resource < 4 ? sky : new(new(150, -2200, -3600), new(0, -500, 0)));
            }
            Verify(meteor, $"Comet sparks multiple {multiple}", draw => draw is Ff7BattlePrimaryCometSparkDraw, sky);
            Verify(meteor, $"Comet explosion multiple {multiple}", draw => draw is Ff7BattlePrimaryCometExplosionDraw, sky);
        }
        Ff7BattlePrimaryState tornado = Ff7BattlePrimaryEffects.ScheduleTornado(new(), 0x10);
        foreach (Ff7BattleTornadoPart part in Enum.GetValues<Ff7BattleTornadoPart>())
        {
            Verify(tornado, $"Tornado {part}", draw => draw is Ff7BattlePrimaryTornadoDraw packet && packet.Part == part, new(new(150, -3600, -8500), new(0, -2400, 0)), finalFade: new(0, 0, 0, 1024));
        }
        Ff7BattlePrimaryState napalm = Ff7BattlePrimaryEffects.ScheduleNapalm(new(), 0, 0x10);
        foreach (int index in new[] { 0, 2, 3, 4, 6, 7, 8, 9, 11, 12 })
        {
            Verify(napalm, $"Napalm {index}", draw => draw switch
            {
                Ff7BattlePrimaryNapalmMeshDraw mesh => mesh.Model == index,
                Ff7BattlePrimaryNapalmSpriteDraw sprite => sprite.Resource == index,
                _ => false
            }, close);
        }
        Ff7BattlePrimaryState trine = Ff7BattlePrimaryEffects.ScheduleTrine(new(), 0x10);
        Verify(trine, "Trine outer", draw => draw is Ff7BattlePrimaryTrineDraw { Outer: true });
        Verify(trine, "Trine inner", draw => draw is Ff7BattlePrimaryTrineDraw { Outer: false });
        Ff7BattlePrimaryState dragonForce = Ff7BattlePrimaryEffects.ScheduleDragonForce(new(), 0x10);
        foreach (Ff7BattleDragonForcePart part in Enum.GetValues<Ff7BattleDragonForcePart>())
        {
            Verify(dragonForce, $"Dragon Force {part}", draw => draw is Ff7BattlePrimaryDragonForceDraw packet && packet.Part == part);
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleMagicBreath(new(), 0, 0x10), "Magic Breath", draw => draw is Ff7BattlePrimaryMagicBreathDraw);
        Ff7BattlePrimaryState shadow = Ff7BattlePrimaryEffects.ScheduleShadowFlare(new(), 0x10);
        foreach (Ff7BattleShadowFlarePart part in Enum.GetValues<Ff7BattleShadowFlarePart>())
        {
            Verify(shadow, $"Shadow Flare {part}", draw => draw is Ff7BattlePrimaryShadowFlareDraw packet && packet.Part == part);
        }
        foreach (bool laser in new[] { true, false })
        {
            Ff7BattlePrimaryState homing = Ff7BattlePrimaryEffects.ScheduleHoming(new(), 0, 0x10, laser);
            foreach (Ff7BattleHomingPart part in Enum.GetValues<Ff7BattleHomingPart>())
            {
                if (!laser || part != Ff7BattleHomingPart.Missile)
                {
                    Verify(homing, $"{(laser ? "Laser" : "Matra Magic")} {part}", draw => draw is Ff7BattlePrimaryHomingDraw packet && packet.Part == part);
                }
            }
        }
        for (int resource = 0; resource <= 20; resource++)
        {
            int layer = resource;
            Verify(Ff7BattlePrimaryEffects.ScheduleDragonFang(new(), 0x10), $"Dragon Fang resource {layer}", draw => draw switch
            {
                Ff7BattlePrimaryDragonFangMeshDraw model => model.Model == layer,
                Ff7BattlePrimaryDragonFangSpriteDraw sprite => sprite.Sprite == layer,
                _ => false
            }, new(new(150, -3600, -8500), new(0, -1300, 0)));
        }
        for (int resource = 21; resource <= 24; resource++)
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DragonFang, new(0, -450, 0), resource, resource >= 23 ? 672 : 0), $"Dragon Fang arc {resource}");
        }
        VerifySecondary(new Ff7BattleWaveSpark(new(0, -450, 0), Napalm: true), "Napalm spark");
        Ff7BattlePrimaryState questions = Ff7BattlePrimaryEffects.ScheduleQuestionMarks(new(), 0x10);
        Verify(questions, "???? model", draw => draw is Ff7BattlePrimaryQuestionMarksModelDraw);
        Verify(questions, "???? spark", draw => draw is Ff7BattlePrimaryQuestionMarksSparkDraw);
        Ff7BattlePrimaryState beta = Ff7BattlePrimaryEffects.ScheduleBeta(new(), 0x10);
        foreach (Ff7BattleBetaPart part in Enum.GetValues<Ff7BattleBetaPart>())
        {
            Verify(beta, $"Beta {part}", draw => draw is Ff7BattlePrimaryBetaDraw packet && packet.Part == part, new(new(150, -3600, -8500), new(0, -1350, 0)));
        }
        Ff7BattlePrimaryState pandora = Ff7BattlePrimaryEffects.SchedulePandora(new(), 0x10);
        for (int index = 0; index < 6; index++)
        {
            int model = index;
            Verify(pandora, $"Pandora's Box model {model}", draw => draw is Ff7BattlePrimaryPandoraModelDraw packet && packet.Model == model);
        }
        Verify(pandora, "Pandora's Box stars", draw => draw is Ff7BattlePrimaryPandoraLinesDraw);
        Verify(pandora, "Pandora's Box shatter", draw => draw is Ff7BattlePrimaryPandoraShatterDraw { Frame: > 0 });
        VerifyFireball(Ff7BattlePrimaryEffects.ScheduleFireball(new(), 0, 0x10), Ff7BattleBillboardBank.Fireball, 8);
        VerifyFireball(Ff7BattlePrimaryEffects.ScheduleFireShell(new(), 0, 0x10), Ff7BattleBillboardBank.FireShell, 9);
        VerifyFireball(Ff7BattlePrimaryEffects.ScheduleGas(new(), 0, 0x10), Ff7BattleBillboardBank.Gas, 8);
        Ff7BattlePrimaryState lightShell = Ff7BattlePrimaryEffects.ScheduleLightShell(new(), 0, 0x10);
        for (int index = 0; index <= 17; index++)
        {
            if (index != 14)
            {
                int resource = index;
                Verify(lightShell, $"Light Shell {resource}", draw => draw is Ff7BattlePrimaryLightShellDraw packet && packet.Resource == resource, resource == 12 ? new(new(0, 20, -2200), new(0, 200, 0)) : camera);
            }
        }
        Ff7BattlePrimaryState punch = Ff7BattlePrimaryEffects.ScheduleGoblinPunch(new(), 0x10);
        Verify(punch, "Goblin Punch flight", draw => draw is Ff7BattlePrimaryGoblinPunchSpriteDraw { Blast: false });
        Verify(punch, "Goblin Punch blast", draw => draw is Ff7BattlePrimaryGoblinPunchSpriteDraw { Blast: true });
        Verify(punch, "Goblin Punch lines", draw => draw is Ff7BattlePrimaryGoblinPunchLinesDraw);
        Ff7BattlePrimaryState sickle = Ff7BattlePrimaryEffects.ScheduleFlyingSickle(new(), 0, 0x10);
        Verify(sickle, "Flying Sickle launch", draw => draw is Ff7BattlePrimaryFlyingSickleSpriteDraw { Launch: true }, transparent: true);
        Verify(sickle, "Flying Sickle hit", draw => draw is Ff7BattlePrimaryFlyingSickleSpriteDraw { Launch: false });
        Verify(sickle, "Flying Sickle flight", draw => draw is Ff7BattlePrimaryFlyingSickleModelDraw);
        Ff7BattlePrimaryState stigma = Ff7BattlePrimaryEffects.ScheduleStigma(new(), 4, 1, context with { JointPoint = (_, _) => new(2000, -500, -3500) });
        foreach (Ff7BattleStigmaPart part in Enum.GetValues<Ff7BattleStigmaPart>())
        {
            if (part != Ff7BattleStigmaPart.Emitter)
            {
                SceneCameraPlacement eye = part is Ff7BattleStigmaPart.Beam or Ff7BattleStigmaPart.Rays
                    ? new(new(8000, -1000, 1000), new(0, -500, 1000))
                    : new(new(4000, -2000, 12000), new(0, -1000, -1000));
                Verify(stigma, $"Stigma {part}", draw => draw is Ff7BattlePrimaryStigmaModelDraw mesh && mesh.Part == part || draw is Ff7BattlePrimaryStigmaSpriteDraw sprite && sprite.Part == part, eye);
            }
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleSelfDestruct(new(), 0, 0x10), "Self-destruct", draw => draw is Ff7BattlePrimarySelfDestructDraw);
        Ff7BattlePrimaryState cold = Ff7BattlePrimaryEffects.ScheduleColdBreath(new(), 0, 0x10);
        foreach (int resource in new[] { 0, 1, 2, 4 })
        {
            Verify(cold, $"Cold Breath {resource}", draw => draw is Ff7BattlePrimaryColdBreathDraw packet && packet.Resource == resource);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.ColdBreath, new(0, -450, 0), 3), "Cold Breath blast");
        foreach (byte selector in new byte[] { 0x09, 0x3C, 0x7A })
        {
            Ff7BattlePrimaryState poison = Ff7BattlePrimaryEffects.SchedulePoisonBreath(new(), 0, 0x10, selector);
            for (int index = 0; index <= 2; index++)
            {
                int resource = index;
                Verify(poison, $"Poison Breath {selector:X2} sprite {index}", draw => draw is Ff7BattlePrimaryPoisonBreathDraw sprite && sprite.Sprite == resource);
            }
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleFlameThrower(new(), 0, 0x10, blue: true), "Blue Flame", draw => draw is Ff7BattlePrimaryFlameThrowerDraw { Blue: true });
        foreach (byte selector in new byte[] { 0x47, 0x61, 0x8B })
        {
            Ff7BattlePrimaryState twin = Ff7BattlePrimaryEffects.ScheduleTwinFlame(new(), 0, 0x10, selector, new(-1000, -500, 300), target);
            Verify(twin, $"Twin flame {selector:X2}", draw => draw is Ff7BattlePrimaryFlameThrowerDraw { Blue: false });
            if (selector == 0x61)
            {
                Verify(twin, "Twin blue flame", draw => draw is Ff7BattlePrimaryFlameThrowerDraw { Blue: true });
            }
        }
        Ff7BattlePrimaryState fascination = Ff7BattlePrimaryEffects.ScheduleFascination(new(), 0, 0x10);
        for (int index = 0; index <= 12; index++)
        {
            int resource = index;
            Verify(fascination, $"Fascination {resource}", draw => draw is Ff7BattlePrimaryFascinationModelDraw mesh && mesh.Model == resource || draw is Ff7BattlePrimaryFascinationSpriteDraw sprite && sprite.Sprite == resource);
        }
        Ff7BattlePrimaryState thunder = Ff7BattlePrimaryEffects.ScheduleThunder(new(), 0, 0x10);
        foreach (int resource in new[] { 0, 1, 2 })
        {
            Verify(thunder, $"Thunder model {resource}", draw => draw is Ff7BattlePrimaryThunderModelDraw mesh && mesh.Resource == resource);
        }
        foreach (int resource in new[] { 4, 12 })
        {
            Verify(thunder, $"Thunder sprite {resource}", draw => draw is Ff7BattleTailLaserSpriteDraw { Sprite.Thunder: true } sprite && sprite.Sprite.Resource == resource);
        }
        for (int resource = 5; resource <= 8; resource++)
        {
            VerifySecondary(new Ff7BattleTailLaserSecondarySprite(resource, new(0, -450, 0)) { Thunder = true }, $"Thunder blast {resource}");
        }
        VerifySecondary(new Ff7BattleTailLaserSecondarySpark(new(0, -450, 0), new(10, -5, 0), 0, 0) { Thunder = true }, "Thunder spark");
        Ff7BattlePrimaryState bigWave = Ff7BattlePrimaryEffects.ScheduleBigWave(new(), 0x10, new(0, -500, 3000), target);
        for (int index = 0; index < 4; index++)
        {
            int resource = index;
            Verify(bigWave, $"Big Wave {resource}", draw => draw is Ff7BattlePrimaryBigWaveDraw wave && wave.Resource == resource, new(new(150, -2600, -8500), new(0, -1500, 0)));
        }
        foreach (Ff7BattlePrimaryFamily family in new[] { Ff7BattlePrimaryFamily.EyeFlash, Ff7BattlePrimaryFamily.RedEyeFlash, Ff7BattlePrimaryFamily.BlueEyeFlash })
        {
            Ff7BattlePrimaryState eyeFlash = Ff7BattlePrimaryEffects.ScheduleEyeFlash(new(), 0, 0x10, family);
            foreach (Ff7BattleEyeFlashPart part in Enum.GetValues<Ff7BattleEyeFlashPart>())
            {
                Verify(eyeFlash, $"{family} {part}", draw => draw is Ff7BattlePrimaryEyeFlashDraw packet && packet.Part == part);
            }
        }
        VerifySoundWaves("Materia-jammer", false, 18);
        VerifySoundWaves("Big Sound", true, 14);
        Ff7BattlePrimaryState grandSpark = Ff7BattlePrimaryEffects.ScheduleGrandSpark(new(), 0, 0x10);
        Verify(grandSpark, "Grand Spark segment", draw => draw is Ff7BattlePrimaryGrandSparkModelDraw { Blast: false });
        Verify(grandSpark, "Grand Spark blast", draw => draw is Ff7BattlePrimaryGrandSparkModelDraw { Blast: true });
        Verify(grandSpark, "Grand Spark shard", draw => draw is Ff7BattlePrimaryGrandSparkSpriteDraw);
        Verify(grandSpark, "Grand Spark flash", draw => draw is Ff7BattlePrimaryGrandSparkFlashDraw);
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.GrandSpark, new(0, -450, 0), 2), "Grand Spark smoke");
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.GrandSpark, new(0, -450, 0), 3), "Grand Spark burst");
        Ff7BattlePrimaryState pollen = Ff7BattlePrimaryEffects.SchedulePollen(new(), 0, 0x10);
        for (int index = 0; index < 4; index++)
        {
            int resource = index;
            Verify(pollen, $"Pollen {resource}", draw => draw is Ff7BattlePrimaryPollenDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState boltBall = Ff7BattlePrimaryEffects.ScheduleBoltBall(new(), 0, 0x10);
        foreach (Ff7BattleGravityLayer layer in Enum.GetValues<Ff7BattleGravityLayer>())
        {
            if (layer != Ff7BattleGravityLayer.Streak)
            {
                Verify(boltBall, $"Bolt Ball {layer}", draw => draw is Ff7BattlePrimaryGravityDraw { BoltBall: true } packet && packet.Layer == layer, close);
            }
        }

        Ff7BattlePrimaryState sandgun = Ff7BattlePrimaryEffects.ScheduleSandgun(new(), 0, 0x10, 4);
        Verify(sandgun, "Sandgun muzzle", draw => draw is Ff7BattlePrimarySandgunDraw { Resource: 0 });
        Verify(sandgun, "Sandgun impact", draw => draw is Ff7BattlePrimarySandgunDraw { Resource: 1 });
        Verify(sandgun, "Sandgun ribbons", draw => draw is Ff7BattlePrimarySandgunDraw { Resource: 2 });


        Ff7BattlePrimaryState smokeBullet = Ff7BattlePrimaryEffects.ScheduleSmokeBullet(new(), 0, 0x10);
        Verify(smokeBullet, "Smoke Bullet cloud", draw => draw is Ff7BattlePrimarySmokeBulletCloudDraw);
        foreach (int resource in new[] { 0, 2, 3, 4, 5, 6, 7, 8 })
        {
            Verify(smokeBullet, $"Smoke Bullet sprite {resource}", draw => draw is Ff7BattlePrimarySmokeBulletSpriteDraw sprite && sprite.Resource == resource);
        }

        Ff7BattlePrimaryState ultrasound = Ff7BattlePrimaryEffects.ScheduleUltrasound(new(), 0, 0x10);
        Verify(ultrasound, "Ultrasound waves", draw => draw is Ff7BattlePrimaryUltrasoundDraw { Resource: 0 });
        Verify(ultrasound, "Ultrasound impact", draw => draw is Ff7BattlePrimaryUltrasoundDraw { Resource: 1 });

        Ff7BattlePrimaryContext beamContext = context with
        {
            JointPoint = (actor, _) => actor == 0 ? new(-500, -200, 6200) : new(500, -300, 7400),
            Hitmarks = Ff7PcExecutableData.LoadBattleHitmarks(installation, magic)
        };
        // This stream selects all four debris meshes during the seven emissions.
        Ff7BattleRngState beamSeed = seed with { CrtSeed = 4 };
        SceneCameraPlacement beamView = new(new(150, -5200, 1000), new(0, -250, 6600));
        Ff7BattlePrimaryState ultimaBeam = Ff7BattlePrimaryEffects.ScheduleUltimaBeam(new(), 0, 0x10, beamContext);
        for (int index = 0; index <= 13; index++)
        {
            int model = index;
            Verify(ultimaBeam, $"Ultima Beam model {model}", draw => draw is Ff7BattlePrimaryUltimaBeamModelDraw packet && packet.Model == model, model is 4 or 6 ? beamView : null, effectContext: beamContext, effectSeed: beamSeed);
        }
        foreach (int resource in new[] { 14, 16, 18 })
        {
            Verify(ultimaBeam, $"Ultima Beam sprite {resource}", draw => draw is Ff7BattlePrimaryUltimaBeamSpriteDraw sprite && sprite.Resource == resource, effectContext: beamContext, effectSeed: beamSeed);
        }
        Verify(ultimaBeam, "Ultima Beam flash", draw => draw is Ff7BattlePrimaryUltimaBeamFlashDraw { Blue: > 0 }, effectContext: beamContext, effectSeed: beamSeed);
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.UltimaBeam, new(0, -450, 0), 17), "Ultima Beam burst", transparent: true);

        Ff7BattlePrimaryState petrifiedFrog = Ff7BattlePrimaryEffects.SchedulePetrifiedFrog(new(), 0, 0x10);
        for (int index = 0; index < 3; index++)
        {
            int model = index;
            Verify(petrifiedFrog, $"Petrified Frog model {model}", draw => draw is Ff7BattlePrimaryPetrifiedFrogModelDraw packet && packet.Model == model);
            Verify(petrifiedFrog, $"Petrified Frog sprite {model + 3}", draw => draw is Ff7BattlePrimaryPetrifiedFrogSpriteDraw sprite && sprite.Resource == model + 3);
        }
        Ff7BattlePrimaryState sandstorm = Ff7BattlePrimaryEffects.ScheduleSandstorm(new(), 0x10, new(-1000, -500, 300), default);
        foreach (int resource in new[] { 0, 1, 3 })
        {
            Verify(sandstorm, $"Sandstorm layer {resource}", draw => draw is Ff7BattlePrimaryPollenDraw { Sandstorm: true } particle && particle.Resource == resource);
        }

        Ff7BattlePrimaryState southernCross = Ff7BattlePrimaryEffects.ScheduleSouthernCross(new(), 0x10, target);
        foreach (int resource in new[] { 0, 1, 2, 4 })
        {
            Verify(southernCross, $"Southern Cross layer {resource}", draw => draw is Ff7BattlePrimarySouthernCrossDraw packet && packet.Resource == resource);
        }
        for (int resource = 5; resource <= 10; resource++)
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.SouthernCross, new(0, -450, 0), resource), $"Southern Cross sprite {resource}");
        }

        Verify(Ff7BattlePrimaryEffects.ScheduleShadyBreath(new(), 0x10), "Shady Breath", draw => draw is Ff7BattlePrimaryBadBreathDraw { Shady: true });

        Ff7BattlePrimaryState harrier = Ff7BattlePrimaryEffects.ScheduleHarrier(new(), 0, 0x10);
        Verify(harrier, "Harrier launch", draw => draw is Ff7BattlePrimaryHarrierLaunchDraw);
        foreach (int model in new[] { 0, 1 })
        {
            Verify(harrier, $"Harrier model {model}", draw => draw is Ff7BattlePrimaryHarrierModelDraw missile && missile.Model == model);
        }
        foreach (int resource in new[] { 2, 3, 4 })
        {
            Verify(harrier, $"Harrier sprite {resource}", draw => draw is Ff7BattlePrimaryHarrierSpriteDraw plume && plume.Resource == resource);
        }

        Ff7BattlePrimaryState autumn = Ff7BattlePrimaryEffects.ScheduleAutumnLeaves(new(), 0x10, new(-1000, -500, 300), default);
        for (int index = 0; index <= 5; index++)
        {
            int model = index;
            Verify(autumn, $"Autumn Leaves model {model}", draw => draw is Ff7BattlePrimaryAutumnLeavesDraw leaf && leaf.Model == model);
        }
        Ff7BattlePrimaryState eruption = Ff7BattlePrimaryEffects.ScheduleEruption(new(), 0x10, new(-1000, -500, 300));
        Verify(eruption, "Eruption", draw => draw is Ff7BattlePrimaryEruptionDraw);
        Verify(eruption, "Eruption flash", draw => draw is Ff7BattlePrimaryGrandSparkFlashDraw);
        Ff7BattlePrimaryState waterWave = Ff7BattlePrimaryEffects.ScheduleWaterWave(new(), 0, 0x10);
        for (int index = 1; index <= 8; index++)
        {
            int model = index;
            Verify(waterWave, $"Water Wave model {model}", draw => draw is Ff7BattlePrimaryWaveMeshDraw { Water: true } mesh && mesh.Model == model);
        }
        Verify(waterWave, "Water Wave orb", draw => draw is Ff7BattlePrimaryWaveSpriteDraw { Water: true, Resource: 9 });
        Verify(waterWave, "Water Wave fragments", draw => draw is Ff7BattlePrimaryWaveSpriteDraw { Water: true, Resource: 11 });
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.WaterWave, new(0, -450, 0), 10), "Water Wave impact");

        Ff7BattlePrimaryState grudge = Ff7BattlePrimaryEffects.ScheduleGrudge(new(), 0x10);
        Verify(grudge, "Everyone's Grudge hit", draw => draw is Ff7BattlePrimaryGrudgeDraw { Skull: false });
        Verify(grudge, "Everyone's Grudge skull", draw => draw is Ff7BattlePrimaryGrudgeDraw { Skull: true });

        random.Restore(seed);
        Ff7BattlePrimaryState badMouth = Ff7BattlePrimaryEffects.ScheduleBadMouth(new(), 0, 0x10, 4, context.NextCrt);
        Ff7BattleRngState badMouthSeed = random.Capture();
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 8 })
        {
            Verify(badMouth, $"Bad Mouth {resource}", draw => draw is Ff7BattlePrimaryBadMouthDraw sprite && sprite.Resource == resource, effectSeed: badMouthSeed);
        }
        foreach (int resource in new[] { 6, 7 })
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BadMouth, new(0, -450, 0), resource), $"Bad Mouth burst {resource}");
        }

        random.Restore(seed);
        Ff7BattlePrimaryState stoneStare = Ff7BattlePrimaryEffects.ScheduleStoneStare(new(), 0, 0x10, context);
        Ff7BattleRngState stareSeed = random.Capture();
        for (int index = 0; index <= 10; index++)
        {
            int model = index;
            Verify(stoneStare, $"Stone Stare model {model}", draw => draw is Ff7BattlePrimaryStoneStareModelDraw packet && packet.Model == model, effectSeed: stareSeed);
        }
        for (int index = 11; index <= 16; index++)
        {
            int resource = index;
            Verify(stoneStare, $"Stone Stare sprite {resource}", draw => draw is Ff7BattlePrimaryStoneStareSpriteDraw sprite && sprite.Resource == resource, effectSeed: stareSeed);
        }
        Verify(stoneStare, "Stone Stare fracture", draw => draw is Ff7BattlePrimaryStoneStareFractureDraw, effectSeed: stareSeed);

        random.Restore(seed);
        Ff7BattlePrimaryState rockToss = Ff7BattlePrimaryEffects.ScheduleRockToss(new(), 0, 0x10, context.NextCrt);
        Ff7BattleRngState rockSeed = random.Capture();
        foreach (int resource in new[] { 0, 1, 4 })
        {
            Verify(rockToss, $"Rock Toss {resource}", draw => draw is Ff7BattlePrimaryRockTossDraw packet && packet.Resource == resource, effectSeed: rockSeed);
        }

        for (byte selector = 0x51; selector <= 0x54; selector++)
        {
            Ff7BattlePrimaryState geyser = Ff7BattlePrimaryEffects.ScheduleGeyser(new(), 0, 0x10, selector);
            if (selector == 0x54)
            {
                Verify(geyser, "Gold Mountain coins", draw => draw is Ff7BattlePrimaryGoldCoinDraw { Fade: 0 });
                Verify(geyser, "Gold Mountain fading coins", draw => draw is Ff7BattlePrimaryGoldCoinDraw { Fade: > 0 });
            }
            else
            {
                Verify(geyser, $"Geyser {selector:X2} particles", draw => draw is Ff7BattlePrimaryEruptionDraw stream && stream.Selector == selector);
            }
            if (selector != 0x51)
            {
                Verify(geyser, $"Geyser {selector:X2} flash", draw => draw is Ff7BattlePrimaryGeyserFlashDraw);
            }
        }

        Ff7BattlePrimaryState waterGun = Ff7BattlePrimaryEffects.ScheduleWaterGun(new(), 0, 0x10);
        Verify(waterGun, "Water Gun stream", draw => draw is Ff7BattlePrimaryWaterGunModelDraw);
        Verify(waterGun, "Water Gun splash", draw => draw is Ff7BattlePrimaryWaterGunSpriteDraw { Resource: 1 });
        Verify(waterGun, "Water Gun sparks", draw => draw is Ff7BattlePrimaryWaterGunSpriteDraw { Resource: 2 });

        Verify(Ff7BattlePrimaryEffects.ScheduleWLaser(new(), 0, 0x10), "W-Laser", draw => draw is Ff7BattlePrimaryWLaserDraw);
        for (int resource = 1; resource <= 3; resource++)
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.WLaser, new(0, -450, 0), resource), $"W-Laser burst {resource}");
        }

        Verify(Ff7BattlePrimaryEffects.ScheduleAero3(new(), 0x10), "Aero3 ribbons", draw => draw is Ff7BattlePrimaryAero3Draw);

        Verify(Ff7BattlePrimaryEffects.ScheduleTropicWind(new(), 0, 0x10), "Tropic Wind", draw => draw is Ff7BattlePrimaryMagicBreathDraw { Heat: true });
        Ff7BattlePrimaryState tornadeWave = Ff7BattlePrimaryEffects.ScheduleTornadeWave(new(), 0x10);
        foreach (Ff7BattleTornadoPart part in Enum.GetValues<Ff7BattleTornadoPart>())
        {
            Verify(tornadeWave, $"Tornade Wave {part}", draw => draw is Ff7BattlePrimaryTornadoDraw { Wave: true } packet && packet.Part == part, new(new(150, -3600, -8500), new(0, -2400, 0)), finalFade: new(0, 0, 0, 1024));
        }

        Ff7BattlePrimaryState waterball = Ff7BattlePrimaryEffects.ScheduleWaterball(new(), 0, 0x10);
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 7, 9 })
        {
            Verify(waterball, $"Waterball {resource}", draw => draw is Ff7BattlePrimaryWaterballDraw packet && packet.Resource == resource, resource == 0 ? new SceneCameraPlacement(new(150, 2800, -3100), new(0, 200, 0)) : close);
        }

        foreach (bool avalanche in new[] { false, true })
        {
            string name = avalanche ? "Avalanche" : "Cold Snap";
            Ff7BattlePrimaryState frozen = avalanche
                ? Ff7BattlePrimaryEffects.ScheduleAvalanche(new(), 0x10, new(-1000, -500, 300), default)
                : Ff7BattlePrimaryEffects.ScheduleColdSnap(new(), 0, 0x10);
            SceneCameraPlacement? distant = avalanche ? new(new(150, -5000, -29000), new(0, -1000, 0)) : null;
            for (int index = 0; index < (avalanche ? 2 : 10); index++)
            {
                int model = index;
                Verify(frozen, $"{name} model {model}", draw => draw is Ff7BattlePrimaryFrozenModelDraw packet && packet.Avalanche == avalanche && packet.Model == model, distant);
            }
            for (int index = 0; index < 3; index++)
            {
                int resource = index + (avalanche ? 2 : 10);
                Verify(frozen, $"{name} sprite {resource}", draw => draw is Ff7BattlePrimaryFrozenSpriteDraw packet && packet.Avalanche == avalanche && packet.Resource == resource);
            }
            Verify(frozen, $"{name} shell", draw => draw is Ff7BattlePrimaryFrozenShellDraw packet && packet.Avalanche == avalanche);
        }

        Ff7BattlePrimaryState bigBreath = Ff7BattlePrimaryEffects.ScheduleBigBreath(new(), 0, 0x10, beamContext);
        for (int model = 0; model <= 10; model++)
        {
            Verify(bigBreath, $"Big Breath model {model}", draw => draw is Ff7BattlePrimaryUltimaBeamModelDraw { BigBreath: true } packet && packet.Model == model, model is 4 or 6 ? beamView : null, effectContext: beamContext, effectSeed: beamSeed);
        }
        Verify(bigBreath, "Big Breath core", draw => draw is Ff7BattlePrimaryUltimaBeamSpriteDraw { BigBreath: true, Resource: 11, Core: true }, effectContext: beamContext, effectSeed: beamSeed);
        Verify(bigBreath, "Big Breath halo", draw => draw is Ff7BattlePrimaryUltimaBeamSpriteDraw { BigBreath: true, Resource: 11, Core: false }, effectContext: beamContext, effectSeed: beamSeed);
        Verify(bigBreath, "Big Breath sparks", draw => draw is Ff7BattlePrimaryUltimaBeamSpriteDraw { BigBreath: true, Resource: 13 }, effectContext: beamContext, effectSeed: beamSeed);
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BigBreath, new(0, -450, 0), 14), "Big Breath burst");
        Ff7BattlePrimaryState vacuum = Ff7BattlePrimaryEffects.ScheduleVacuum(new(), 0, 0x10);
        for (int resource = 0; resource <= 2; resource++)
        {
            Verify(vacuum, $"Vacuum {resource}", draw => draw is Ff7BattlePrimaryVacuumDraw packet && packet.Resource == resource, resource == 1 ? new SceneCameraPlacement(new(1800, -1000, -4400), new(1800, -500, -500)) : close);
        }
        Ff7BattlePrimaryState scatterBeam = Ff7BattlePrimaryEffects.ScheduleScatterBeam(new(), 0, 0x10, context);
        for (int model = 0; model <= 3; model++)
        {
            Verify(scatterBeam, $"Scatter Beam {model}", draw => draw is Ff7BattlePrimaryScatterBeamModelDraw packet && packet.Model == model);
        }
        for (int resource = 4; resource <= 9; resource++)
        {
            Verify(scatterBeam, $"Scatter Beam sprite {resource}", draw => draw is Ff7BattlePrimaryScatterBeamSpriteDraw packet && packet.Resource == resource, resource == 5 ? overhead : null, transparent: resource == 4);
        }
        Ff7BattlePrimaryState refuse = Ff7BattlePrimaryEffects.ScheduleRefuse(new(), 0x10, new(-1000, -500, 300), target);
        Verify(refuse, "Refuse model", draw => draw is Ff7BattlePrimaryRefuseModelDraw);
        foreach (int resource in new[] { 2, 4, 5, 6 })
        {
            Verify(refuse, $"Refuse sprite {resource}", draw => draw is Ff7BattlePrimaryRefuseSpriteDraw packet && packet.Resource == resource);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.Refuse, new(0, -450, 0), 3), "Refuse debris");
        Ff7BattlePrimaryState triangle = Ff7BattlePrimaryEffects.ScheduleTriangleAttack(new(), 0, 0x10);
        for (int model = 0; model <= 12; model++)
        {
            Verify(triangle, $"Triangle Attack {model}", draw => draw is Ff7BattlePrimaryTriangleAttackModelDraw packet && packet.Model == model, close);
        }
        foreach (int resource in new[] { 13, 14, 15, 16, 17, 20 })
        {
            Verify(triangle, $"Triangle Attack sprite {resource}", draw => draw is Ff7BattlePrimaryTriangleAttackSpriteDraw packet && packet.Resource == resource, close, effectSeed: seed with { CrtSeed = 26 });
        }
        foreach (int resource in new[] { 18, 19 })
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.TriangleAttack, new(0, -450, 0), resource), $"Triangle Attack burst {resource}");
        }
        Ff7BattlePrimaryState bombBlast = Ff7BattlePrimaryEffects.ScheduleBombBlast(new(), 0, 0x10);
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 10 })
        {
            Verify(bombBlast, $"Bomb Blast {resource}", draw => draw is Ff7BattlePrimaryBombBlastDraw packet && packet.Resource == resource);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BombBlast, new(0, -450, 0), 8) { FixedFrame = 2, Velocity = new(0, -100, 0) }, "Bomb Blast shard");
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BombBlast, new(0, -450, 0), 9) { Basis = new(new(4096, 0, 0), new(0, 4096, 0), new(0, 0, 4096)), Velocity = new(0, -100, 0) }, "Bomb Blast fragment");
        for (byte selector = 0x2E; selector <= 0x37; selector++)
        {
            Ff7BattlePrimaryState card = Ff7BattlePrimaryEffects.ScheduleCard(new(), 0, 0x10, selector, 0x10);
            foreach (Ff7BattleCardPhase phase in Enum.GetValues<Ff7BattleCardPhase>())
            {
                Verify(card, $"Card {selector:X} {phase}", draw => draw is Ff7BattlePrimaryCardModelDraw packet && packet.Phase == phase);
            }
            switch (selector)
            {
                case 0x2E:
                    Verify(card, "Spade fade", draw => draw is Ff7BattlePrimaryCardModelDraw { Weight: > 0 and < 255 });
                    break;
                case 0x2F:
                case 0x33:
                    Verify(card, $"Healing {selector:X}", draw => draw is Ff7BattlePrimaryCureDraw);
                    break;
                case 0x30:
                    Verify(card, "Club ground", draw => draw is Ff7BattlePrimaryQuakeDraw { Club: true }, overhead);
                    break;
                case 0x31:
                    foreach (int resource in new[] { 4, 5 })
                    {
                        Verify(card, $"Diamond model {resource}", draw => draw is Ff7BattlePrimaryCardSuitModelDraw packet && packet.Resource == resource);
                    }
                    foreach (int resource in new[] { 2, 3 })
                    {
                        Verify(card, $"Diamond sprite {resource}", draw => draw is Ff7BattlePrimaryCardSuitSpriteDraw packet && packet.Resource == resource);
                    }
                    break;
                case 0x32:
                    Verify(card, "Joker actor", draw => draw is Ff7BattlePrimaryDeathSentenceDraw);
                    break;
                case 0x34:
                    foreach (Ff7BattleRemoveLayer layer in Enum.GetValues<Ff7BattleRemoveLayer>())
                    {
                        Verify(card, $"Hidden One {layer}", draw => draw is Ff7BattlePrimaryRemoveDraw { HiddenOne: true } packet && packet.Layer == layer, new(new(150, -3000, -4500), new(0, -400, 0)));
                    }
                    break;
                case 0x35:
                    for (int model = 3; model <= 21; model++)
                    {
                        Verify(card, $"Star {model}", draw => draw is Ff7BattlePrimaryTarotStarModelDraw packet && packet.Model == model);
                    }
                    foreach (int resource in new[] { 1, 2, 22 })
                    {
                        Verify(card, $"Star sprite {resource}", draw => draw is Ff7BattlePrimaryTarotStarSpriteDraw packet && packet.Resource == resource);
                    }
                    break;
                case 0x36:
                    for (int model = 0; model <= 1; model++)
                    {
                        Verify(card, $"Tarot Silence {model}", draw => draw is Ff7BattlePrimaryStatusMeshDraw { Card: true } packet && packet.Model == model);
                    }
                    break;
                case 0x37:
                    foreach (Ff7BattleTimeMagicModel model in new[] { Ff7BattleTimeMagicModel.StopFace, Ff7BattleTimeMagicModel.StopRing, Ff7BattleTimeMagicModel.StopHand })
                    {
                        Verify(card, $"Tarot {model}", draw => draw is Ff7BattlePrimaryTimeMagicDraw { Card: true } packet && packet.Model == model);
                    }
                    break;
            }
        }
        foreach (bool reverse in new[] { false, true })
        {
            Ff7BattlePrimaryState tsunami = Ff7BattlePrimaryEffects.ScheduleBigWave(new(), 0x10, new(0, -500, 3000), target, sewer: true, reverse: reverse);
            for (int resource = 0; resource <= 3; resource++)
            {
                Verify(tsunami, $"Sewer Tsunami {resource} reverse={reverse}", draw => draw is Ff7BattlePrimaryBigWaveDraw { Sewer: true } wave && wave.Resource == resource, new(new(150, -2600, -8500), new(0, -1500, 0)));
            }
        }
        for (byte selector = 0x7F; selector <= 0x82; selector++)
        {
            Ff7BattlePrimaryState thrown = Ff7BattlePrimaryEffects.ScheduleShieldThrow(new(), 0, 0x10, selector);
            for (int model = 0; model < 4; model += selector is 0x7F or 0x81 ? 2 : 1)
            {
                Verify(thrown, $"Shield Throw {selector:X} {model}", draw => draw is Ff7BattlePrimaryShieldThrowDraw packet && packet.Model == model, effectContext: beamContext);
            }
            Verify(thrown, $"Shield Throw {selector:X} flash", draw => draw is Ff7BattlePrimaryGeyserFlashDraw, effectContext: beamContext);
        }
        Ff7BattlePrimaryState icicle = Ff7BattlePrimaryEffects.ScheduleIcicleDrop(new(), 0, 0x10);
        for (int resource = 0; resource <= 4; resource++)
        {
            Verify(icicle, $"Icicle Drop {resource}", draw => draw is Ff7BattlePrimaryIcicleDropDraw packet && packet.Resource == resource, effectSeed: seed with { CrtSeed = 2 });
        }
        foreach (int resource in new[] { 5, 6 })
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.IcicleDrop, new(0, -450, 0), resource) { Velocity = new(0, -320, 0) }, $"Icicle Drop shard {resource}");
        }
        foreach (bool gold in new[] { false, true })
        {
            Ff7BattlePrimaryState emerald = Ff7BattlePrimaryEffects.ScheduleEmeraldLaser(new(), 0, 0x10, gold);
            foreach (int model in gold ? new[] { 3, 5 } : new[] { 2, 4 })
            {
                Verify(emerald, $"Emerald Laser {model}", draw => draw is Ff7BattlePrimaryEmeraldLaserModelDraw packet && packet.Model == model);
            }
            for (int resource = 0; resource < 2; resource++)
            {
                Verify(emerald, $"Emerald Laser sprite {resource} gold={gold}", draw => draw is Ff7BattlePrimaryEmeraldLaserSpriteDraw packet && packet.Resource == resource);
            }
        }
        foreach (Ff7BattleShotKind kind in Enum.GetValues<Ff7BattleShotKind>())
        {
            Ff7BattlePrimaryState shot = Ff7BattlePrimaryEffects.ScheduleShot(new(), 0, 0x10, kind);
            int models = kind == Ff7BattleShotKind.Wheel ? 1 : kind == Ff7BattleShotKind.Seed ? 2 : 0;
            for (int model = 0; model < models; model++)
            {
                Verify(shot, $"{kind} model {model}", draw => draw is Ff7BattlePrimaryShotModelDraw packet && packet.Model == model, close);
            }
            int last = kind == Ff7BattleShotKind.Wheel ? 7 : kind == Ff7BattleShotKind.Seed ? 2 : 1;
            for (int resource = models; resource <= last; resource++)
            {
                Verify(shot, $"{kind} sprite {resource}", draw => draw is Ff7BattlePrimaryShotSpriteDraw packet && packet.Resource == resource, close, effectSeed: seed with { CrtSeed = 2 });
            }
        }
        Ff7BattlePrimaryState rocks = Ff7BattlePrimaryEffects.ScheduleFallingRocks(new(), 0, 0x10);
        for (int resource = 0; resource <= 13; resource++)
        {
            Verify(rocks, $"Falling Rocks {resource}", draw => draw is Ff7BattlePrimaryFallingRocksDraw packet && packet.Resource == resource, resource is >= 7 and <= 10 ? overhead : null);
        }
        Ff7BattlePrimaryState crawler = Ff7BattlePrimaryEffects.ScheduleCrawlerBreath(new(), 0, 0x10);
        for (int resource = 0; resource < 4; resource++)
        {
            Verify(crawler, $"Crawler Breath {resource}", draw => draw is Ff7BattlePrimaryCrawlerBreathDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState emeraldBeam = Ff7BattlePrimaryEffects.ScheduleEmeraldBeam(new(), 0, 0x10);
        for (int resource = 0; resource <= 3; resource++)
        {
            Verify(emeraldBeam, $"Emerald Beam sprite {resource}", draw => draw is Ff7BattlePrimaryEmeraldBeamSpriteDraw packet && packet.Resource == resource);
        }
        for (int model = 4; model <= 6; model++)
        {
            Verify(emeraldBeam, $"Emerald Beam model {model}", draw => draw is Ff7BattlePrimaryEmeraldBeamModelDraw packet && packet.Model == model);
        }
        Ff7BattlePrimaryState swamp = Ff7BattlePrimaryEffects.ScheduleGrandSpark(new(), 0, 0x10, swamp: true);
        Verify(swamp, "Swamp Shoot segment", draw => draw is Ff7BattlePrimaryGrandSparkModelDraw { Swamp: true });
        Verify(swamp, "Swamp Shoot shard", draw => draw is Ff7BattlePrimaryGrandSparkSpriteDraw { Swamp: true, Smoke: false }, transparent: true);
        Verify(swamp, "Swamp Shoot smoke", draw => draw is Ff7BattlePrimaryGrandSparkSpriteDraw { Swamp: true, Smoke: true });
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.SwampShoot, new(0, -450, 0), 1), "Swamp Shoot debris");
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.SwampShoot, new(0, -450, 0), 2), "Swamp Shoot burst");
        Ff7BattlePrimaryState oil = Ff7BattlePrimaryEffects.ScheduleOil(new(), 0, 0x10);
        for (int resource = 0; resource <= 8; resource++)
        {
            Verify(oil, $"Oil {resource}", draw => draw is Ff7BattlePrimaryWaterGunModelDraw { Oil: true } packet && packet.Resource == resource, resource == 0 ? null : overhead);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.Oil, new(0, -450, 0), 11), "Oil impact");
        Ff7BattlePrimaryState abnormal = Ff7BattlePrimaryEffects.ScheduleAbnormalBreath(new(), 0x10, new(-1000, -500, 300), target);
        for (int resource = 0; resource < 4; resource++)
        {
            Verify(abnormal, $"Abnormal Breath {resource}", draw => draw is Ff7BattlePrimaryAbnormalBreathDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState search = Ff7BattlePrimaryEffects.ScheduleSearch(new(), 0, 0x10);
        for (int model = 0; model < 2; model++)
        {
            Verify(search, $"Search {model}", draw => draw is Ff7BattlePrimaryScopeMeshDraw { Search: true } packet && packet.Mesh.Model == model);
        }
        Verify(search, "Search impact", draw => draw is Ff7BattlePrimaryScopeSpriteDraw { Search: true });
        Ff7BattlePrimaryState shower = Ff7BattlePrimaryEffects.ScheduleShower(new(), 0, 0x10);
        for (int resource = 0; resource <= 5; resource++)
        {
            Verify(shower, $"Shower {resource}", draw => draw is Ff7BattlePrimaryShowerDraw packet && packet.Resource == resource, effectContext: beamContext);
        }
        Ff7BattlePrimaryState extinguish = Ff7BattlePrimaryEffects.ScheduleMagicExtinguish(new(), 0, 0x10);
        Verify(extinguish, "Magic Extinguish flash", draw => draw is Ff7BattlePrimaryJammerModelDraw { Extinguish: true });
        for (int resource = 2; resource <= 11; resource++)
        {
            Verify(extinguish, $"Magic Extinguish sprite {resource}", draw => draw is Ff7BattlePrimaryJammerSpriteDraw { Extinguish: true } packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState bomber = Ff7BattlePrimaryEffects.ScheduleNapalm(new(), 0, 0x10, hellBomber: true);
        foreach (int model in new[] { 0, 2, 3, 4, 5 })
        {
            Verify(bomber, $"Hell Bomber model {model}", draw => draw is Ff7BattlePrimaryNapalmMeshDraw { HellBomber: true } packet && packet.Model == model);
        }
        foreach (int resource in new[] { 6, 7, 8, 10, 11, 12 })
        {
            Verify(bomber, $"Hell Bomber sprite {resource}", draw => draw is Ff7BattlePrimaryNapalmSpriteDraw { HellBomber: true } packet && packet.Resource == resource);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.HellBomber, new(0, -450, 0), 9), "Hell Bomber sparks");
        Ff7BattlePrimaryContext stormContext = context with
        {
            JointPoint = (slot, _) => slot == 4 ? new(0, -1200, 5600) : target,
            ActorPoint = (_, _, _) => new(0, -1200, 5600),
            TargetMaskCenter = _ => target
        };
        Ff7BattlePrimaryState storm = Ff7BattlePrimaryEffects.ScheduleAireTamStorm(new(), 4, 1);
        for (int layer = 0; layer < 3; layer++)
        {
            Verify(storm, $"Aire Tam Storm particles {layer}", draw => draw is Ff7BattlePrimaryAireTamStormParticlesDraw packet && packet.Group == layer, effectContext: stormContext);
            Verify(storm, $"Aire Tam Storm strip {layer}", draw => draw is Ff7BattlePrimaryAireTamStormStripDraw packet && packet.Layer == layer, effectContext: stormContext);
        }
        for (int model = 2; model <= 8; model++)
        {
            Verify(storm, $"Aire Tam Storm model {model}", draw => draw is Ff7BattlePrimaryAireTamStormModelDraw packet && packet.Model == model, effectContext: stormContext);
        }
        Ff7BattlePrimaryState fourLaser = Ff7BattlePrimaryEffects.ScheduleLightShell(new(), 0, 0x10, fourLaser: true);
        for (int resource = 0; resource <= 18; resource++)
        {
            if (resource != 14)
            {
                Verify(fourLaser, $"Four Laser {resource}", draw => draw is Ff7BattlePrimaryLightShellDraw { FourLaser: true } packet && packet.Resource == resource, resource == 12 ? new(new(0, 20, -2200), new(0, 200, 0)) : camera);
            }
        }
        Ff7BattlePrimaryState seal = Ff7BattlePrimaryEffects.ScheduleFlyingSickle(new(), 0, 0x10, shamSeal: true);
        Verify(seal, "Sham Seal launch", draw => draw is Ff7BattlePrimaryFlyingSickleSpriteDraw { ShamSeal: true, Launch: true });
        Verify(seal, "Sham Seal hit", draw => draw is Ff7BattlePrimaryFlyingSickleSpriteDraw { ShamSeal: true, Launch: false });
        Verify(seal, "Sham Seal flight", draw => draw is Ff7BattlePrimaryFlyingSickleModelDraw { ShamSeal: true });
        Ff7BattlePrimaryState missile = Ff7BattlePrimaryEffects.ScheduleConfuMissile(new(), 0, 0x10);
        for (int model = 0; model < 10; model++)
        {
            Verify(missile, $"Confu Missile {model}", draw => draw is Ff7BattlePrimaryConfuMissileModelDraw packet && packet.Model == model, close);
        }
        foreach (int resource in new[] { 10, 12, 13 })
        {
            Verify(missile, $"Confu Missile sprite {resource}", draw => draw is Ff7BattlePrimaryConfuMissileSpriteDraw packet && packet.Resource == resource, close);
        }
        Verify(missile, "Confu Missile sparks", draw => draw is Ff7BattlePrimaryConfuMissileSparkDraw, close);
        Ff7BattlePrimaryContext diamondContext = context with { JointPoint = (slot, _) => slot == 4 ? new(0, -1800, 3500) : target };
        Ff7BattlePrimaryState diamond = Ff7BattlePrimaryEffects.ScheduleDiamondFlash(new(), 4, 1, diamondContext);
        for (int model = 0; model <= 15; model++)
        {
            Verify(diamond, $"Diamond Flash {model}", draw => draw is Ff7BattlePrimaryDiamondFlashModelDraw packet && packet.Model == model, model == 15 ? new SceneCameraPlacement(new(6400, -4200, -6400), new(0, -1350, 1500)) : null, effectContext: diamondContext);
        }
        foreach (int resource in new[] { 16, 17, 19 })
        {
            Verify(diamond, $"Diamond Flash sprite {resource}", draw => draw is Ff7BattlePrimaryDiamondFlashSpriteDraw packet && packet.Resource == resource, effectContext: diamondContext);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DiamondFlash, new(0, -450, 0), 18) { Velocity = new(0, -100, 0) }, "Diamond Flash burst");
        Ff7BattlePrimaryState peacock = Ff7BattlePrimaryEffects.SchedulePeacock(new(), 0, 0x10);
        for (int resource = 0; resource < 4; resource++)
        {
            Verify(peacock, $"Peacock {resource}", draw => draw is Ff7BattlePrimaryPeacockDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState warCry = Ff7BattlePrimaryEffects.ScheduleUltrasound(new(), 0, 0x10, warCry: true);
        for (int resource = 0; resource <= 2; resource++)
        {
            Verify(warCry, $"War Cry {resource}", draw => draw is Ff7BattlePrimaryUltrasoundDraw { WarCry: true } packet && packet.Resource == resource);
        }
        foreach (byte selector in new byte[] { 0x6D, 0x45 })
        {
            Ff7BattleBillboardBank bank = selector == 0x6D ? Ff7BattleBillboardBank.WaveArtillery : Ff7BattleBillboardBank.DragonCannon;
            Ff7BattlePrimaryState cannon = Ff7BattlePrimaryEffects.ScheduleWaveArtillery(new(), 0, 0x10, beamContext, selector);
            for (int model = 0; model <= 10; model++)
            {
                if (selector == 0x45 && model == 1)
                {
                    continue;
                }
                Verify(cannon, $"{bank} model {model}", draw => draw is Ff7BattlePrimaryUltimaBeamModelDraw packet && packet.Bank == bank && packet.Model == model, model is 4 or 6 ? beamView : null, effectContext: beamContext, effectSeed: beamSeed);
            }
            Verify(cannon, $"{bank} core", draw => draw is Ff7BattlePrimaryUltimaBeamSpriteDraw { Resource: 11, Core: true } packet && packet.Bank == bank, effectContext: beamContext, effectSeed: beamSeed);
            Verify(cannon, $"{bank} halo", draw => draw is Ff7BattlePrimaryUltimaBeamSpriteDraw { Resource: 11, Core: false } packet && packet.Bank == bank, effectContext: beamContext, effectSeed: beamSeed);
            Verify(cannon, $"{bank} sparks", draw => draw is Ff7BattlePrimaryUltimaBeamSpriteDraw { Resource: 13 } packet && packet.Bank == bank, effectContext: beamContext, effectSeed: beamSeed);
            VerifySecondary(new Ff7BattleTimedBillboard(bank, new(0, -450, 0), 14), $"{bank} burst");
        }
        Ff7BattlePrimaryState blaster = Ff7BattlePrimaryEffects.ScheduleBlaster(new(), 0, 0x10);
        for (int resource = 0; resource <= 22; resource++)
        {
            if (resource != 20)
            {
                Verify(blaster, $"Blaster {resource}", draw => draw is Ff7BattlePrimaryBlasterDraw packet && packet.Resource == resource);
            }
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleRollingFire(new(), 0, 0x10), "Rolling Fire", draw => draw is Ff7BattlePrimaryFlameThrowerDraw { Blue: false });
        Ff7BattlePrimaryContext sandContext = context with
        {
            ModelMask = 7,
            ShadowParameters = _ => new(4000, 4000, -1),
            ActorRoot = slot => new(680 * slot - 680, 0, -3450)
        };
        Ff7BattlePrimaryState sand = Ff7BattlePrimaryEffects.ScheduleWhirlsand(new(), 1, sandContext);
        SceneCameraPlacement sandView = new(new(150, -5000, -6800), new(0, 0, -2000));
        for (int layer = 0; layer < 3; layer++)
        {
            Verify(sand, $"Whirlsand surface {layer}", draw => draw is Ff7BattlePrimaryWhirlsandSurfaceDraw packet && packet.Layer == layer, sandView, effectContext: sandContext);
        }
        Verify(sand, "Whirlsand dust", draw => draw is Ff7BattlePrimaryWhirlsandDustDraw, sandView, effectContext: sandContext);
        Verify(sand, "Whirlsand shadow", draw => draw is Ff7BattlePrimaryWhirlsandShadowDraw, sandView, effectContext: sandContext);
        Ff7BattlePrimaryState northernCross = Ff7BattlePrimaryEffects.ScheduleSouthernCross(new(), 0x10, target, northern: true);
        foreach (int resource in new[] { 0, 1, 2, 4 })
        {
            Verify(northernCross, $"Northern Cross layer {resource}", draw => draw is Ff7BattlePrimarySouthernCrossDraw { Northern: true } packet && packet.Resource == resource);
        }
        for (int resource = 5; resource <= 10; resource++)
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.NorthernCross, new(0, -450, 0), resource), $"Northern Cross sprite {resource}");
        }
        Ff7BattlePrimaryState march = Ff7BattlePrimaryEffects.ScheduleStardustMarch(new(), 1, new(-1100, -680, 1100), new(355, 0, -580));
        for (int resource = 0; resource <= 24; resource++)
        {
            if (resource != 19)
            {
                Verify(march, $"Stardust March {resource}", draw => draw is Ff7BattlePrimaryStardustMarchDraw packet && packet.Resource == resource, new(new(150, -3600, -8500), new(-1100, -2180, 1100)));
            }
        }
        Ff7BattlePrimaryState darkBreath = Ff7BattlePrimaryEffects.ScheduleDarkDragonBreath(new(), 0x10);
        for (int resource = 0; resource <= 17; resource++)
        {
            int layer = resource;
            Verify(darkBreath, $"Dark Dragon Breath {layer}", draw => draw switch
            {
                Ff7BattlePrimaryDragonFangMeshDraw { DarkBreath: true } model => model.Model == layer,
                Ff7BattlePrimaryDragonFangSpriteDraw { DarkBreath: true } sprite => sprite.Sprite == layer,
                _ => false
            }, new(new(150, -3600, -8500), new(0, -1300, 0)), effectSeed: beamSeed);
        }
        for (int resource = 18; resource <= 24; resource++)
        {
            VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DarkDragonBreath, new(0, -450, 0), resource) { Velocity = new(0, -100, 0) }, $"Dark Dragon Breath particle {resource}");
        }
        Ff7BattlePrimaryContext tentacleContext = context with
        {
            ModelMask = 0x70,
            ActorRoot = slot => new(slot == 5 ? -1100 : 1100, 0, -3500),
            BoneCount = _ => 7,
            EffectPose = (_, joints) => joints.Fill(Matrix4x4.CreateTranslation(0, -1500, -3500))
        };
        Ff7BattlePrimaryState retract = Ff7BattlePrimaryEffects.ScheduleTentacles(new());
        SceneCameraPlacement tentacleView = new(new(150, -3600, -8500), new(0, -1300, -3500));
        Verify(retract, "Tentacle retraction", draw => draw is Ff7BattlePrimaryTentaclesActorDraw, tentacleView, effectContext: tentacleContext);
        Verify(retract, "Tentacle smoke", draw => draw is Ff7BattlePrimaryTentaclesSmokeDraw, tentacleView, effectContext: tentacleContext);
        Ff7BattlePrimaryState glass = Ff7BattlePrimaryEffects.ScheduleGlassShatter(new());
        SceneCameraPlacement glassView = new(new(150, -3600, -11000), new(-800, -1000, -500));
        Verify(glass, "Glass shards", draw => draw is Ff7BattlePrimaryGlassBurstDraw, glassView);
        Verify(glass, "Glass impact", draw => draw is Ff7BattlePrimaryGlassFlashDraw, glassView);
        Verify(glass, "Glass fans", draw => draw is Ff7BattlePrimaryGlassFanDraw, glassView);
        Ff7BattleTentacleGround tentacleGround = Ff7PcExecutableData.LoadBattleTentacleGround(installation);
        Ff7BattlePrimaryContext emergeContext = tentacleContext with { TentacleGround = () => tentacleGround };
        Ff7BattlePrimaryState emerge = Ff7BattlePrimaryEffects.ScheduleRisingTentacles(new(), emergeContext);
        foreach (bool mirrored in new[] { false, true })
        {
            Verify(emerge, $"Rising tentacle terrain {mirrored}", draw => draw is Ff7BattlePrimaryTentaclesTerrainDraw packet && packet.Mirrored == mirrored, tentacleView, effectContext: emergeContext);
        }
        Ff7BattlePrimaryState atomicRay = Ff7BattlePrimaryEffects.ScheduleAtomicRay(new(), 4, 1);
        for (int resource = 0; resource <= 25; resource++)
        {
            if (resource is 13 or 16)
            {
                continue;
            }
            Ff7BattlePrimaryContext atomicContext = context with
            {
                JointPoint = (actor, _) => actor == 4 ? new(-1100, -680, 1100) : new(425, -825, -721)
            };
            Verify(atomicRay, $"Atomic Ray {resource}", draw => draw is Ff7BattlePrimaryAtomicRayDraw packet && packet.Resource == resource, new(new(150, -3600, -8500), new(0, -1300, 0)), effectContext: atomicContext);
        }
        IReadOnlyList<short> flashes = Ff7PcExecutableData.LoadBattleActorModelResources(installation).FinalDissolveFlashes!.Value;
        Ff7BattlePrimaryContext dissolveContext = context with
        {
            ModelMask = 0x11,
            BoneCount = _ => 49,
            EffectPose = (_, joints) => joints.Fill(Matrix4x4.CreateTranslation(0, -1500, 0)),
            JointPoint = (_, _) => new(0, -1500, 0),
            FinalDissolveFlashes = () => flashes
        };
        Ff7BattlePrimaryState dissolve = Ff7BattlePrimaryEffects.ScheduleFinalDissolve(new(), dissolveContext);
        SceneCameraPlacement dissolveView = new(new(100, -2700, -5000), new(0, -1500, 0));
        Verify(dissolve, "Dissolving fragments", draw => draw is Ff7BattlePrimaryFinalDissolveFragmentsDraw, dissolveView, finalFade: new(0, 0, 0, 1023), effectContext: dissolveContext, maxTicks: 760);
        foreach (bool line in new[] { false, true })
        {
            Verify(dissolve, $"Dissolving model {line}", draw => draw is Ff7BattlePrimaryFinalDissolveModelDraw packet && packet.Line == line, dissolveView, finalFade: new(0, 0, 0, 1023), effectContext: dissolveContext, maxTicks: 760);
        }
        Ff7BattlePrimaryState healingWind = Ff7BattlePrimaryEffects.ScheduleHealingWind(new(), 0, 3);
        for (int resource = 0; resource <= 3; resource++)
        {
            Verify(healingWind, $"Healing Wind {resource}", draw => draw is Ff7BattlePrimaryHealingWindDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState boostJump = Ff7BattlePrimaryEffects.ScheduleBoostJump(new(), 0, 0x10);
        foreach (bool hit in new[] { false, true })
        {
            Verify(boostJump, $"Boost Jump hit={hit}", draw => draw is Ff7BattlePrimaryCidJumpSpriteDraw { Hyper: false } packet && packet.Hit == hit);
        }
        Ff7BattlePrimaryState grenadeBomb = Ff7BattlePrimaryEffects.ScheduleGrenadeBomb(new(), 0x10, target);
        for (int resource = 0; resource <= 6; resource++)
        {
            Verify(grenadeBomb, $"Grenade Bomb {resource}", draw => draw is Ff7BattlePrimaryBarretDraw { Attack: 0x88 } packet && packet.Resource == resource);
        }
        Verify(Ff7BattlePrimaryEffects.ScheduleBigBrawl(new(), 0, target, [4, 4, 4, 4, 4, 4, 4, 4]), "Big Brawl", draw => draw is Ff7BattlePrimaryBigBrawlDraw);
        Ff7BattlePrimaryState hammerblow = Ff7BattlePrimaryEffects.ScheduleHammerblow(new(), 0, 0x10, 0);
        for (int resource = 0; resource <= 2; resource++)
        {
            Verify(hammerblow, $"Hammerblow {resource}", draw => draw is Ff7BattlePrimaryBarretDraw { Attack: 0x8A } packet && packet.Resource == resource, overhead);
        }
        Ff7BattlePrimaryState sealEvil = Ff7BattlePrimaryEffects.ScheduleSealEvil(new(), 0x10);
        for (int resource = 0; resource < 2; resource++)
        {
            Verify(sealEvil, $"Seal Evil {resource}", draw => draw is Ff7BattlePrimarySealEvilDraw packet && packet.Resource == resource);
        }
        int weaponSample = 0;
        Ff7BattlePrimaryContext swordContext = context with { WeaponPoint = (_, point) => new(weaponSample++ * 35 - 450, -250 + point.Z, 0) };
        Ff7BattlePrimaryState climhazzard = Ff7BattlePrimaryEffects.ScheduleClimhazzard(new(), 0, 0x10);
        Verify(climhazzard, "Climhazzard spark", draw => draw is Ff7BattlePrimaryClimhazzardSparkDraw, effectContext: swordContext);
        Verify(climhazzard, "Climhazzard sword trail", draw => draw is Ff7BattlePrimaryClimhazzardSegmentDraw, effectContext: swordContext);
        Ff7BattlePrimaryState earthBreath = Ff7BattlePrimaryEffects.ScheduleEarthBreath(new(), 3);
        for (int resource = 0; resource < 2; resource++)
        {
            Verify(earthBreath, $"Breath of the Earth {resource}", draw => draw is Ff7BattlePrimaryEarthBreathDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState dragonDive = Ff7BattlePrimaryEffects.ScheduleDragonDive(new(), 0, [4, 4, 4, 4, 4, 4], context);
        Verify(dragonDive, "Dragon Dive model", draw => draw is Ff7BattlePrimaryDragonDiveModelDraw, overhead);
        Verify(dragonDive, "Dragon Dive spark", draw => draw is Ff7BattlePrimaryDragonDiveSparkDraw);
        Ff7BattlePrimaryState furyBrand = Ff7BattlePrimaryEffects.ScheduleFuryBrand(new(), 3);
        for (int resource = 0; resource < 5; resource++)
        {
            Verify(furyBrand, $"FuryBrand {resource}", draw => draw is Ff7BattlePrimaryFuryBrandDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState highwind = Ff7BattlePrimaryEffects.ScheduleHighwind(new(), 0, 0x10, target, [4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4], context);
        for (int resource = 0; resource < 5; resource++)
        {
            Verify(highwind, $"Highwind {resource}", draw => draw is Ff7BattlePrimaryHighwindModelDraw model && model.Resource == resource || draw is Ff7BattlePrimaryHighwindSpriteDraw sprite && sprite.Resource == resource);
        }
        Ff7BattlePrimaryState ungarmax = Ff7BattlePrimaryEffects.ScheduleUngarmax(new(), 0, [4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4]);
        for (int resource = 0; resource < 5; resource++)
        {
            Verify(ungarmax, $"Ungarmax {resource}", draw => draw is Ff7BattlePrimaryBarretDraw { Attack: 0x8C } packet && packet.Resource == resource, effectContext: swordContext with { WeaponPoint = (_, point) => new Vector3(350, -450, 0) + Vector3.Transform(point, Matrix4x4.CreateFromYawPitchRoll(0.7f, 0.6f, 0)) });
        }
        Ff7BattlePrimaryState protector = Ff7BattlePrimaryEffects.SchedulePlanetProtector(new(), 3);
        foreach (bool burst in new[] { false, true })
        {
            Verify(protector, $"Planet Protector burst={burst}", draw => draw is Ff7BattlePrimaryPlanetProtectorDraw packet && packet.Burst == burst);
        }
        Ff7BattlePrimaryState cidDragon = Ff7BattlePrimaryEffects.ScheduleCidDragon(new(), 0, 0x10);
        Verify(cidDragon, "Dragon body", draw => draw is Ff7BattlePrimaryCidDragonBodyDraw { Weight: > 0 });
        Verify(cidDragon, "Dragon light", draw => draw is Ff7BattlePrimaryCidDragonLightDraw);
        for (int resource = 21; resource <= 25; resource++)
        {
            Verify(cidDragon, $"Dragon {resource}", draw => draw is Ff7BattlePrimaryCidDragonSpriteDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState bladeBeam = Ff7BattlePrimaryEffects.ScheduleBladeBeam(new(), 0, 0x10, 0x20);
        for (int resource = 0; resource < 4; resource++)
        {
            Verify(bladeBeam, $"BladeBeam {resource}", draw => draw is Ff7BattlePrimaryBladeBeamDraw packet && packet.Resource == resource);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.BladeBeam, new(0, -450, 0), 1) { Basis = new(new(4096, 0, 0), new(0, 4096, 0), new(0, 0, 4096)), InitialAge = 1 }, "Blade Beam line");
        Ff7BattlePrimaryState pulseOfLife = Ff7BattlePrimaryEffects.SchedulePulseOfLife(new(), 0, 3);
        for (int resource = 0; resource < 3; resource++)
        {
            Verify(pulseOfLife, $"PulseOfLife {resource}", draw => draw is Ff7BattlePrimaryPulseOfLifeDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState satelliteBeam = Ff7BattlePrimaryEffects.ScheduleSatelliteBeam(new(), 0, 0x30, target, 0);
        for (int resource = -2; resource <= 8; resource++)
        {
            Verify(satelliteBeam, $"Satellite Beam {resource}", draw => draw is Ff7BattlePrimarySatelliteBeamDraw packet && packet.Resource == resource, resource == 8 ? overhead : null);
        }
        Ff7BattlePrimaryState dynamite = Ff7BattlePrimaryEffects.ScheduleDynamite(new(), 0, 0x10, target);
        Ff7BattlePrimaryContext dynamiteContext = context with { JointRotation = (_, _) => default };
        Verify(dynamite, "Dynamite stick", draw => draw is Ff7BattlePrimaryDynamiteModelDraw { Resource: 0 }, effectContext: dynamiteContext);
        Verify(dynamite, "Dynamite blast", draw => draw is Ff7BattlePrimaryDynamiteModelDraw { Resource: 1 }, effectContext: dynamiteContext);
        Verify(dynamite, "Dynamite fuse", draw => draw is Ff7BattlePrimaryDynamiteFuseDraw, effectContext: dynamiteContext);
        Verify(dynamite, "Dynamite fragments", draw => draw is Ff7BattlePrimaryDynamiteFragmentDraw, effectContext: dynamiteContext);
        int jumpSample = 0;
        Ff7BattlePrimaryContext jumpContext = context with { JointPoint = (actor, bone) => actor == 0 ? new(-300 + (bone == 0 ? jumpSample++ % 10 * 70 : 0), -450 - (bone == 0 ? jumpSample % 10 * 50 : 350), 0) : target };
        Ff7BattlePrimaryState hyperJump = Ff7BattlePrimaryEffects.ScheduleHyperJump(new(), 0, 0x10, random.NextCrt);
        for (int resource = 0; resource <= 6; resource++)
        {
            Verify(hyperJump, $"Hyper Jump {resource}", draw => draw is Ff7BattlePrimaryHyperJumpModelDraw packet && packet.Resource == resource, resource == 1 ? new(new(150, -1900, -11700), new(0, -1600, 0)) : overhead, effectContext: jumpContext);
        }
        Verify(hyperJump, "Hyper Jump burst", draw => draw is Ff7BattlePrimaryHyperJumpBurstDraw, effectContext: jumpContext);
        foreach (bool hit in new[] { false, true })
        {
            Verify(hyperJump, $"Hyper Jump hit={hit}", draw => draw is Ff7BattlePrimaryCidJumpSpriteDraw { Hyper: true } packet && packet.Hit == hit, effectContext: jumpContext);
        }
        SceneCameraPlacement gospelSky = new(new(0, -5000, -1000), new(0, -8000, 0));
        Ff7BattlePrimaryState greatGospel = Ff7BattlePrimaryEffects.ScheduleGreatGospel(new(), 0, 3, context);
        for (int resource = 0; resource < 8; resource++)
        {
            Verify(greatGospel, $"Great Gospel {resource}", draw => draw is Ff7BattlePrimaryGreatGospelDraw packet && packet.Resource == resource, resource is 0 or 1 or 3 ? gospelSky : null);
        }
        Ff7BattlePrimaryState catastrophe = Ff7BattlePrimaryEffects.ScheduleCatastrophe(new(), 0, 0x30, [5, 4, 5, 4, 5, 4, 5, 4, 5, 4], new(355, 0, -580), default);
        Ff7BattlePrimaryContext catastropheContext = context with { WeaponPoint = (_, point) => new Vector3(350, -450, 0) + point };
        for (int resource = 0; resource < 7; resource++)
        {
            Verify(catastrophe, $"Catastrophe {resource}", draw => draw is Ff7BattlePrimaryCatastropheDraw packet && packet.Resource == resource, effectContext: catastropheContext);
        }
        Ff7BattlePrimaryState meteorain = Ff7BattlePrimaryEffects.ScheduleMeteorain(new(), 0, [4, 4, 4, 4, 4, 4], context);
        for (int resource = 0; resource <= 8; resource++)
        {
            Verify(meteorain, $"Meteorain {resource}", draw => draw is Ff7BattlePrimaryMeteorainDraw packet && packet.Resource == resource, resource is 1 or 2 or 7 ? overhead : null);
        }
        Verify(bladeBeam, "Blade Beam split rays", draw => draw is Ff7BattlePrimaryBladeBeamDraw { Resource: 4 });
        Verify(Ff7BattlePrimaryEffects.ScheduleBladeBeam(new(), 0, 0x10, 0), "Blade Beam cloud", draw => draw is Ff7BattlePrimaryBladeBeamDraw { Resource: 3, Sparks: not null });
        SceneCameraPlacement starCamera = new(new(150, -1800, -7000), new(0, -3000, 0));
        Ff7BattlePrimaryState stardustRay = Ff7BattlePrimaryEffects.ScheduleStardustRay(new(), target, [4, 4, 4, 4, 4, 4, 4, 4, 4, 4]);
        for (int resource = 0; resource <= 6; resource++)
        {
            Verify(stardustRay, $"Stardust Ray {resource}", draw => draw is Ff7BattlePrimaryStardustRayDraw packet && packet.Resource == resource, resource is 1 or 2 or 3 ? starCamera : null);
        }
        int kickSample = 0;
        Ff7BattlePrimaryContext kickContext = context with
        {
            ActorPoint = (_, bone, offset) => new Vector3(bone == 23 ? kickSample++ % 10 * 80 - 250 : -300, bone == 23 ? -480 : -260, bone == 23 ? kickSample % 10 * 50 : 0) + offset,
            TargetMaskCenter = _ => target
        };
        Ff7BattlePrimaryState somersault = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 1);
        Ff7BattlePrimaryState waterkick = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 2);
        Verify(somersault, "Somersault model", draw => draw is Ff7BattlePrimaryTifaModelDraw { Resource: 5 }, effectContext: kickContext);
        Verify(somersault, "Somersault impact", draw => draw is Ff7BattlePrimaryTifaSpriteDraw { Resource: 0 }, effectContext: kickContext);
        Verify(somersault, "Somersault arc", draw => draw is Ff7BattlePrimaryTifaArcDraw, effectContext: kickContext);
        Verify(somersault, "Somersault trail", draw => draw is Ff7BattlePrimaryTifaTrailDraw, effectContext: kickContext);
        Verify(waterkick, "Waterkick splash", draw => draw is Ff7BattlePrimaryTifaSpriteDraw { Resource: 1 }, effectContext: kickContext);
        Verify(waterkick, "Waterkick sparks", draw => draw is Ff7BattlePrimaryTifaSparkFieldDraw, effectContext: kickContext);
        Verify(waterkick, "Waterkick wave", draw => draw is Ff7BattlePrimaryTifaWaveDraw, overhead, effectContext: kickContext);
        Verify(waterkick, "Waterkick trail", draw => draw is Ff7BattlePrimaryTifaTrailDraw, effectContext: kickContext);
        Ff7BattlePrimaryState sled = Ff7BattlePrimaryEffects.ScheduleSledFang(new(), 0, 0x10, false);
        Ff7BattlePrimaryState blood = Ff7BattlePrimaryEffects.ScheduleSledFang(new(), 0, 0x10, true);
        for (int resource = 0; resource <= 2; resource++)
        {
            Verify(blood, $"Blood Fang {resource}", draw => draw is Ff7BattlePrimarySledFangDraw packet && packet.Resource == resource, overhead);
            if (resource != 0)
            {
                Verify(sled, $"Sled Fang {resource}", draw => draw is Ff7BattlePrimarySledFangDraw packet && packet.Resource == resource, overhead);
            }
        }
        Ff7BattlePrimaryState lunaticHigh = Ff7BattlePrimaryEffects.ScheduleLunaticHigh(new(), 3);
        for (int resource = 0; resource < 3; resource++)
        {
            Verify(lunaticHigh, $"LunaticHigh {resource}", draw => draw is Ff7BattlePrimaryLunaticHighDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState meteodrive = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 3);
        Ff7BattlePrimaryContext throwContext = kickContext with { BonePosition = (slot, bone) => new(350, -450 - bone, 0), ActorHomeYaw = _ => 0 };
        Verify(meteodrive, "Meteodrive ring", draw => draw is Ff7BattlePrimaryTifaModelDraw { Resource: 7 }, effectContext: throwContext);
        Verify(meteodrive, "Meteodrive spray", draw => draw is Ff7BattlePrimaryTifaSpriteDraw { Resource: 1 }, effectContext: throwContext);
        Ff7BattlePrimaryState howling = Ff7BattlePrimaryEffects.ScheduleHowlingMoon(new(), 0, 1);
        foreach (int resource in new[] { 1, 0, 3 })
        {
            Verify(howling, $"Howling Moon {resource}", draw => draw is Ff7BattlePrimaryHowlingMoonDraw packet && packet.Resource == resource);
        }
        Ff7BattlePrimaryState dolphin = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 4);
        Verify(dolphin, "Dolphin Blow", draw => draw is Ff7BattlePrimaryTifaDolphinDraw, effectContext: throwContext);
        Verify(dolphin, "Dolphin Blow ring", draw => draw is Ff7BattlePrimaryTifaModelDraw { Resource: 9 }, effectContext: throwContext);
        Verify(dolphin, "Dolphin Blow splash", draw => draw is Ff7BattlePrimaryTifaModelDraw { Resource: 10 }, effectContext: throwContext);
        Ff7BattlePrimaryState earthRave = Ff7BattlePrimaryEffects.ScheduleEarthRave(new(), 0, [5, 4, 5, 4, 5], [115, 115, 115, 115, 115]);
        foreach (int resource in new[] { 0, 1, 2, 6, 10 })
        {
            Verify(earthRave, $"Earth Rave {resource}", draw => draw is Ff7BattlePrimaryEarthRaveDraw packet && packet.Resource == resource, effectContext: throwContext);
        }
        Ff7BattlePrimaryState meteorStrike = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 5);
        foreach (int resource in new[] { 4, 6, 7, 8 })
        {
            Verify(meteorStrike, $"Meteor Strike {resource}", draw => draw is Ff7BattlePrimaryTifaModelDraw packet && packet.Resource == resource, effectContext: throwContext with { WeaponRotation = _ => default });
        }
        Ff7BattlePrimaryState dice = Ff7BattlePrimaryEffects.ScheduleDice(new(), 0, 16, 0xFF543210);
        foreach (int resource in new[] { 0, 1 })
        {
            Verify(dice, $"Dice {resource}", draw => draw is Ff7BattlePrimaryDiceDraw packet && packet.Resource == resource, effectContext: context with { JointPoint = (_, _) => new(100, -800, 300), ActorRotation = _ => new(0, 680, 0) });
        }
        Ff7BattlePrimaryState vortex = Ff7BattlePrimaryEffects.ScheduleFinishingTouch(new(), 0, 0x30, 0x10, target, context);
        Verify(vortex, "Finishing Touch glint", draw => draw is Ff7BattlePrimaryFinishingTouchModelDraw { Resource: 2 });
        Verify(vortex, "Finishing Touch flash", draw => draw is Ff7BattlePrimaryFinishingTouchModelDraw { Resource: 3 });
        Verify(vortex, "Finishing Touch wind", draw => draw is Ff7BattlePrimaryFinishingTouchWindDraw { Age: 17 });
        Verify(vortex, "Finishing Touch rubble", draw => draw is Ff7BattlePrimaryFinishingTouchRocksDraw);
        Verify(vortex, "Finishing Touch dust", draw => draw is Ff7BattlePrimaryFinishingTouchDustDraw);
        Ff7BattlePrimaryState cosmoMemory = Ff7BattlePrimaryEffects.ScheduleCosmoMemory(new(), 0, 0x30);
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 10, 14, 15, 16, 17, 18, 24, 27, 28, 30 })
        {
            Verify(cosmoMemory, $"Cosmo Memory {resource}", draw => draw is Ff7BattlePrimaryCosmoMemoryDraw packet && packet.Resource == resource, resource == 4 ? new(new(150, -1100, 3200), new(400, -1100, -2500)) : null, effectContext: context with { JointPoint = (_, _) => new(400, -100, -2500), TargetMaskCenter = _ => new(0, 0, 1800) }, maxTicks: 320);
        }
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.CosmoMemory, new(0, -450, 0), 29), "Cosmo Memory spark");
        VerifySecondary(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.CosmoMemory, new(0, -450, 0), 31), "Cosmo Memory smoke");
        foreach (byte selector in new byte[] { 0x48, 0x49, 0x4A, 0x4B })
        {
            Ff7BattlePrimaryState toyBox = Ff7BattlePrimaryEffects.ScheduleToyBox(new(), 0, 16, selector);
            int model = selector switch
            {
                0x48 => 2,
                0x49 => 1,
                0x4A => 3,
                _ => 4
            };
            Verify(toyBox, $"Toy Box {selector:X2}", draw => draw is Ff7BattlePrimaryToyBoxDraw packet && packet.Resource == model);
            Verify(toyBox, $"Toy Box trail {selector:X2}", draw => draw is Ff7BattlePrimaryToyBoxDraw packet && packet.Resource == (selector == 0x49 ? 5 : 0));
        }
        Ff7BattlePrimaryState heaven = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 6);
        Verify(heaven, "Final Heaven charge", draw => draw is Ff7BattlePrimaryTifaChargeDraw, effectContext: throwContext);
        Verify(heaven, "Final Heaven streak", draw => draw is Ff7BattlePrimaryTifaStreakDraw, effectContext: throwContext);
        foreach (int resource in new[] { 11, 12, 13, 14, 15 })
        {
            Verify(heaven, $"Final Heaven {resource}", draw => draw is Ff7BattlePrimaryTifaModelDraw packet && !packet.Shadow && packet.Resource == resource, arena: groundRenderer, effectContext: throwContext);
            if (resource >= 13)
            {
                Verify(heaven, $"Final Heaven shadow {resource}", draw => draw is Ff7BattlePrimaryTifaModelDraw packet && packet.Shadow && packet.Resource == resource, overhead, arena: groundRenderer, effectContext: throwContext);
            }
        }
        Ff7BattlePrimaryContext omniContext = context with { ActorRoot = slot => new(125 + slot * 250, 0, slot == 0 ? 2300 : -1250) };
        Ff7BattlePrimaryState omni = Ff7BattlePrimaryEffects.ScheduleOmnislash(new(), 0, [4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4], omniContext);
        foreach (int resource in new[] { 0, 1, 4, 5, 6, 7, 8, 9, 10 })
        {
            Verify(omni, $"Omnislash model {resource}", draw => draw is Ff7BattlePrimaryOmnislashModelDraw packet && packet.Resource == resource, effectContext: omniContext, maxTicks: 280);
        }
        foreach (int resource in new[] { 3, 11 })
        {
            Verify(omni, $"Omnislash lines {resource}", draw => draw is Ff7BattlePrimaryOmnislashLinesDraw packet && packet.Resource == resource, effectContext: omniContext, maxTicks: 280);
        }
        foreach (int resource in new[] { 12, 13, 14 })
        {
            Verify(omni, $"Omnislash sprites {resource}", draw => draw is Ff7BattlePrimaryOmnislashSpriteDraw packet && packet.Resource == resource, effectContext: omniContext, maxTicks: 280);
        }
        Verify(omni, "Omnislash column", draw => draw is Ff7BattlePrimaryOmnislashColumnDraw, effectContext: omniContext, maxTicks: 280);
        Ff7BattlePrimaryState luckyGirl = Ff7BattlePrimaryEffects.ScheduleLuckyGirl(new(), 0, 7);
        foreach (int resource in new[] { 0, 1, 2 })
        {
            Verify(luckyGirl, $"Lucky Girl {resource}", draw => draw is Ff7BattlePrimaryLuckyGirlDraw packet && packet.Resource == resource);
        }
        foreach (bool mog in new[] { false, true })
        {
            Ff7BattlePrimaryState slotActor = Ff7BattlePrimaryEffects.ScheduleSlotActor(new(), 0, mog ? (ushort)7 : (ushort)16, mog);
            Verify(slotActor, mog ? "Mog Dance" : "Toy Soldiers", draw => draw is Ff7BattlePrimarySlotActorDraw { Flash: < 0 });
            if (!mog)
            {
                Verify(slotActor, "Toy Soldiers flash", draw => draw is Ff7BattlePrimarySlotActorDraw { Flash: >= 0 });
            }
        }
        Ff7BattlePrimaryState shiva = Ff7BattlePrimaryEffects.ScheduleShiva(new(), -3000, 0);
        Ff7BattlePrimaryContext shivaContext = context with { SummonPoint = (_, local) => new Vector3(100, -2500, -2000) + local };
        SceneCameraPlacement shivaCamera = new(new(0, -4800, -13000), new(0, -1800, 0));
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 6, 7, 8, 10 })
        {
            Verify(shiva, $"Shiva {resource}", draw => draw is Ff7BattlePrimaryShivaDraw packet && packet.Resource == resource, resource == 3 ? new(new(4800, -3200, -11000), new(4800, -1400, -1800)) : shivaCamera, effectContext: shivaContext, maxTicks: 280);
        }
        Verify(shiva, "Shiva snow", draw => draw is Ff7BattlePrimaryShivaFlakesDraw, shivaCamera, effectContext: shivaContext, maxTicks: 280);
        Verify(shiva, "Shiva sparks", draw => draw is Ff7BattlePrimaryShivaSparksDraw, shivaCamera, effectContext: shivaContext, maxTicks: 280);
        Verify(shiva, "Shiva crystal fragments", draw => draw is Ff7BattlePrimaryShivaShatterDraw, shivaCamera, effectContext: shivaContext, maxTicks: 280);
        Ff7BattlePrimaryState bahamut = Ff7BattlePrimaryEffects.ScheduleBahamut(new(), -8000, 0);
        Ff7BattlePrimaryContext bahamutContext = context with { SummonRoot = () => new(0, -18000, -8000) };
        SceneCameraPlacement skyCamera = new(new(150, -12500, -14500), new(0, -20000, -8000));
        SceneCameraPlacement beamCamera = new(new(9500, -8400, -10400), new(0, -5300, -2900));
        foreach (int resource in new[] { 2, 3, 4, 5, 6, 7, 8, 9, 26, 27 })
        {
            Verify(bahamut, $"Bahamut {resource}", draw => draw is Ff7BattlePrimaryBahamutModelDraw packet && packet.Resource == resource, resource is 2 or 3 or 4 ? skyCamera : resource == 6 ? new(new(0, -7900, -5550), new(0, -8300, -6000)) : beamCamera, effectContext: bahamutContext, maxTicks: 368);
        }
        Verify(bahamut, "Bahamut sky flare", draw => draw is Ff7BattlePrimaryBahamutSpriteDraw { Resource: 1 }, skyCamera, effectContext: bahamutContext, maxTicks: 368);
        Verify(bahamut, "Bahamut blast", draw => draw is Ff7BattlePrimaryBahamutSpriteDraw { Resource: >= 10 }, beamCamera, effectContext: bahamutContext, maxTicks: 368);
        Verify(bahamut, "Bahamut rays", draw => draw is Ff7BattlePrimaryBahamutRaysDraw, beamCamera, effectContext: bahamutContext, maxTicks: 368);
        Ff7BattlePrimaryState ifrit = Ff7BattlePrimaryEffects.ScheduleIfrit(new(), -3000, 0);
        SceneCameraPlacement ifritCamera = new(new(150, -3000, -12000), new(0, -1450, 0));
        var flight = new Ff7BattleParticlePoint[137];
        SceneCameraPlacement trailCamera = new(new(4000, -1300, 0), new(0, -1000, 0));
        Ff7BattlePrimaryContext ifritContext = context with { IfritFlight = () => flight, CurrentCamera = () => trailCamera, SummonPoint = (_, _) => new(100, -2350, 1000) };
        for (int i = 0; i < 15; i++)
        {
            int resource = i;
            Verify(ifrit, $"Ifrit {resource}", draw => draw is Ff7BattlePrimaryIfritDraw packet && packet.Resource == resource, ifritCamera, effectContext: ifritContext);
        }
        Verify(ifrit, "Ifrit ground", draw => draw is Ff7BattlePrimaryIfritMeshDraw { Ground: true }, ifritCamera, effectContext: ifritContext);
        Verify(ifrit, "Ifrit flame", draw => draw is Ff7BattlePrimaryIfritMeshDraw { Ground: false }, ifritCamera, effectContext: ifritContext);
        Verify(ifrit, "Ifrit embers", draw => draw is Ff7BattlePrimaryIfritEmberDraw, trailCamera, effectContext: ifritContext);
        Verify(ifrit, "Ifrit heat", draw => draw is Ff7BattlePrimaryIfritCaptureDraw, ifritCamera, effectContext: ifritContext);
        var fragments = Ff7BattlePrimaryEffects.PrepareTitan(random.NextCrt);
        Ff7BattlePrimaryState titan = Ff7BattlePrimaryEffects.ScheduleTitan(new(), -3000, 0, 0, fragments);
        SceneCameraPlacement slabCamera = new(new(150, -6200, -6900), new(0, -1250, 500));
        foreach ((int start, int end) in new[] { (4, 18), (19, 78), (99, 163), (164, 178) })
        {
            Verify(titan, $"Titan terrain {start}", draw => draw is Ff7BattlePrimaryTitanDraw { Resource: 0 } terrain && terrain.Frame >= start && terrain.Frame <= end, start < 90 ? ifritCamera : slabCamera, arena: groundRenderer, effectContext: beamContext);
        }
        for (int i = 1; i <= 3; i++)
        {
            int resource = i;
            Verify(titan, $"Titan {resource}", draw => draw is Ff7BattlePrimaryTitanDraw packet && packet.Resource == resource, slabCamera, arena: groundRenderer, effectContext: beamContext);
        }
        Ff7BattlePrimaryState kjata = Ff7BattlePrimaryEffects.ScheduleKjata(new(), 0, 0);
        foreach (int frame in new[] { 14, 58, 86, 124 })
        {
            Verify(kjata, $"Kjata field {frame}", draw => draw is Ff7BattlePrimaryKjataFieldDraw field && field.Age == frame, ifritCamera, maxTicks: 420);
        }
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 23 })
        {
            Verify(kjata, $"Kjata {resource}", draw => draw is Ff7BattlePrimaryKjataDraw packet && packet.Resource == resource, ifritCamera, maxTicks: 420);
        }
        var ramuhRock = Ff7PcExecutableData.LoadBattleRamuhRock(installation);
        Ff7BattlePrimaryContext ramuhContext = context with { RamuhRock = () => ramuhRock, SummonPoint = (_, _) => new(100, -2500, 500) };
        Ff7BattlePrimaryState ramuh = Ff7BattlePrimaryEffects.ScheduleRamuh(new(), -3000, 0, 0x10);
        foreach (int resource in new[] { 0, 1, 2, 3, 5, 6, 7, 8, 10, 11, 12, 14 })
        {
            Verify(ramuh, $"Ramuh {resource}", draw => draw is Ff7BattlePrimaryRamuhDraw packet && packet.Resource == resource, resource == 10 ? new(new(150, -600, -2000), target) : ifritCamera, effectContext: ramuhContext, maxTicks: 280);
        }
        Verify(kjata, "Kjata fire trail", draw => draw is Ff7BattlePrimaryKjataTrailDraw, ifritCamera, maxTicks: 420);
        Verify(kjata, "Kjata ground", draw => draw is Ff7BattlePrimaryKjataGroundDraw { Age: >= 13 }, slabCamera, arena: groundRenderer, maxTicks: 420);
        Ff7BattlePrimaryState odin = Ff7BattlePrimaryEffects.ScheduleOdin(new(), 2200, 0, 0x10, 0);
        int bladeFrame = 0;
        Ff7BattlePrimaryContext odinContext = context with
        {
            SummonPoint = (joint, point) =>
            {
                if (joint is 8 or 18 && point == Vector3.Zero)
                {
                    bladeFrame++;
                }
                return point + new Vector3(200 * (bladeFrame % 9 - 4), -1300, 500);
            }
        };
        for (int i = 0; i <= 7; i++)
        {
            bladeFrame = 0;
            int resource = i;
            Verify(odin, $"Odin {resource}", draw => draw is Ff7BattlePrimaryOdinDraw packet && packet.Resource == resource, ifritCamera, effectContext: odinContext, maxTicks: 320);
        }
        var neoRim = Ff7PcExecutableData.LoadBattleNeoBahamutRim(installation);
        var neoContext = context with { NeoBahamutRim = () => neoRim, ModelMask = 0 };
        var neo = Ff7BattlePrimaryEffects.ScheduleNeoBahamut(new(), 0, 0, 0);
        SceneCameraPlacement neoClouds = new(new(150, -8500, -18000), new(0, -20000, 0));
        SceneCameraPlacement neoCharge = new(new(400, -1600, -13500), new(0, -1500, -7500));
        for (int i = 0; i <= 20; i++)
        {
            int resource = i;
            var eye = resource switch
            {
                2 or 3 or 11 or 12 or 14 => neoClouds,
                4 => ifritCamera with { FocalLength = 180 },
                13 => new SceneCameraPlacement(new(0, -18000, -5000), new(0, 5000, 0)),
                18 => new SceneCameraPlacement(new(0, -6400, -9700), new(0, 0, 0)) { FocalLength = 300 },
                0 or 1 or 15 or 17 or 20 => neoCharge,
                _ => ifritCamera
            };
            Verify(neo, $"Neo Bahamut {resource}", draw => draw is Ff7BattlePrimaryNeoBahamutDraw packet && packet.Resource == resource, eye, effectContext: neoContext, maxTicks: 570, hideArena: resource == 13);
        }
        Verify(neo, "Neo Bahamut lift", draw => draw is Ff7BattlePrimaryNeoBahamutTerrainDraw { Frame: < 45 }, slabCamera, arena: groundRenderer, effectContext: neoContext, maxTicks: 570);
        Verify(neo, "Neo Bahamut fracture", draw => draw is Ff7BattlePrimaryNeoBahamutTerrainDraw { Frame: >= 477 and < 495 }, slabCamera, arena: groundRenderer, effectContext: neoContext, maxTicks: 570);
        var alexander = Ff7BattlePrimaryEffects.ScheduleAlexander(new(), -3000, 0);
        var alexanderContext = context with { SummonRoot = () => new Vector3(0, -1800, -3000) };
        foreach (int frame in new[] { 8, 86, 254 })
        {
            Verify(alexander, $"Alexander ground {frame}", draw => draw is Ff7BattlePrimaryAlexanderGroundDraw packet && packet.Age == frame, ifritCamera, arena: groundRenderer, effectContext: alexanderContext, maxTicks: 355);
        }
        foreach (int resource in new[] { 0, 1, 2, 8, 15 })
        {
            Verify(alexander, $"Alexander {resource}", draw => draw is Ff7BattlePrimaryAlexanderDraw packet && packet.Resource == resource, ifritCamera, effectContext: alexanderContext, maxTicks: 355);
        }
        foreach (int frame in new[] { 225, 262 })
        {
            Verify(alexander, $"Alexander beams {frame}", draw => draw is Ff7BattlePrimaryAlexanderBeamDraw packet && packet.Age == frame, ifritCamera, effectContext: alexanderContext, maxTicks: 355);
        }
        var gungnir = Ff7BattlePrimaryEffects.ScheduleGungnir(new(), 0, -3000, 0, 18);
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 })
        {
            bladeFrame = 0;
            var eye = resource switch
            {
                0 or 13 => neoClouds,
                1 => new SceneCameraPlacement(new(0, -32000, -6500), new(0, -20000, -3000)),
                2 => new SceneCameraPlacement(new(100, -1500, -2400), new(0, -400, 500)),
                14 => beamCamera,
                _ => ifritCamera
            };
            Verify(gungnir, $"Gungnir {resource}", draw => draw is Ff7BattlePrimaryGungnirDraw packet && packet.Resource == resource, eye, effectContext: odinContext, maxTicks: 410);
        }
        var hadesField = Ff7PcExecutableData.LoadBattleHadesField(installation);
        var hadesContext = context with { HadesField = () => hadesField };
        var hades = Ff7BattlePrimaryEffects.ScheduleHades(new(), 0, 0, 0x10);
        foreach (int resource in new[] { 0, 2, 4, 7, 8, 9, 10, 11, 12 })
        {
            var eye = resource switch
            {
                0 => overhead,
                2 => new SceneCameraPlacement(new(2600, -3100, -8600), new(2800, -1700, -2800)),
                11 => new SceneCameraPlacement(new(100, -5000, -12000), new(0, -4900, 0)),
                _ => ifritCamera
            };
            Verify(hades, $"Hades {resource}", draw => draw is Ff7BattlePrimaryHadesDraw packet && packet.Resource == resource, eye, finalFade: new(0, 0, 0, 384), effectContext: hadesContext, maxTicks: 460);
        }
        foreach (var part in new[] { Ff7BattleHadesPart.Ground, Ff7BattleHadesPart.Stones, Ff7BattleHadesPart.Cauldron, Ff7BattleHadesPart.Steam, Ff7BattleHadesPart.Fog })
        {
            Verify(hades, $"Hades {part}", draw => draw is Ff7BattlePrimaryHadesSmokeDraw packet && packet.Part == part, slabCamera, finalFade: new(0, 0, 0, 384), effectContext: hadesContext, maxTicks: 460);
        }
        for (int sign = -1; sign <= 1; sign++)
        {
            int direction = sign;
            Verify(hades, $"Hades trail {direction}", draw => draw is Ff7BattlePrimaryHadesTrailDraw trail && Math.Sign(trail.Width) == direction, ifritCamera, finalFade: new(0, 0, 0, 384), effectContext: hadesContext, maxTicks: 460);
        }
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

        void VerifySecondary(Ff7BattleSecondaryCallback callback, string layer, bool transparent = false)
        {
            Ff7BattleSecondaryState secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(new(), [callback]);
            bool visible = false;
            bool emitted = false;
            for (int age = 0; age < 40 && !secondary.IsIdle; age++)
            {
                secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => target, _ => default, random.NextCrt);
                if (!visible && secondary.DrawOrder.Count > 0)
                {
                    emitted = true;
                    renderer.Render(gpu, 320, 240, new(camera, []) { SecondaryEffects = secondary });
                    visible = !baseline.SequenceEqual(GpuTestDevice.Read(gpu.Target));
                }
            }
            if (!emitted || visible == transparent)
            {
                missingLayers.Add(layer);
            }
            Assert.True(secondary.IsIdle);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => target, _ => default, random.NextCrt);
            Assert.Empty(secondary.DrawOrder);
            renderer.Render(gpu, 320, 240, new(camera, []) { SecondaryEffects = secondary });
            Assert.True(baseline.SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        }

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

        void VerifySoundWaves(string name, bool bigSound, int last)
        {
            Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleJammer(new(), 0x30, new(-500, -200, 6200), new(500, 0, 7400), bigSound: bigSound);
            Verify(state, $"{name} rainbow", draw => draw is Ff7BattlePrimaryJammerModelDraw { Rainbow: true } model && model.BigSound == bigSound);
            Verify(state, $"{name} flash", draw => draw is Ff7BattlePrimaryJammerModelDraw { Rainbow: false } model && model.BigSound == bigSound);
            for (int index = 2; index <= last; index++)
            {
                int resource = index;
                Verify(state, $"{name} sprite {resource}", draw => draw is Ff7BattlePrimaryJammerSpriteDraw sprite && sprite.BigSound == bigSound && sprite.Resource == resource);
            }
        }

        void VerifyFireball(Ff7BattlePrimaryState state, Ff7BattleBillboardBank bank, int light)
        {
            Verify(state, $"{bank} mesh", draw => draw is Ff7BattlePrimaryFireballMeshDraw mesh && mesh.Bank == bank);
            Verify(state, $"{bank} light", draw => draw is Ff7BattlePrimaryFireballSpriteDraw sprite && sprite.Bank == bank && sprite.Resource == light);
            Verify(state, $"{bank} debris", draw => draw is Ff7BattlePrimaryFireballSpriteDraw { Resource: 12, Brightness: 255 } sprite && sprite.Bank == bank);
            Verify(state, $"{bank} fading debris", draw => draw is Ff7BattlePrimaryFireballSpriteDraw { Resource: 12, Brightness: < 255 } sprite && sprite.Bank == bank);
            for (int resource = 8; resource <= 11; resource++)
            {
                if (resource != light)
                {
                    VerifySecondary(new Ff7BattleTimedBillboard(bank, new(0, -450, 0), resource), $"{bank} sprite {resource}");
                }
            }
        }

        void Verify(Ff7BattlePrimaryState state, string layer, Func<Ff7BattlePrimaryDraw, bool> matches, SceneCameraPlacement? viewpoint = null, bool transparent = false, Ff7BattleRenderer? arena = null, Ff7BattleStageFadeState? finalFade = null, Ff7BattlePrimaryContext? effectContext = null, Ff7BattleRngState? effectSeed = null, int maxTicks = 260, bool hideArena = false)
        {
            Ff7BattleRenderer active = arena ?? renderer;
            random.Restore(effectSeed ?? seed);
            SceneCameraPlacement eye = viewpoint ?? camera;
            var background = baseline;
            if (viewpoint is not null || arena is not null)
            {
                active.Render(gpu, 320, 240, new(eye, []));
                background = GpuTestDevice.Read(gpu.Target);
            }
            bool emitted = false;
            bool observed = false;
            var hidden = Array.Empty<Microsoft.Xna.Framework.Color>();
            for (int tick = 0; tick < maxTicks && state.HasCallbacks; tick++)
            {
                state = Ff7BattlePrimaryEffects.Advance(state, effectContext ?? context);
                if (observed && !transparent || !state.Draws.Any(matches))
                {
                    continue;
                }
                Ff7BattlePrimaryState isolated = new() { Draws = state.Draws.Where(matches).ToArray(), HideScene = state.HideScene || hideArena };
                emitted = true;
                if (isolated.HideScene && hidden.Length == 0)
                {
                    active.Render(gpu, 320, 240, new(eye, []) { PrimaryEffects = new() { HideScene = true } });
                    hidden = GpuTestDevice.Read(gpu.Target);
                }
                active.Render(gpu, 320, 240, new(eye, []) { PrimaryEffects = isolated });
                int changed = (isolated.HideScene ? hidden : background).Zip(GpuTestDevice.Read(gpu.Target)).Count(pair => pair.First.PackedValue != pair.Second.PackedValue);
                if (transparent)
                {
                    Assert.Equal(0, changed);
                }
                observed = transparent || changed > 8;
            }
            if (!observed)
            {
                missingLayers.Add(emitted ? layer : $"{layer} (no draws)");
            }
            Assert.False(state.HasCallbacks, $"{layer} still has callbacks after {maxTicks} ticks.");
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Assert.Empty(state.Draws);
            if (finalFade is not null)
            {
                Assert.Equal(finalFade, state.StageFade);
                active.Render(gpu, 320, 240, new(eye, []) { StageFade = finalFade });
                background = GpuTestDevice.Read(gpu.Target);
            }
            active.Render(gpu, 320, 240, new(eye, []) { PrimaryEffects = state });
            Assert.True(background.SequenceEqual(GpuTestDevice.Read(gpu.Target)), $"{layer} left pixels after callback retirement.");
        }
    }
}
