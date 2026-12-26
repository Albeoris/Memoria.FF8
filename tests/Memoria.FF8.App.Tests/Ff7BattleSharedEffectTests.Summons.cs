using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed partial class Ff7BattleSharedEffectTests
{
    private delegate void LayerCheck(Ff7BattlePrimaryState state, string layer, Func<Ff7BattlePrimaryDraw, bool> matches, SceneCameraPlacement? viewpoint = null, bool transparent = false, Ff7BattleRenderer? arena = null, Ff7BattleStageFadeState? finalFade = null, Ff7BattlePrimaryContext? effectContext = null, Ff7BattleRngState? effectSeed = null, int maxTicks = 260, bool hideArena = false);

    private static void VerifySummonLayers(LayerCheck verify, Ff7Installation installation, Ff7BattlePrimaryContext context, Ff7BattlePrimaryContext beamContext, Ff7BattleRenderer groundRenderer, Vector3 target)
    {
        Ff7BattlePrimaryState shiva = Ff7BattlePrimaryEffects.ScheduleShiva(new(), -3000, 0);
        Ff7BattlePrimaryContext shivaContext = context with { SummonPoint = (_, local) => new Vector3(100, -2500, -2000) + local };
        SceneCameraPlacement shivaCamera = new(new(0, -4800, -13000), new(0, -1800, 0));
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 6, 7, 8, 10 })
        {
            verify(shiva, $"Shiva {resource}", draw => draw is Ff7BattlePrimaryShivaDraw packet && packet.Resource == resource, resource == 3 ? new(new(4800, -3200, -11000), new(4800, -1400, -1800)) : shivaCamera, effectContext: shivaContext, maxTicks: 280);
        }
        verify(shiva, "Shiva snow", draw => draw is Ff7BattlePrimaryShivaFlakesDraw, shivaCamera, effectContext: shivaContext, maxTicks: 280);
        verify(shiva, "Shiva sparks", draw => draw is Ff7BattlePrimaryShivaSparksDraw, shivaCamera, effectContext: shivaContext, maxTicks: 280);
        verify(shiva, "Shiva crystal fragments", draw => draw is Ff7BattlePrimaryShivaShatterDraw, shivaCamera, effectContext: shivaContext, maxTicks: 280);
        Ff7BattlePrimaryState bahamut = Ff7BattlePrimaryEffects.ScheduleBahamut(new(), -8000, 0);
        Ff7BattlePrimaryContext bahamutContext = context with { SummonRoot = () => new(0, -18000, -8000) };
        SceneCameraPlacement skyCamera = new(new(150, -12500, -14500), new(0, -20000, -8000));
        SceneCameraPlacement beamCamera = new(new(9500, -8400, -10400), new(0, -5300, -2900));
        foreach (int resource in new[] { 2, 3, 4, 5, 6, 7, 8, 9, 26, 27 })
        {
            verify(bahamut, $"Bahamut {resource}", draw => draw is Ff7BattlePrimaryBahamutModelDraw packet && packet.Resource == resource, resource is 2 or 3 or 4 ? skyCamera : resource == 6 ? new(new(0, -7900, -5550), new(0, -8300, -6000)) : beamCamera, effectContext: bahamutContext, maxTicks: 368);
        }
        verify(bahamut, "Bahamut sky flare", draw => draw is Ff7BattlePrimaryBahamutSpriteDraw { Resource: 1 }, skyCamera, effectContext: bahamutContext, maxTicks: 368);
        verify(bahamut, "Bahamut blast", draw => draw is Ff7BattlePrimaryBahamutSpriteDraw { Resource: >= 10 }, beamCamera, effectContext: bahamutContext, maxTicks: 368);
        verify(bahamut, "Bahamut rays", draw => draw is Ff7BattlePrimaryBahamutRaysDraw, beamCamera, effectContext: bahamutContext, maxTicks: 368);
        Ff7BattlePrimaryState ifrit = Ff7BattlePrimaryEffects.ScheduleIfrit(new(), -3000, 0);
        SceneCameraPlacement ifritCamera = new(new(150, -3000, -12000), new(0, -1450, 0));
        var flight = new Ff7BattleParticlePoint[137];
        SceneCameraPlacement trailCamera = new(new(4000, -1300, 0), new(0, -1000, 0));
        Ff7BattlePrimaryContext ifritContext = context with { IfritFlight = () => flight, CurrentCamera = () => trailCamera, SummonPoint = (_, _) => new(100, -2350, 1000) };
        for (int i = 0; i < 15; i++)
        {
            int resource = i;
            verify(ifrit, $"Ifrit {resource}", draw => draw is Ff7BattlePrimaryIfritDraw packet && packet.Resource == resource, ifritCamera, effectContext: ifritContext);
        }
        verify(ifrit, "Ifrit ground", draw => draw is Ff7BattlePrimaryIfritMeshDraw { Ground: true }, ifritCamera, effectContext: ifritContext);
        verify(ifrit, "Ifrit flame", draw => draw is Ff7BattlePrimaryIfritMeshDraw { Ground: false }, ifritCamera, effectContext: ifritContext);
        verify(ifrit, "Ifrit embers", draw => draw is Ff7BattlePrimaryIfritEmberDraw, trailCamera, effectContext: ifritContext);
        verify(ifrit, "Ifrit heat", draw => draw is Ff7BattlePrimaryIfritCaptureDraw, ifritCamera, effectContext: ifritContext);
        var fragments = Ff7BattlePrimaryEffects.PrepareTitan(context.NextCrt);
        Ff7BattlePrimaryState titan = Ff7BattlePrimaryEffects.ScheduleTitan(new(), -3000, 0, 0, fragments);
        SceneCameraPlacement slabCamera = new(new(150, -6200, -6900), new(0, -1250, 500));
        foreach ((int start, int end) in new[] { (4, 18), (19, 78), (99, 163), (164, 178) })
        {
            verify(titan, $"Titan terrain {start}", draw => draw is Ff7BattlePrimaryTitanDraw { Resource: 0 } terrain && terrain.Frame >= start && terrain.Frame <= end, start < 90 ? ifritCamera : slabCamera, arena: groundRenderer, effectContext: beamContext);
        }
        for (int i = 1; i <= 3; i++)
        {
            int resource = i;
            verify(titan, $"Titan {resource}", draw => draw is Ff7BattlePrimaryTitanDraw packet && packet.Resource == resource, slabCamera, arena: groundRenderer, effectContext: beamContext);
        }
        Ff7BattlePrimaryState kjata = Ff7BattlePrimaryEffects.ScheduleKjata(new(), 0, 0);
        foreach (int frame in new[] { 14, 58, 86, 124 })
        {
            verify(kjata, $"Kjata field {frame}", draw => draw is Ff7BattlePrimaryKjataFieldDraw field && field.Age == frame, ifritCamera, maxTicks: 420);
        }
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 23 })
        {
            verify(kjata, $"Kjata {resource}", draw => draw is Ff7BattlePrimaryKjataDraw packet && packet.Resource == resource, ifritCamera, maxTicks: 420);
        }
        var ramuhRock = Ff7PcExecutableData.LoadBattleRamuhRock(installation);
        Ff7BattlePrimaryContext ramuhContext = context with { RamuhRock = () => ramuhRock, SummonPoint = (_, _) => new(100, -2500, 500) };
        Ff7BattlePrimaryState ramuh = Ff7BattlePrimaryEffects.ScheduleRamuh(new(), -3000, 0, 0x10);
        foreach (int resource in new[] { 0, 1, 2, 3, 5, 6, 7, 8, 10, 11, 12, 14 })
        {
            verify(ramuh, $"Ramuh {resource}", draw => draw is Ff7BattlePrimaryRamuhDraw packet && packet.Resource == resource, resource == 10 ? new(new(150, -600, -2000), target) : ifritCamera, effectContext: ramuhContext, maxTicks: 280);
        }
        verify(kjata, "Kjata fire trail", draw => draw is Ff7BattlePrimaryKjataTrailDraw, ifritCamera, maxTicks: 420);
        verify(kjata, "Kjata ground", draw => draw is Ff7BattlePrimaryKjataGroundDraw { Age: >= 13 }, slabCamera, arena: groundRenderer, maxTicks: 420);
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
            verify(odin, $"Odin {resource}", draw => draw is Ff7BattlePrimaryOdinDraw packet && packet.Resource == resource, ifritCamera, effectContext: odinContext, maxTicks: 320);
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
            verify(neo, $"Neo Bahamut {resource}", draw => draw is Ff7BattlePrimaryNeoBahamutDraw packet && packet.Resource == resource, eye, effectContext: neoContext, maxTicks: 570, hideArena: resource == 13);
        }
        foreach (int frame in new[] { 170, 405, 485, 510 })
        {
            verify(neo, $"Neo Bahamut sky {frame}", draw => draw is Ff7BattlePrimaryNeoBahamutTerrainDraw packet && packet.Frame == frame, neoClouds, arena: groundRenderer, effectContext: neoContext, maxTicks: 570);
        }
        verify(neo, "Neo Bahamut lift", draw => draw is Ff7BattlePrimaryNeoBahamutTerrainDraw { Frame: < 45 }, slabCamera, arena: groundRenderer, effectContext: neoContext, maxTicks: 570);
        verify(neo, "Neo Bahamut fracture", draw => draw is Ff7BattlePrimaryNeoBahamutTerrainDraw { Frame: >= 477 and < 495 }, slabCamera, arena: groundRenderer, effectContext: neoContext, maxTicks: 570);
        var alexander = Ff7BattlePrimaryEffects.ScheduleAlexander(new(), -3000, 0);
        var alexanderContext = context with { SummonRoot = () => new Vector3(0, -1800, -3000) };
        foreach (int frame in new[] { 8, 86, 254 })
        {
            verify(alexander, $"Alexander ground {frame}", draw => draw is Ff7BattlePrimaryAlexanderGroundDraw packet && packet.Age == frame, ifritCamera, arena: groundRenderer, effectContext: alexanderContext, maxTicks: 355);
        }
        foreach (int resource in new[] { 0, 1, 2, 8, 15 })
        {
            verify(alexander, $"Alexander {resource}", draw => draw is Ff7BattlePrimaryAlexanderDraw packet && packet.Resource == resource, ifritCamera, effectContext: alexanderContext, maxTicks: 355);
        }
        foreach (int frame in new[] { 225, 262 })
        {
            verify(alexander, $"Alexander beams {frame}", draw => draw is Ff7BattlePrimaryAlexanderBeamDraw packet && packet.Age == frame, ifritCamera, effectContext: alexanderContext, maxTicks: 355);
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
            verify(gungnir, $"Gungnir {resource}", draw => draw is Ff7BattlePrimaryGungnirDraw packet && packet.Resource == resource, eye, effectContext: odinContext, maxTicks: 410);
        }
        var hadesField = Ff7PcExecutableData.LoadBattleHadesField(installation);
        var hadesContext = context with { HadesField = () => hadesField };
        var hades = Ff7BattlePrimaryEffects.ScheduleHades(new(), 0, 0, 0x10);
        foreach (int resource in new[] { 0, 2, 4, 7, 8, 9, 10, 11, 12 })
        {
            var eye = resource switch
            {
                0 => new SceneCameraPlacement(new(150, -2900, -1800), Vector3.Zero),
                2 => new SceneCameraPlacement(new(2600, -3100, -8600), new(2800, -1700, -2800)),
                11 => new SceneCameraPlacement(new(100, -5000, -12000), new(0, -4900, 0)),
                _ => ifritCamera
            };
            verify(hades, $"Hades {resource}", draw => draw is Ff7BattlePrimaryHadesDraw packet && packet.Resource == resource, eye, finalFade: new(0, 0, 0, 384), effectContext: hadesContext, maxTicks: 460);
        }
        foreach (var part in new[] { Ff7BattleHadesPart.Ground, Ff7BattleHadesPart.Stones, Ff7BattleHadesPart.Cauldron, Ff7BattleHadesPart.Steam, Ff7BattleHadesPart.Fog })
        {
            verify(hades, $"Hades {part}", draw => draw is Ff7BattlePrimaryHadesSmokeDraw packet && packet.Part == part, slabCamera, finalFade: new(0, 0, 0, 384), effectContext: hadesContext, maxTicks: 460);
        }
        for (int sign = -1; sign <= 1; sign++)
        {
            int direction = sign;
            verify(hades, $"Hades trail {direction}", draw => draw is Ff7BattlePrimaryHadesTrailDraw trail && Math.Sign(trail.Width) == direction, ifritCamera, finalFade: new(0, 0, 0, 384), effectContext: hadesContext, maxTicks: 460);
        }
        var leviathan = Ff7BattlePrimaryEffects.ScheduleLeviathan(new(), -3000, 0, 0x10, 0);
        var phoenix = Ff7BattlePrimaryEffects.SchedulePhoenix(new(), 0, 0);
        for (int i = 0; i < 9; i++)
        {
            int resource = i;
            verify(leviathan, $"Leviathan {resource}", draw => draw is Ff7BattlePrimaryLeviathanDraw packet && packet.Resource == resource, resource == 6 ? new SceneCameraPlacement(new(0, -900, -2000), new(0, -800, 0)) : ifritCamera);
            verify(phoenix, $"Phoenix {resource}", draw => draw is Ff7BattlePrimaryPhoenixDraw packet && packet.Resource == resource, ifritCamera, maxTicks: 380);
        }
        verify(phoenix, "Phoenix ground", draw => draw is Ff7BattlePrimaryPhoenixGroundDraw { Age: >= 10 }, slabCamera, arena: groundRenderer, maxTicks: 380);
        verify(phoenix, "Phoenix ribbons", draw => draw is Ff7BattlePrimaryPhoenixRibbonDraw { Rays: false }, ifritCamera, maxTicks: 380);
        verify(phoenix, "Phoenix rays", draw => draw is Ff7BattlePrimaryPhoenixRibbonDraw { Rays: true }, ifritCamera, maxTicks: 380);
        var typoonLayout = Ff7PcExecutableData.LoadBattleTypoonLayout(installation);
        var typoonContext = context with { ActorRoot = _ => new(500, 0, 7400), CollisionRadius = _ => 510, TypoonLayout = () => typoonLayout };
        var typoon = Ff7BattlePrimaryEffects.ScheduleTypoon(new(), 400, 0, 0x10, 0x10);
        SceneCameraPlacement typoonStorm = new(new(150, -11000, -23000), new(0, -9000, 7400));
        SceneCameraPlacement typoonVortex = new(new(150, -14500, -12500), new(0, -20000, 7400));
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 25, 26 })
        {
            var eye = resource switch
            {
                1 => new SceneCameraPlacement(new(150, -30000, 6400), new(0, -20000, 7400)),
                >= 25 => typoonVortex,
                >= 4 => new SceneCameraPlacement(new(150, -2800, -5200), new(0, -1600, 4000)),
                _ => ifritCamera
            };
            verify(typoon, $"Typoon {resource}", draw => draw is Ff7BattlePrimaryTypoonDraw packet && packet.Resource == resource, eye, effectContext: typoonContext, maxTicks: 440);
        }
        verify(typoon, "Typoon rising", draw => draw is Ff7BattlePrimaryTypoonDebrisDraw { Falling: false }, typoonStorm, effectContext: typoonContext, maxTicks: 440);
        verify(typoon, "Typoon falling", draw => draw is Ff7BattlePrimaryTypoonDebrisDraw { Falling: true }, typoonStorm, effectContext: typoonContext, maxTicks: 440);
        verify(typoon, "Typoon holes", draw => draw is Ff7BattlePrimaryTypoonHolesDraw, new SceneCameraPlacement(new(150, -7500, 400), new(0, 0, 7400)), arena: groundRenderer, effectContext: typoonContext, maxTicks: 440);
        verify(typoon, "Typoon funnel", draw => draw is Ff7BattlePrimaryTypoonFunnelDraw, typoonStorm, effectContext: typoonContext, maxTicks: 440);
        var knights = Ff7BattlePrimaryEffects.ScheduleKnights(new(), targets: 0x10);
        var knightContext = context with
        {
            ActorRoot = _ => new(0, 0, 300),
            KnightPose = (_, time) => (4096, time < 140 ? 512 : 0, Vector3.Zero),
            KnightPoint = (_, time, _, local) => new Vector3(time % 8 * 100 - 400, -500, 300) + Vector3.Transform(local, Matrix4x4.CreateRotationX(1))
        };
        foreach (int resource in new[] { 1, 3, 4, 5, 6, 7, 8, 9, 10, 16, 17, 19, 20 })
        {
            verify(knights, $"Knights {resource}", draw => draw is Ff7BattlePrimaryKnightDraw packet && packet.Resource == resource, ifritCamera, effectContext: knightContext, maxTicks: 1160);
        }
        foreach (int frame in new[] { 139, 280, 380, 451, 630, 732, 885 })
        {
            verify(knights, $"Knights sky {frame}", draw => draw is Ff7BattlePrimaryKnightsSkyDraw packet && packet.Age == frame, ifritCamera, effectContext: knightContext, maxTicks: 1160, hideArena: true);
        }
        var zero = Ff7BattlePrimaryEffects.ScheduleBahamutZero(new(), 0, 0);
        var zeroContext = context with { SummonPoint = (_, offset) => offset + new Vector3(0, -1000, 0), SummonJoint = _ => Matrix4x4.CreateTranslation(0, -1000, 0) };
        SceneCameraPlacement spaceEye = new(new(150, -9800, -19000), new(0, -10000, -10000));
        foreach (int resource in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 22, 34 })
        {
            var eye = resource switch
            {
                < 4 => new SceneCameraPlacement(new(300, -4500, -16000), new(-800, -4200, 0)),
                9 => spaceEye,
                19 => new SceneCameraPlacement(new(150, -5000, -32000), Vector3.Zero),
                _ => ifritCamera
            };
            verify(zero, $"Bahamut ZERO {resource}", draw => draw is Ff7BattlePrimaryZeroModelDraw packet && packet.Resource == resource, eye, effectContext: zeroContext, maxTicks: 780);
        }
        foreach (int resource in new[] { 8, 20, 21, 27 })
        {
            verify(zero, $"Bahamut ZERO group {resource}", draw => draw is Ff7BattlePrimaryZeroGroupDraw packet && packet.Resource == resource, resource == 8 ? spaceEye : resource == 20 ? new SceneCameraPlacement(new(150, -20000, -12500), new(0, -9000, 0)) : ifritCamera, effectContext: zeroContext, maxTicks: 780);
        }
        foreach (int frame in new[] { 80, 600, 632, 674 })
        {
            verify(zero, $"Bahamut ZERO sky {frame}", draw => draw is Ff7BattlePrimaryZeroSkyDraw packet && packet.Frame == frame, ifritCamera, effectContext: zeroContext, maxTicks: 780);
        }
        verify(knights, "Knights floor", draw => draw is Ff7BattlePrimaryKnightsFloorDraw { Age: >= 23 }, slabCamera, arena: groundRenderer, effectContext: knightContext, maxTicks: 1160);
        verify(knights, "Knights gate", draw => draw is Ff7BattlePrimaryKnightsGateDraw, ifritCamera, effectContext: knightContext, maxTicks: 1160);
        var chocoContext = context with { SummonPoint = (_, point) => new Vector3(0, -600, 0) + point };
        foreach (bool fat in new[] { false, true })
        {
            var chocobo = Ff7BattlePrimaryEffects.ScheduleChocobo(new(), 0, 0, fat);
            for (int i = 0; i <= 18; i++)
            {
                int resource = i;
                verify(chocobo, $"Chocobo {fat} {resource}", draw => draw is Ff7BattlePrimaryChocoboDraw packet && packet.Resource == resource, resource == 17 ? fat ? slabCamera : new SceneCameraPlacement(new(0, -600, -900), new(0, -600, 0)) : ifritCamera, effectContext: chocoContext);
            }
        }
        foreach (int frame in new[] { 1, 52 })
        {
            verify(knights, $"Knights shards {frame}", draw => draw is Ff7BattlePrimaryKnightsShatterDraw packet && packet.Age == frame, ifritCamera, effectContext: knightContext, maxTicks: 1160);
        }
    }
}
